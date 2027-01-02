using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.Codebase.NodeLookup;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// One JavaScript or TypeScript file's reading over the structural scanner: its imports and exports - ECMAScript's and
/// CommonJS's - each binding an import of the contract's; what stands at its top and in its namespaces - each class,
/// interface, enum, type alias, namespace and function, a function, an arrow or a class bound to a name read as one, and
/// each variable - and in its types - each constructor, its parameter properties, method, accessor, field and enum
/// member - with its lines, signature and summary; and each call a body makes by its name and arity, with what its
/// receiver is where the file says. TypeScript's types are read where <c>typescript</c> reads, and stand nowhere in
/// <c>javascript</c>.
/// </summary>
/// <remarks>
/// <para>
/// A module - a file that imports or exports, by ECMAScript's statements or CommonJS's <c>require</c> and
/// <c>module.exports</c>, or whose extension says it is one - is an open scope named by its path, and what it does not
/// export is kept to it (<see cref="ExtractNode.SeenIn"/>), so an importer finds what it exports alone; a script's
/// declarations are the repository's, seen from everywhere, as a browser's globals are. Each name an import binds is an
/// import of the file it names: those it binds by their own names one import showing them; a default import, a renamed
/// one and a namespace one each an import by a prefix - the name it binds - showing the name the file exports it by, so a
/// reference written by that name is written as the export's, qualified by the prefix. A name another file imports a
/// declaration by besides its own - <c>default</c>, <c>export { a as b }</c>'s <c>b</c> - is among its
/// <see cref="ExtractNode.Exports"/>. A specifier is imported as Node and TypeScript try it (<see cref="Run"/>): first by what
/// maps it, where it is no path from the file - a page's import map and a project's path mappings - then a relative one by
/// its path, a bare one by its address and one that begins with a <c>#</c> by what its own package gives it; one with no
/// extension with each of the language's, then as what the directory's <c>package.json</c> says it is loaded as, then the
/// directory's <c>index</c>, each import standing in for the one before it (<see cref="ExtractImport.Fallback"/>).
/// </para>
/// <para>
/// What it cannot bind is marked dynamic: a call through a computed member (<c>a[name](</c>), <c>eval</c>,
/// <c>new Function</c>, <c>Reflect.apply</c> and <c>Reflect.construct</c>, a function value's <c>call</c> and
/// <c>apply</c>, a call through a function value - a parameter, a local, a variable of no function, a field of a function
/// type - and a call on a value typed <c>any</c>. What a module's top does outside its declarations is the calls of one
/// node, <c>(module)</c>, made where it is first needed.
/// </para>
/// <para>
/// In a test file (<see cref="JsTests.IsFile"/>), and anywhere by a name a test framework's import binds, each call that
/// makes a group or a test is a node named by its description as written, with <c>.only</c>, <c>.skip</c> and
/// <c>.each</c> and the rest; a test says what its runner lists it by (<see cref="ExtractNode.Listed"/>). A hook -
/// <c>beforeEach</c>, <c>after</c> - is code of the group it is written in, or of the file's top, whose change is a
/// change of everything in it, so it needs no node. The paths the code makes are read beside its strings
/// (<see cref="JsPaths"/>).
/// </para>
/// </remarks>
internal sealed class JsReading
{
    /// <summary>
    /// The kinds of the marks the reading makes, each the sign of a limit of JavaScript's help and TypeScript's
    /// (<see cref="CodeGraphLimit.Signs"/>): a call through a function value, a member a name the code computes finds among
    /// declarations, a member a name the code computes reads, an import of a module the code computes, code a string holds,
    /// and a call on a value typed any; what a
    /// runner's configuration has it load by a value the reader does not read is <see cref="NpmTools.RunnerLoad"/>.
    /// </summary>
    internal const string
        FunctionValue = "function-value",
        ComputedMember = "computed-member",
        ComputedRead = "computed-read",
        ComputedImport = "computed-import",
        RootedImport = "rooted-import",
        ComputedCode = "computed-code",
        AnyValue = "any-value";

    /// <summary>Whether it is read to be compared (<see cref="CodeFileInput.Compared"/>): each member of an enum then says where it is written, and how it is counted (<see cref="CodeCounted"/>).</summary>
    public bool Compared { get; init; }

    /// <summary>The words that begin a declaration of locals, none of which an expression holds where code is strict, as a module's is.</summary>
    private static readonly HashSet<string> DeclaringWords = new(StringComparer.Ordinal) { "const", "let", "var" };

    /// <summary>JavaScript's reserved words, and the few TypeScript reserves beside them.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else", "enum", "export",
        "extends", "false", "finally", "for", "function", "if", "import", "in", "instanceof", "new", "null", "return", "super",
        "switch", "this", "throw", "true", "try", "typeof", "var", "void", "while", "with", "yield", "let", "await",
    };

    /// <summary>The names no call is made by: the reserved words, and those a parenthesis follows that call nothing.</summary>
    private static readonly HashSet<string> NoCalls = new(Reserved, StringComparer.Ordinal)
    {
        "async", "of", "as", "satisfies", "keyof", "infer", "is", "asserts", "unique", "readonly", "declare", "abstract", "implements",
        "interface", "package", "private", "protected", "public", "static", "override", "accessor",
    };

    /// <summary>The words of a type that name no type of it: what says how a type is made of others.</summary>
    private static readonly HashSet<string> TypeWords = new(StringComparer.Ordinal)
    {
        "keyof", "typeof", "infer", "extends", "readonly", "unique", "is", "asserts", "in", "out", "as", "new", "abstract", "const",
        "true", "false", "null", "undefined", "void", "this",
    };

    /// <summary>The types the language and its standard library declare, which every file sees and the repository does not: no type a reference names.</summary>
    private static readonly HashSet<string> Builtins = new(StringComparer.Ordinal)
    {
        "string", "number", "boolean", "bigint", "symbol", "object", "any", "unknown", "never", "Array", "ReadonlyArray", "Promise",
        "PromiseLike", "Record", "Partial", "Required", "Readonly", "Pick", "Omit", "Exclude", "Extract", "NonNullable", "ReturnType",
        "Parameters", "ConstructorParameters", "InstanceType", "Awaited", "ThisType", "Uppercase", "Lowercase", "Capitalize",
        "Uncapitalize", "Map", "Set", "WeakMap", "WeakSet", "ReadonlyMap", "ReadonlySet", "Date", "Error", "TypeError", "RangeError",
        "RegExp", "Function", "Object", "String", "Number", "Boolean", "Symbol", "BigInt", "Iterable", "Iterator", "IterableIterator",
        "AsyncIterable", "AsyncIterator", "Generator", "AsyncGenerator", "ArrayLike", "PropertyKey", "ArrayBuffer", "Uint8Array",
        "JSON", "Math", "Intl", "globalThis",
    };

    /// <summary>The words that may stand before a member's name, saying how it is declared.</summary>
    private static readonly HashSet<string> MemberModifiers = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "static", "readonly", "abstract", "override", "declare", "async", "accessor",
    };

    /// <summary>The words that may stand before a parameter's name in a constructor, making it a property of its type.</summary>
    private static readonly HashSet<string> ParameterModifiers = new(StringComparer.Ordinal) { "public", "private", "protected", "readonly", "override" };

    /// <summary>What the members of a script's top, and of the file's every other script, are reached through by a name: the global object.</summary>
    private static readonly HashSet<string> Globals = new(StringComparer.Ordinal) { "window", "globalThis", "global", "self" };

    /// <summary>The members whose function is run once for each of what they are called on, or given.</summary>
    private static readonly HashSet<string> Repeats = new(StringComparer.Ordinal) { "forEach", "map", "flatMap", "each" };

    /// <summary>The endings and parts of the names of the files bundlers and generators write.</summary>
    private static readonly string[] GeneratedEndings = [".min.js", ".min.mjs", ".min.cjs", ".bundle.js"];

    /// <summary>
    /// How TypeScript writes a type's arguments: types, unions, intersections, a qualified name's dot, a function type's
    /// arrow and a tuple's spread - groups and nested lists passed over - followed, where a call is written with them, by
    /// its parenthesis.
    /// </summary>
    internal static readonly ScanTypeArguments TsTypes = new(
        new HashSet<string>(StringComparer.Ordinal) { ",", ".", "?", "|", "&", "=>", "...", "-" },
        new HashSet<string>(StringComparer.Ordinal) { "(" },
        Braces: true);

    /// <summary>How JavaScript writes its calls: a comma may end the arguments, with none after it.</summary>
    internal static readonly ScanCallRules JsCalls = new(NoCalls, null, TrailingComma: true);

    /// <summary>How TypeScript writes its calls: JavaScript's, with type arguments between the name and the parenthesis.</summary>
    internal static readonly ScanCallRules TsCalls = new(NoCalls, TsTypes, TrailingComma: true);

    /// <summary>The punctuators a member's name follows its receiver after: a dot and a null-aware one.</summary>
    private static readonly HashSet<string> Accessors = new(StringComparer.Ordinal) { ".", "?." };

    /// <summary>The extensions among those of what is no script whose file is a single-file component, exported by default as the component it is.</summary>
    private static readonly HashSet<string> ComponentExtensions = new(StringComparer.OrdinalIgnoreCase) { ".vue", ".svelte", ".astro" };

    /// <summary>The extensions among those of what is no script whose file is a style sheet.</summary>
    private static readonly HashSet<string> StyleExtensions = new(StringComparer.OrdinalIgnoreCase) { ".css", ".scss", ".sass", ".less", ".styl" };

    private readonly InterpolatedText _text;
    private readonly ScannedText _scan;
    private readonly string _prefix;
    private readonly string _path;
    private readonly bool _typescript;
    private readonly bool _markup;
    private readonly bool _declarations;
    private readonly bool _testFile;
    private readonly ScanTypeArguments? _types;
    private readonly ScanCallRules _calls;
    private readonly ScanCallRules _memberCalls;
    private readonly ScanExtract _extract = new();

    /// <summary>
    /// The walks of the file's declarations - its top's, each namespace's and each type's body's - on a stack of their
    /// own, so a namespace nested any depth is read whole in the order the file writes it.
    /// </summary>
    private readonly ScanStack _walks = new();

    /// <summary>
    /// Each use of a member a body reads - <c>b</c> of <c>a.b</c> - by the text and the token it is written at: the
    /// reference made for it and what qualifies it, the name before the next dot of a chain (<see cref="Receiver"/>).
    /// </summary>
    private readonly Dictionary<(ScannedText Scan, int At), ChainLink> _chains = [];

    /// <summary>For each text a body is read in, where the expression each of its tokens stands in ends, and where the statement does (<see cref="ExpressionEnd"/>): each found once a scope needs it.</summary>
    private readonly Dictionary<(ScannedText Scan, bool Statement), int[]> _ends = [];

    /// <summary>Each name an import binds, by that name.</summary>
    private readonly Dictionary<string, Binding> _bindings = new(StringComparer.Ordinal);

    /// <summary>
    /// Each local a function binds to a module it loads - <c>const { join } = require('path')</c> in one - and to what it
    /// takes of Vitest from <c>import.meta.vitest</c>: what tells the calls of a module known by its name, wherever the
    /// file loads it, and binds no name of the file.
    /// </summary>
    private readonly Dictionary<string, JsBound> _inner = new(StringComparer.Ordinal);

    /// <summary>The names of <c>__dirname</c> and <c>__filename</c> the file gives a value that says nothing of where it is.</summary>
    private readonly HashSet<string> _elsewhere = new(StringComparer.Ordinal);

    /// <summary>How the file's names make a path.</summary>
    private readonly JsPaths _pathNames;

    /// <summary>The paths the file's code makes, read beside its strings.</summary>
    private readonly ScanPaths _paths;

    /// <summary>The snapshots beside the file each node's assertions compare with, each once.</summary>
    private readonly HashSet<(QualifiedName? From, string Names)> _snapshots = [];

    /// <summary>The test frameworks the file shows signs of: their imports, their names, its own path.</summary>
    private readonly HashSet<string> _signs = new(StringComparer.Ordinal);

    /// <summary>Each test and group the file makes, each after the one it is in.</summary>
    private readonly List<JsTest> _tests = [];

    /// <summary>
    /// Where each function opens that a call runs where it is written - a test's or a group's, a repeat's over a list - by
    /// its text and the token its scope opens at (<see cref="RunHere"/>): any other its caller calls.
    /// </summary>
    private readonly HashSet<(ScannedText Scan, int At)> _here = [];

    /// <summary>How many functions their callers call were open around each test and group as it was made (<see cref="Locals.Called"/>), by its key.</summary>
    private readonly Dictionary<QualifiedName, int> _calledAround = [];

    /// <summary>Whether a test made by a name of the project's own takes its fixtures as an object's names.</summary>
    private bool _fixtures;

    /// <summary>What the grammar tells beside the names asked (<see cref="JsSites.Of"/>).</summary>
    private readonly JsShapes _shapes = new();

    /// <summary>What makes tests, by where its name stands, whose call or value may make one: a framework's word (<see cref="JsAsked.Words"/>).</summary>
    private readonly Dictionary<long, JsMade> _words = [];

    /// <summary>Where each name stands that makes a test or a group and is the project's own.</summary>
    private readonly HashSet<long> _makers = [];

    /// <summary>The calls that may make a test (<see cref="JsAsked.Candidates"/>).</summary>
    private readonly List<JsCandidate> _candidates = [];

    /// <summary>What a compiler told makes tests, by where the name called stands: each call of it read as a framework's own (<see cref="JsAsked.Candidates"/>).</summary>
    public IReadOnlyDictionary<long, JsMade> Making { get; init; } = new Dictionary<long, JsMade>();

    /// <summary>Takes the names to ask a compiler of once the file is read and before its extract is built, where they are wanted (<see cref="ReadAsked"/>).</summary>
    private Action? _asking;

    /// <summary>Where each type a declaration or a cast is written of begins and ends, which no run makes a value by (<see cref="TypeReferences"/>).</summary>
    private readonly List<(long Start, long End)> _erased = [];

    /// <summary>Where each type stands that a component's compiler makes code of (<see cref="Written.Whole"/>).</summary>
    private readonly List<(long Start, long End)> _compiled = [];

    /// <summary>The namespaces of the program itself, which every file may add to (<see cref="IsShared"/>).</summary>
    private readonly HashSet<QualifiedName> _shared = [];

    /// <summary>The keys of the classes a decorator marks, whose constructor's parameters its framework is given the types of as it runs (<see cref="Written"/>).</summary>
    private readonly HashSet<QualifiedName> _decorated = [];

    /// <summary>Whether the import or the export being read is one of types alone (<c>import type</c>), which no run makes (<see cref="ExtractImport.TypeOnly"/>).</summary>
    private bool _typeClause;

    /// <summary>The keys of the classes that extend another: a member of one may override one of its bases'.</summary>
    private readonly HashSet<QualifiedName> _derived = [];

    /// <summary>
    /// The keys of the declarations at the file's top and at each wrapper's, by the wrapper's scope - none for the top's - and
    /// their names: what an export list names, looked for from where it is written (<see cref="TopKeys(string, QualifiedName?)"/>).
    /// </summary>
    private readonly Dictionary<(QualifiedName? Region, string Name), List<QualifiedName>> _topKeys = [];

    /// <summary>
    /// What the file exports by a list or an assignment: each local name, the name it is exported by, the line, the wrapper's
    /// scope it is written in - none at the file's top - where the local is looked for, and the key of the declaration where the
    /// export declares what it exports in place (<c>exports.x = function () {}</c>), which no name is looked for.
    /// </summary>
    private readonly List<(string Local, string Exported, int Line, QualifiedName? Region, QualifiedName? Key)> _exported = [];

    /// <summary>The names of the type parameters in force: no type the repository declares.</summary>
    private readonly HashSet<string> _typeParameters = new(StringComparer.Ordinal);

    /// <summary>The fields of a function type each type the file declares holds, by the type's name.</summary>
    private readonly Dictionary<string, HashSet<string>> _functionFields = new(StringComparer.Ordinal);

    /// <summary>The variables at the file's top no function or class is bound to: a call of one is through its value.</summary>
    private readonly HashSet<string> _values = new(StringComparer.Ordinal);

    /// <summary>The names a function is declared by whose prototype the file writes: each a constructor function, read as the type it is (<see cref="Constructors"/>).</summary>
    private HashSet<string> _constructors = new(StringComparer.Ordinal);

    /// <summary>The frame of the file's top, once its reading begins.</summary>
    private ScanFrame? _top;

    /// <summary>The frames wrappers' bodies are read in, each in a scope of its own (<see cref="Wrapping"/>), by identity.</summary>
    private readonly HashSet<ScanFrame> _wrappers = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Each wrapper's scope (<see cref="Wrapping"/>): the scope of the wrapper it is written in - none at the file's top - and the
    /// key of the node its body's code outside its declarations is the calls of.
    /// </summary>
    private readonly Dictionary<QualifiedName, (QualifiedName? Around, QualifiedName Code)> _regions = [];

    /// <summary>
    /// The scope of the wrapper whose body is being read, none at the file's top: where a name of the top's is looked for from
    /// (<see cref="TopKeys(string, QualifiedName?)"/>) and whose node code outside a declaration is the calls of - kept by each body read later (<see cref="Defer"/>).
    /// </summary>
    private QualifiedName? _region;

    /// <summary>Whether the statements being read are an AMD factory's, whose <c>return</c> is the module's export (<see cref="Factory"/>).</summary>
    private bool _factory;

    /// <summary>The specifiers a <c>require</c> or an <c>import(...)</c> imports already, each imported once.</summary>
    private readonly HashSet<string> _required = new(StringComparer.Ordinal);

    /// <summary>The lines marked for an import by an absolute path (<see cref="RootedImport"/>): each marked once, however many it holds.</summary>
    private readonly HashSet<int> _rooted = [];

    /// <summary>The specifiers a call loads whose names its code takes there, each imported once more by a prefix of its own (<see cref="Loaded"/>).</summary>
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    /// <summary>
    /// Each member a body assigns through <c>this</c> - <c>this.x = ...</c> - in the order the bodies are read: the key of the
    /// node whose body it is, the name, and where the assignment's <c>this</c> and its <c>=</c> stand; what the file's fields
    /// are made of once it is read (<see cref="ThisFields"/>).
    /// </summary>
    private readonly List<(QualifiedName From, string Name, int This, int Assign)> _assigned = [];

    /// <summary>Where the file's statements begin and end.</summary>
    private readonly JsStatements _statements;

    /// <summary>The bodies read once the declarations around them are: the file's, then each type's members'.</summary>
    private List<Action>? _bodies;

    /// <summary>Whether the file is a module, whose declarations are its own but what it exports.</summary>
    private bool _module;

    /// <summary>Whether the text is a module as the markup that embeds it says; <see langword="null"/> where what it holds says.</summary>
    private readonly bool? _moduleSaid;

    /// <summary>The scope the file's top-level declarations are put in: its path in a module, none in a script.</summary>
    private QualifiedName? _scope;

    /// <summary>The key of the node what the file's top does outside its declarations is the calls of, once made.</summary>
    private QualifiedName? _moduleKey;

    /// <summary>The first and the last line the code at the file's top outside its declarations is written on, once some is read.</summary>
    private (int First, int Last)? _topLines;

    /// <summary>Whether the text is a single-file component's script, whose default export's options declare the component's members.</summary>
    private readonly bool _component;

    /// <summary>The first and the last line of a component's <c>&lt;script setup&gt;</c>, where it has one.</summary>
    private readonly (int First, int Last)? _setup;

    /// <summary>The body of each interface and object type alias the file's top declares, by its name: the props a component's <c>defineProps</c> names.</summary>
    private readonly Dictionary<string, (int Open, int Inner)> _typeBodies = new(StringComparer.Ordinal);

    /// <summary>Whether the text is a page's own code, which no project's path mappings name a file for (<see cref="Mapped"/>).</summary>
    private readonly bool _page;

    /// <summary>Reads <paramref name="text"/>, the file <paramref name="path"/>.</summary>
    /// <param name="language">The implementation's name, which prefixes every id.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="text">Its text.</param>
    /// <param name="typescript">Whether it is TypeScript, whose types the reader takes.</param>
    /// <param name="markup">Whether the text may hold JSX - an embedded script's, as its block's language says, a Vue
    /// component's <c>lang="tsx"</c> - however the file is named; null where its name says, as a file of its own does.</param>
    /// <param name="module">Whether the text is a module - an embedded script's, as the markup that holds it says, a Vue
    /// component's always and a page's where its type is <c>module</c> - whatever it holds; null where what it holds
    /// says, as a file of its own does.</param>
    /// <param name="component">Whether the text is a Vue single-file component's script, whose default export - an object
    /// of the component's options, or one a call such as <c>defineComponent</c> is given - declares the component's
    /// members (<see cref="Options"/>).</param>
    /// <param name="setup">The first and the last line of such a component's <c>&lt;script setup&gt;</c>, whose code runs
    /// with each component, and not as its file is loaded; null where it has none.</param>
    /// <param name="page">Whether the text is a page's own code - an inline script, a handler, a template's - which a browser
    /// runs as the page holds it: no TypeScript project holds a page, so none's path mappings name a file for what it imports.</param>
    public JsReading(string language, string path, CodeText text, bool typescript, bool? markup = null, bool? module = null, bool component = false, (int First, int Last)? setup = null, bool page = false)
    {
        var name = CodeGraphIds.FileName(path);

        _typescript = typescript;
        _moduleSaid = module;
        _component = component;
        _setup = setup;
        _page = page;

        // JavaScript writes no type that a < could open, so every file of it may hold markup; TypeScript's .tsx alone does.
        _markup = markup ?? (!typescript || name.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase));
        _text = JsLexer.Scan(text, _markup);
        _scan = _text.Scan;
        _prefix = $"{language}:";
        _path = path;
        _declarations = typescript && (name.EndsWith(".d.ts", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".d.mts", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".d.cts", StringComparison.OrdinalIgnoreCase));
        _testFile = JsTests.IsFile(path);
        _types = typescript ? TsTypes : null;
        _statements = new JsStatements(_scan, typescript);
        _extract.BodiesRun = true;
        _extract.Steps = (registered, own) => ScanSteps.OfBraces(_text, (start, end) => JsLexer.Scan(_scan.Source, start, end, _text.Lines, _markup, _text.Closes), (at, to) => StatementEnd(at, to), registered, own);
        _calls = typescript ? TsCalls : JsCalls;
        _memberCalls = _calls with { Keywords = new HashSet<string>(StringComparer.Ordinal) };
        _pathNames = new JsPaths(path, ModuleOf, _elsewhere);
        _paths = new ScanPaths(_extract, path, _pathNames.Rules);
    }

    /// <summary>
    /// The file's extract, with every name of its code for the project's own compiler to be asked of (<see cref="JsSites"/>),
    /// each with the node whose code it is in: what a resolver binds in place of the references this reading makes by names.
    /// </summary>
    public JsAsked ReadAsked()
    {
        var asked = new List<(JsSite Site, QualifiedName? From)>();
        _asking = () => asked = Asked();
        var extract = Read();

        return new JsAsked(extract, [.. asked.Select(site => (site.Site, site.From is { } from ? _extract.IdOf(from) : null))], [.. _extract.Places.Select(place => place with { Node = _extract.IdOf(place.Node) })], _shapes)
        {
            Words = _words,
            Candidates = _candidates,
            Ways = asked.Select(site => site.Site.At).Distinct().Select(at => (At: at, Way: _extract.WayAt(at))).Where(site => site.Way is not null).ToDictionary(site => site.At, site => site.Way!.Value),
            Given = _extract.GivenAt,
        };
    }

    /// <summary>Each name to ask a compiler of, in the order the file writes them, with the key of the node whose code it is in: a module's name, which an import is of, with none.</summary>
    private List<(JsSite Site, QualifiedName? From)> Asked()
    {
        var sites = JsSites.Of(_text, _markup, _typescript, _shapes);
        var asked = new List<(JsSite Site, QualifiedName? From)>(sites.Count);

        // A declaration's own name is what the others are bound to, and is not asked.
        var declared = _extract.Places.Select(place => place.At).ToHashSet();

        // A test stands where the name that makes it does; one the project declares is a use of it, as any name's.
        declared.ExceptWith(_makers);

        // The places' spans nest: the innermost open at a name is the one whose code it is in.
        var spans = _extract.Places.Where(place => place.End > place.Start).OrderBy(place => place.Start).ThenByDescending(place => place.End).ToList();
        var types = _erased.OrderBy(span => span.Start).ToList();
        var compiled = _compiled.OrderBy(span => span.Start).ToList();
        var open = new Stack<ScanPlace>();
        var (next, type, made) = (0, 0, 0);

        foreach (var site in sites)
        {
            Work.Step();

            for (; next < spans.Count && spans[next].Start <= site.At; next++)
            {
                Close(spans[next].Start);
                open.Push(spans[next]);
            }

            Close(site.At);

            while (type < types.Count && types[type].End <= site.At)
            {
                Work.Step();
                type++;
            }

            while (made < compiled.Count && compiled[made].End <= site.At)
            {
                Work.Step();
                made++;
            }

            if (site.Role is JsSiteRole.Module or JsSiteRole.Mocked)
            {
                asked.Add((site, null));
            }
            else if (!declared.Contains(site.At))
            {
                asked.Add((site with { Erased = type < types.Count && types[type].Start <= site.At, Compiled = made < compiled.Count && compiled[made].Start <= site.At }, open.TryPeek(out var held) ? held.Node : ModuleKey()));
            }
        }

        return asked;

        void Close(long at)
        {
            while (open.TryPeek(out var ended) && ended.End <= at)
            {
                Work.Step();
                open.Pop();
            }
        }
    }

    /// <summary>The file's extract.</summary>
    public FileExtract Read()
    {
        _module = _moduleSaid ?? IsModule();
        _scope = _module ? QualifiedName.Of(_path) : null;

        if (_module)
        {
            _extract.Scope(_path, open: true, parent: null);
        }

        _constructors = Constructors();
        Directives(0, _scan.Count);
        Names();
        RunnerLoads();

        var top = _top = new ScanFrame(_scope, _scope, null, null);
        _bodies = [];

        try
        {
            _walks.Walk(0, _scan.Count, at => Statement(at, _scan.Count, top, _module ? QualifiedName.Of(_path) : null));

            // Read once every declaration of the file is: a body sees what the file declares after it.
            for (var at = 0; at < _bodies.Count; at++)
            {
                _bodies[at]();
            }
        }
        finally
        {
            _bodies = null;
        }

        ThisFields();
        Exported();
        Listed();
        _asking?.Invoke();
        _extract.Generated = Generated();

        if (_moduleSaid is not null && _moduleKey is not null && _topLines is var (first, last))
        {
            var runs = IsSetup(first) && IsSetup(last);
            _extract.Change(_moduleKey, node => node with { Start = first, End = last, WithHolder = runs });
        }

        return _extract.Build();
    }

    /// <summary>Whether <paramref name="line"/> is one of a component's <c>&lt;script setup&gt;</c>.</summary>
    private bool IsSetup(int line) => _setup is var (first, last) && first <= line && line <= last;

    /// <summary>
    /// Notes that the tokens of <paramref name="scan"/> from <paramref name="from"/> to <paramref name="to"/> are code the
    /// file's top does outside its declarations: the lines the node of it is over in code a markup file embeds.
    /// </summary>
    private void TopCode(ScannedText scan, int from, int to)
    {
        var last = Math.Min(to, scan.Count) - 1;

        if (from <= last && from >= 0)
        {
            _topLines = _topLines is var (first, end)
                ? (Math.Min(first, scan[from].Line), Math.Max(end, scan[last].EndLine))
                : (scan[from].Line, scan[last].EndLine);
        }
    }

    /// <summary>Why the file is generated: its name a bundler's or a generator's, or what its first lines say; <see langword="null"/> where it is not.</summary>
    private string? Generated()
    {
        var name = CodeGraphIds.FileName(_path);

        return GeneratedEndings.FirstOrDefault(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) is { } ending
            ? $"its name ends {ending}, as a bundler names what it writes"
            : name.Contains(".generated.", StringComparison.OrdinalIgnoreCase)
                ? "its name holds .generated., as a generator names what it writes"
                : ScanComments.Generated(_scan);
    }

    /// <summary>
    /// Whether the file is a module: its extension says so (<c>.mjs</c>, <c>.cjs</c>, <c>.mts</c>, <c>.cts</c>), an
    /// <c>import</c> or <c>export</c> statement stands at its top, or it calls <c>require</c> on a specifier or assigns
    /// <c>module.exports</c> or <c>exports</c> anywhere.
    /// </summary>
    private bool IsModule()
    {
        var name = CodeGraphIds.FileName(_path);

        if (name.LastIndexOf('.') is var dot and > 0 && name[dot..].ToLowerInvariant() is ".mjs" or ".cjs" or ".mts" or ".cts")
        {
            return true;
        }

        for (var at = 0; at < _scan.Count; at = _scan.Opens(at) ? _scan.Past(at) : at + 1)
        {
            if (IsStatement(at, "import") || IsStatement(at, "export"))
            {
                return true;
            }
        }

        for (var at = 0; at < _scan.Count; at++)
        {
            if (!_scan.IsName(at) || IsMember(_scan, _scan.Previous(at)))
            {
                continue;
            }

            var next = _scan.Next(at);

            if ((_scan.Is(at, "require") && _scan.Is(next, "(") && IsText(_scan.Next(next)))
                || (_scan.Is(at, "module") && _scan.Is(next, ".") && _scan.Is(_scan.Next(next), "exports"))
                || (_scan.Is(at, "exports") && (_scan.Is(next, ".") || _scan.Is(next, "[")))
                || AmdAt(at, _scan.Count) is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether an <c>import</c> or <c>export</c> statement - <paramref name="word"/> - begins at <paramref name="at"/> (<see cref="JsStatements.Begins"/>).</summary>
    private bool IsStatement(int at, string word) => _statements.Begins(at, word);

    // ---- Imports, and exports from other files ----

    /// <summary>
    /// A name an import binds: the specifier of the file it is imported from, the name that file exports it by - none for
    /// the file's namespace - whether it is reached by a prefix of its own, and whether TypeScript imports it as a type
    /// alone (<c>import type</c>, <c>{ type X }</c>), no value of it.
    /// </summary>
    private sealed record Binding(string Specifier, string? Export, bool Prefixed, bool Type = false);

    /// <summary>
    /// Each import at the file's top: an <c>import</c> statement, TypeScript's <c>import x = require(...)</c>, an
    /// <c>export ... from</c>, and a <c>const</c>, <c>let</c> or <c>var</c> given a <c>require</c> of a specifier.
    /// </summary>
    private void Directives(int from, int to)
    {
        for (var at = from; at < to; at = _scan.Opens(at) ? _scan.Past(at) : at + 1)
        {
            if (IsStatement(at, "import"))
            {
                Import(at);
                _typeClause = false;
            }
            else if (IsStatement(at, "export"))
            {
                ExportFrom(at);
                _typeClause = false;
            }
            else if (Declares(at))
            {
                Required(at);
            }
        }
    }

    /// <summary>Whether the token at <paramref name="at"/> is the <c>const</c>, <c>let</c> or <c>var</c> of a declaration, and no member's name.</summary>
    private bool Declares(int at) => IsDeclaring(_scan, at) && !IsMember(_scan, _scan.Previous(at));

    /// <summary>An <c>import</c> statement at <paramref name="at"/>: its bindings, each an import of the file it names.</summary>
    private void Import(int at)
    {
        var line = _scan[at].Line;
        var stop = StatementEnd(at, _scan.Count);
        var next = _scan.Next(at);

        // import './side-effect': an import that makes no name visible.
        if (IsText(next))
        {
            if (Specifier(next) is { } bare)
            {
                Run(bare, line, null, [], export: false);
            }

            return;
        }

        // import type ...: the word is the clause's where a binding follows it, and a default import's name otherwise.
        var typeOnly = false;

        if (_typescript && _scan.Is(next, "type") && _scan.Next(next) is var after
            && ((_scan.IsName(after) && !_scan.Is(after, "from")) || _scan.Is(after, "{") || _scan.Is(after, "*")))
        {
            next = after;
            typeOnly = true;
        }

        _typeClause = typeOnly;

        // TypeScript's import x = require('y') and import x = A.B.
        if (_scan.IsName(next) && _scan.Is(_scan.Next(next), "="))
        {
            var value = _scan.Next(_scan.Next(next));

            if (RequireAt(value) is { } required)
            {
                Bind(_scan.Text(next), required.Specifier, null, line);
            }
            else if (_asking is null && Chain(_scan, value, stop).Chain is { } aliased)
            {
                _extract.Import(new ExtractImport(CodeImportForms.Scope, aliased, line) { Prefix = _scan.Text(next) });
            }

            return;
        }

        var from = -1;

        for (var index = next; index < stop; index = _scan.Opens(index) ? _scan.Past(index) : index + 1)
        {
            if (_scan.Is(index, "from") && IsText(_scan.Next(index)))
            {
                from = index;
                break;
            }
        }

        if (from < 0 || Specifier(_scan.Next(from)) is not { } specifier)
        {
            return;
        }

        var named = new List<string>();

        for (var clause = next; clause < from;)
        {
            if (_scan.Is(clause, ","))
            {
                clause = _scan.Next(clause);
            }
            else if (_scan.Is(clause, "*") && _scan.Is(_scan.Next(clause), "as") && _scan.IsName(_scan.Next(_scan.Next(clause))))
            {
                var local = _scan.Next(_scan.Next(clause));
                Bind(_scan.Text(local), specifier, null, line, typeOnly);
                clause = _scan.Next(local);
            }
            else if (_scan.Is(clause, "{"))
            {
                var (inner, past) = _scan.Bounds(clause, from);

                foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, clause + 1, inner, null))
                {
                    if (Specified(pieceStart, pieceEnd) is not var (imported, local, typed))
                    {
                        continue;
                    }

                    if (imported == local && imported != "default")
                    {
                        named.Add(imported);
                        _bindings[local] = new Binding(specifier, imported, Prefixed: false, Type: typeOnly || typed);
                    }
                    else
                    {
                        Bind(local, specifier, imported, line, typeOnly || typed);
                    }
                }

                clause = past;
            }
            else if (_scan.IsName(clause))
            {
                // A default import binds what the file exports by default - a single-file component's is the component
                // it is. A CSS module's is the object of the names it exports, and a file of no script kind besides - an
                // image, data - exports nothing by a name: either's binding is the import's prefix alone, so a member of
                // what it binds is looked for in what the file itself declares and exports. Any other style sheet's is
                // nothing, so nothing is bound through it.
                var local = _scan.Text(clause);

                if (!ExportsNothing(specifier))
                {
                    Bind(local, specifier, "default", line, typeOnly);
                }
                else if (IsStyleSheet(specifier) && !CssExtractor.IsModule(specifier))
                {
                    _bindings[local] = new Binding(specifier, null, Prefixed: true);
                    Run(specifier, line, local, [], export: false);
                }
                else
                {
                    Bind(local, specifier, null, line);
                }

                clause = _scan.Next(clause);
            }
            else
            {
                break;
            }
        }

        if (named.Count > 0)
        {
            Run(specifier, line, null, named, export: false);
        }
    }

    /// <summary>
    /// One specifier of an import's or an export's braces from <paramref name="start"/> to <paramref name="end"/> - past a
    /// <c>type</c> - the name the other file has, the name this one gives it, and whether the <c>type</c> says it is a type
    /// alone; <see langword="null"/> where it is none.
    /// </summary>
    private (string Imported, string Local, bool Type)? Specified(int start, int end)
    {
        var at = start;
        var type = false;

        if (_scan.Is(at, "type") && _scan.Next(at) < end && !_scan.Is(_scan.Next(at), "as"))
        {
            at = _scan.Next(at);
            type = true;
        }

        if ((_scan.IsName(at) ? _scan.Text(at) : IsText(at) ? _scan.Value(at) : null) is not { Length: > 0 } written)
        {
            return null;
        }

        // A string names an export too: a blank one, which no declaration has, still says the file is imported.
        var imported = ExtractText.Whole(written);

        var next = _scan.Next(at);
        var local = _scan.Is(next, "as") && _scan.Next(next) < end && _scan.IsName(_scan.Next(next)) ? _scan.Text(_scan.Next(next)) : imported;
        return (imported, local, type);
    }

    /// <summary>
    /// A binding of <paramref name="local"/> to what the file <paramref name="specifier"/> names exports by
    /// <paramref name="export"/> - its namespace where that is none - reached by a prefix of its own, a type alone where
    /// <paramref name="type"/>: an import by it.
    /// </summary>
    private void Bind(string local, string specifier, string? export, int line, bool type = false)
    {
        _bindings[local] = new Binding(specifier, export, Prefixed: true, type);
        Run(specifier, line, local, export is null ? null : [export], export: false);
    }

    /// <summary>
    /// An <c>export ... from</c> at <paramref name="at"/>: what the file it names exports, made visible to every file that
    /// imports this one - all of it, the names it lists, each by the name it gives it, or its namespace by the name it gives that
    /// (<c>export * as ns from</c>, <see cref="Reexport"/>).
    /// </summary>
    private void ExportFrom(int at)
    {
        var line = _scan[at].Line;
        var stop = StatementEnd(at, _scan.Count);
        var next = _scan.Next(at);

        if (_typescript && _scan.Is(next, "type") && (_scan.Is(_scan.Next(next), "{") || _scan.Is(_scan.Next(next), "*")))
        {
            next = _scan.Next(next);
            _typeClause = true;
        }

        var star = _scan.Is(next, "*");
        var braces = _scan.Is(next, "{");

        if (!star && !braces)
        {
            return;
        }

        var after = star ? _scan.Next(next) : _scan.Past(next);

        // export * as ns from './x': its namespace is this one's importers' by that name, which may be written as a string.
        if (star && _scan.Is(after, "as"))
        {
            var given = _scan.Next(after);
            after = _scan.Next(given);

            if (_scan.Is(after, "from") && after < stop && Specifier(_scan.Next(after)) is { } named
                && (_scan.IsName(given) ? _scan.Text(given) : IsText(given) ? _scan.Value(given) : null) is { Length: > 0 } space)
            {
                Reexport(named, line, null, ExtractText.Whole(space));
            }

            return;
        }

        if (!_scan.Is(after, "from") || after >= stop || Specifier(_scan.Next(after)) is not { } specifier)
        {
            return;
        }

        // export * re-exports every name but the module's default.
        if (star)
        {
            Run(specifier, line, null, null, export: true, hide: ["default"]);
            return;
        }

        var listed = ScanCalls.Split(_scan, next + 1, _scan.Bounds(next, after).Inner, null)
            .Select(piece => Specified(piece.Start, piece.End))
            .OfType<(string Imported, string Local, bool Type)>()
            .ToLookup(specified => specified.Imported == specified.Local);
        var shown = listed[true].Select(specified => specified.Imported).Distinct(StringComparer.Ordinal).ToList();

        if (shown.Count > 0)
        {
            Run(specifier, line, null, shown, export: true);
        }

        foreach (var (imported, local, _) in listed[false])
        {
            Reexport(specifier, line, imported, local);
        }
    }

    /// <summary>
    /// What the file <paramref name="specifier"/> names exports by <paramref name="imported"/>, this one's importers' by
    /// <paramref name="exported"/>: an export of it where the two are one name; else an import that shows it, by the other
    /// name its prefix, which this file's importers take from it (<see cref="ExtractImport.Reexports"/>) - as they do the file's
    /// namespace, where <paramref name="imported"/> is none.
    /// </summary>
    private void Reexport(string specifier, int line, string? imported, string exported)
    {
        var renamed = imported != exported;
        Run(specifier, line, renamed ? exported : null, imported is null ? null : [imported], export: !renamed, reexports: renamed);
    }

    /// <summary>
    /// The declarators after a <c>const</c>, <c>let</c> or <c>var</c> at <paramref name="at"/>'s, each that a
    /// <c>require</c> declares (<see cref="RequireDeclared"/>) bound: a name to the file's namespace, or to the export a
    /// member of it names (<c>require('./x').default</c>); an object pattern each name it takes, by itself or renamed - one
    /// that takes none (<c>{ ...rest }</c>, <c>{}</c>) the file imported, no name of it bound. Another such word in the
    /// statement - one left open - begins declarators that are read at it (<see cref="Directives"/>): each is read once.
    /// </summary>
    private void Required(int at)
    {
        var stop = StatementEnd(at, _scan.Count);
        var boundary = _scan.Is(_scan.LastOf(stop), ";") ? _scan.LastOf(stop) : stop;

        for (var index = _scan.Next(at); index < boundary; index = _scan.Opens(index) ? _scan.Past(index) : index + 1)
        {
            if (Declares(index))
            {
                boundary = index;
            }
        }

        foreach (var (start, end) in Declarators(_scan.Next(at), boundary))
        {
            if (RequireDeclared(start, end) is not { } required)
            {
                continue;
            }

            var line = _scan[start].Line;

            if (_scan.IsName(start))
            {
                Bind(_scan.Text(start), required.Specifier, required.Member, line);
                continue;
            }

            var named = new List<string>();
            var bound = false;

            foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, start + 1, _scan.Match(start), null))
            {
                if (!_scan.IsName(pieceStart))
                {
                    continue;
                }

                var imported = _scan.Text(pieceStart);
                var colon = _scan.Next(pieceStart);
                var local = _scan.Is(colon, ":") && _scan.Next(colon) < pieceEnd && _scan.IsName(_scan.Next(colon)) ? _scan.Text(_scan.Next(colon)) : imported;

                if (local == imported)
                {
                    named.Add(imported);
                    _bindings[local] = new Binding(required.Specifier, imported, Prefixed: false);
                }
                else
                {
                    Bind(local, required.Specifier, imported, line);
                    bound = true;
                }
            }

            if (named.Count > 0 || !bound)
            {
                Run(required.Specifier, line, null, named, export: false);
            }
        }
    }

    /// <summary>
    /// What the declarator from <paramref name="start"/> to <paramref name="end"/> declares a <c>require</c> of, where its
    /// value is one alone (<see cref="RequiredValue"/>): a name - its type written or not - the file's namespace or a member
    /// of it; an object pattern the names it takes, of the namespace alone; <see langword="null"/> where it declares none,
    /// its value code whose calls are read - <c>require('./routes')(app)</c>, <c>{ a } = require('./x').b</c>.
    /// </summary>
    private (string Specifier, string? Member)? RequireDeclared(int start, int end)
    {
        var pattern = _scan.Is(start, "{") && _scan.Match(start) is var close and > 0 && close < end;

        if (!pattern && !_scan.IsName(start))
        {
            return null;
        }

        var cursor = _scan.Next(pattern ? _scan.Match(start) : start);

        if (_scan.Is(cursor, "!"))
        {
            cursor = _scan.Next(cursor);
        }

        var assign = _typescript && _scan.Is(cursor, ":") ? ScanCalls.TopLevel(_scan, _scan.Next(cursor), end, "=", _types) : _scan.Is(cursor, "=") ? cursor : end;

        return assign < end && RequiredValue(_scan.Next(assign)) is { } required && required.Past >= end && !(pattern && required.Member is not null)
            ? (required.Specifier, required.Member)
            : null;
    }

    /// <summary>
    /// The <c>require</c> a value at <paramref name="at"/> is the whole of - <c>require('x')</c>, or a member of what it
    /// answers, <c>require('x').name</c> - its specifier, the member's name, and the index past it; <see langword="null"/>
    /// where the value is more, or none.
    /// </summary>
    private (string Specifier, string? Member, int Past)? RequiredValue(int at)
    {
        if (RequireAt(at) is not { } required)
        {
            return null;
        }

        if (Alone(required.Past))
        {
            return (required.Specifier, null, required.Past);
        }

        var member = _scan.Next(required.Past);
        return _scan.Is(required.Past, ".") && _scan.IsName(member) && Alone(_scan.Next(member)) ? (required.Specifier, _scan.Text(member), _scan.Next(member)) : null;
    }

    /// <summary>Whether a declaration's initializer ends at <paramref name="past"/>: the statement, or the declarator, ends there.</summary>
    private bool Alone(int past) => past >= _scan.Count || _scan.Is(past, ";") || _scan.Is(past, ",") || _scan.Is(past, "}") || _scan[past].Line > _scan[past - 1].EndLine;

    /// <summary>
    /// The specifier a <c>require</c> at <paramref name="at"/> is given, and the index past its call - <c>require('x')</c>,
    /// or TypeScript's <c>require</c> after <c>import x =</c>; <see langword="null"/> where none is there.
    /// </summary>
    private (string Specifier, int Past)? RequireAt(int at)
    {
        var open = _scan.Next(at);

        if (!_scan.Is(at, "require") || !_scan.Is(open, "(") || !IsText(_scan.Next(open)) || _scan.Match(open) is not (var close and > 0))
        {
            return null;
        }

        return Specifier(_scan.Next(open)) is { } specifier && _scan.Next(_scan.Next(open)) == close ? (specifier, _scan.Next(close)) : null;
    }

    /// <summary>Whether <paramref name="named"/> is a name of a value and of nothing called: a constant, an enumeration's among them, or a variable.</summary>
    internal static bool IsOfAValue(ExtractNode named)
    {
        ArgumentNullException.ThrowIfNull(named);
        return named.SubKind is "constant" or "variable";
    }

    /// <summary>
    /// What a specifier names, as Node and TypeScript read it: a path relative to the file where it is <c>.</c> or <c>..</c> or
    /// begins <c>./</c> or <c>../</c> (<see cref="CodeImportForms.Relative"/>); nothing of the tree where it is a network path or
    /// a URL with no scheme (<c>//host/x.js</c>, <see cref="CodeGraphTreeRoot.IsNetwork"/>), a URL or <c>data:</c>
    /// (<see langword="null"/>); the machine's path where it is absolute (<see cref="CodeGraphTreeRoot.IsAbsolute"/>), which
    /// Node reads from the machine's root and TypeScript as a rooted path (<see cref="CodeImportForms.Machine"/>); a package's
    /// address otherwise (<see cref="CodeImportForms.Address"/>). The one reading of a specifier's form - an import's, a package
    /// a decorator's binding comes from, a path a component names.
    /// </summary>
    internal static string? SpecifierForm(string specifier)
    {
        if (specifier is "." or ".." || specifier.StartsWith("./", StringComparison.Ordinal) || specifier.StartsWith("../", StringComparison.Ordinal))
        {
            return CodeImportForms.Relative;
        }

        return CodeGraphTreeRoot.IsNetwork(specifier) || specifier.Contains("://", StringComparison.Ordinal) || specifier.StartsWith("data:", StringComparison.Ordinal) ? null
            : CodeGraphTreeRoot.IsAbsolute(specifier) ? CodeImportForms.Machine
            : CodeImportForms.Address;
    }

    /// <summary>
    /// Whether a project's path mappings may name a file by <paramref name="specifier"/> (<see cref="CodeImportForms.Mapped"/>):
    /// every one that is no path from the importing file, as TypeScript 6.0.3 reads one (<c>src/compiler/path.ts</c>,
    /// <c>pathIsRelative</c>) - a package's name, an absolute path and a URL alike - save a blank one, which names nothing.
    /// </summary>
    internal static bool MayBeMapped(string specifier)
        => !string.IsNullOrWhiteSpace(specifier) && specifier is not ("." or "..") && !ConfigExtends.Relative(specifier);

    /// <summary>Whether a project's path mappings may name a file by <paramref name="specifier"/> as this text imports it: where they may by its form (<see cref="MayBeMapped"/>), and the text is no page's, which no project holds.</summary>
    private bool Mapped(string specifier) => !_page && MayBeMapped(specifier);

    /// <summary>
    /// The run of imports a specifier is imported as, each standing in for the one before it as TypeScript and Node try it:
    /// first what maps names over the file makes of it as it is written - a page's import map and the path mappings of the
    /// projects the file is in, the link's to ask in the order of the language the code is in (<see cref="ExtractImport.TypeScript"/>) -
    /// where one may (<see cref="Mapped"/>); then by a path relative to the file, by its address, as its form says
    /// (<see cref="SpecifierForm"/>) - the specifier as
    /// written, then with each of the language's extensions, then what the directory's <c>package.json</c> says it is loaded as
    /// (<see cref="NodePaths.ManifestOf"/>), then the directory's <c>index</c> with each; a TypeScript file's
    /// <c>.js</c> its source's <c>.ts</c> first; and a name under a package last as it is written, as what the package exports
    /// is asked (<see cref="NodePaths.Exported"/>). One that begins with a <c>#</c> is a name of the file's own package's
    /// (<see cref="CodeImportForms.Own"/>), and no other's (TypeScript 6.0.3, <c>src/compiler/moduleNameResolver.ts</c>,
    /// <c>loadModuleFromImports</c>; Node v24.0.0, <c>lib/internal/modules/esm/resolve.js</c>, <c>packageImportsResolve</c>, and,
    /// since v24.14.0, one that begins <c>#/</c> too). One that names nothing of the tree by its form - a URL - is what a mapping
    /// makes of it alone. One by an absolute
    /// path imports the machine's path, its separators forward ones, which the link reads where the tree stands, and marks its
    /// line a doubt of any file of the file's projects: a bundler or a dev server reads it from the root it serves, which no
    /// file says (<see cref="RootedImport"/>).
    /// </summary>
    private void Run(string specifier, int line, string? prefix, IReadOnlyList<string>? show, bool export, IReadOnlyList<string>? hide = null, bool reexports = false)
    {
        // An import of a framework, whatever it is of, says what the file's tests are of.
        if (JsTests.Framework(JsBound.Of(specifier, null).Module) is { } framework)
        {
            _signs.Add(framework);
        }

        // Which file it is, the compiler says.
        if (_asking is not null)
        {
            return;
        }

        var first = true;

        if (Mapped(specifier))
        {
            Import(CodeImportForms.Mapped, specifier);
        }

        if (SpecifierForm(specifier) is not { } form)
        {
            return;
        }

        var machine = form == CodeImportForms.Machine;

        if (machine && _rooted.Add(line))
        {
            _extract.Dynamic(line, "an import by an absolute path, which a bundler or a dev server reads from the root it serves", RootedImport);
        }

        if (PackageExports.IsOwnName(specifier))
        {
            // No mapping is asked for a page's own code (Mapped), so the page's import map is, as its addresses are.
            if (_page)
            {
                Import(form, specifier);
            }

            Import(CodeImportForms.Own, specifier);
            return;
        }

        foreach (var (target, through) in NodePaths.Places(machine ? CodeGraphIds.Slashed(specifier) : specifier, _typescript, !_typescript, address: form == CodeImportForms.Address))
        {
            Import(form, target, through);
        }

        void Import(string by, string target, string? through = null)
        {
            // Whose file another file says is read as this code's language reads what that one says.
            var said = through is not null || by is CodeImportForms.Mapped or CodeImportForms.Address or CodeImportForms.Own;

            _extract.Import(new ExtractImport(by, target, line) { Prefix = prefix, Show = show, Hide = hide, Export = export, Reexports = reexports, Through = through, TypeScript = _typescript && said, TypeOnly = _typeClause, Fallback = !first });
            first = false;
        }
    }

    /// <summary>
    /// Whether the file <paramref name="specifier"/> names exports nothing by a name: one of no script kind that is no
    /// single-file component - a style sheet, an image, data - as a bundler imports it.
    /// </summary>
    private static bool ExportsNothing(string specifier)
        => NodePaths.AssetExtensions.Contains(NodePaths.ExtensionOf(specifier)) && !ComponentExtensions.Contains(NodePaths.ExtensionOf(specifier));

    /// <summary>Whether the file <paramref name="specifier"/> names is a style sheet, as a bundler imports one.</summary>
    private static bool IsStyleSheet(string specifier) => StyleExtensions.Contains(NodePaths.ExtensionOf(specifier));

    /// <summary>The specifier the string at <paramref name="at"/> is (<see cref="NamedBy"/>); <see langword="null"/> where it is none.</summary>
    private string? Specifier(int at) => NamedBy(_scan, at);

    // ---- What a runner's configuration loads ----

    /// <summary>
    /// What a runner's configuration has the runner load before or around the tests, where the file is one
    /// (<see cref="NpmTools.IsRunnerConfiguration"/>): the value of each key of that name (<see cref="NpmTools.Loads"/>),
    /// whatever object holds it, its strings read as package.json's sections' are (<see cref="NpmTools.Loaded"/>) - from the
    /// root the object that holds it gives as the runner reads one (<see cref="NpmTools.RootOf"/>, <see cref="NpmTools.Root"/>):
    /// a string, or a path joined from <c>__dirname</c> and strings, from the file's own directory where it gives none - each
    /// imported for what loading it does alone, as <c>import './x'</c> is: a string, a list of them, or a path joined from
    /// <c>__dirname</c> and strings; <c>false</c>, <c>null</c> and <c>undefined</c> load nothing, and <c>require.resolve</c> of
    /// a string is imported where it is called. A key of that name inside what another loads is that one's alone. Where an
    /// object on the way to the root spreads another in (<c>...base</c>), which may bring a root - or is held by no other object
    /// and gives no root in a file that gives one, which may place it under a root by a name - its loads are named from every
    /// root the file gives and from its directory. A load named from no root the file gives - or from one a configuration
    /// merged in may give over it: spread into its object, or an argument of <c>mergeConfig</c> after another - where the file
    /// merges in a configuration another file of the tree is, bound by an import of it, is named from that one's roots first
    /// (<see cref="ExtractImport.RootFrom"/>, <see cref="FileExtract.LoadRoots"/>), as Vitest names what its configuration
    /// loads from the root of a Vite configuration it merges in - each file the import may name as the file's language finds
    /// it and as a runner tries a configuration (<see cref="PackageManifest.Module"/>), <c>.mts</c> and <c>.cts</c> among
    /// them. One the file declares as an object it writes -
    /// <c>{ ... }</c> or a <c>define*</c> call of one - and to nothing else is read by its own roots. Any other value - a
    /// variable, a call, a template with a hole - and any root given one - a property of the root's name written alone
    /// (<c>{ root }</c>) among them - or a path from the root of a disk, is marked: what it, or a configuration that merges this
    /// one in, loads may be any file of the file's projects; and so is a
    /// configuration merged in - by <c>mergeConfig</c>, or spread into an object a load is in or that is around one, or one at
    /// the top - the reader cannot place or whose root it cannot tell: a package's, a call's, a file's no runner reads as a
    /// configuration, and a name the file binds to anything but an object it writes - a call's result, another name, an
    /// <c>await</c> - or binds more than once. Every root the file gives the reader reads is the file's
    /// (<see cref="FileExtract.LoadRoots"/>) - one written alone from the directory of the run's configuration, which may be
    /// one that merges this one in, and one joined to <c>__dirname</c> from this file's own (<see cref="ExtractRoot.Beside"/>)
    /// - and none are where they are not all told: a root it gives a value the reader does not read, or a configuration it
    /// merges in from another file under no root of its own or one that may give one over it, whose roots no reader of a
    /// configuration that merges this one in follows. Gone through once, a step a token, and each load's value once.
    /// </summary>
    private void RunnerLoads()
    {
        var name = CodeGraphIds.FileName(_path);

        if (!NpmTools.IsRunnerConfiguration(name))
        {
            return;
        }

        var rule = NpmTools.RootOf(name);
        var frames = new List<LoadFrame>();
        var open = new Stack<LoadFrame>();
        var loads = new List<(string Key, int Value, int End, LoadFrame? Holder)>();

        // The brackets open around a token, the innermost on top; each mergeConfig call's opening parenthesis; each spread
        // into an object.
        var brackets = new Stack<string>();
        var merges = new List<int>();
        var spreads = new List<(int At, LoadFrame Frame)>();

        // The names the file binds to an object it writes, and those it binds otherwise: a name merged in is the file's own
        // only where it is among the first alone.
        var objects = new HashSet<string>(StringComparer.Ordinal);
        var others = new HashSet<string>(StringComparer.Ordinal);

        for (var at = 0; at < _scan.Count;)
        {
            Work.Step();

            if (_scan.Is(at, "{"))
            {
                var frame = new LoadFrame(open.TryPeek(out var outer) ? outer : null);
                frames.Add(frame);
                open.Push(frame);
            }
            else if (_scan.Is(at, "}"))
            {
                open.TryPop(out _);
            }

            if (_scan.Is(at, "{") || _scan.Is(at, "[") || _scan.Is(at, "("))
            {
                brackets.Push(_scan.Text(at));
            }
            else if (_scan.Is(at, "}") || _scan.Is(at, "]") || _scan.Is(at, ")"))
            {
                brackets.TryPop(out _);
            }

            var holder = open.TryPeek(out var top) ? top : null;
            var previous = _scan.Previous(at);

            if (holder is not null && _scan.Is(at, "...") && (_scan.Is(previous, "{") || _scan.Is(previous, ",")))
            {
                holder.Spreads = true;

                if (brackets.TryPeek(out var inner) && inner == "{")
                {
                    spreads.Add((at, holder));
                }
            }

            if (_scan.IsName(at) && _scan.Text(at) == "mergeConfig" && _scan.Is(_scan.Next(at), "("))
            {
                merges.Add(_scan.Next(at));
            }

            // A name the file binds - by a declaration or an assignment - to an object it writes, or to anything else.
            if (_scan.IsName(at) && DeclaringWords.Contains(_scan.Text(at)) && _scan.IsName(_scan.Next(at)))
            {
                (Written(DeclaredValue(_scan.Next(at))) ? objects : others).Add(_scan.Text(_scan.Next(at)));
            }
            else if (_scan.IsName(at) && _scan.Text(at) is "function" or "class" && _scan.IsName(_scan.Next(at)))
            {
                others.Add(_scan.Text(_scan.Next(at)));
            }
            else if (_scan.IsName(at) && _scan.Is(_scan.Next(at), "=") && !_scan.Is(previous, ".") && !_scan.Is(previous, "?.")
                && !(_scan.IsName(previous) && DeclaringWords.Contains(_scan.Text(previous))))
            {
                others.Add(_scan.Text(at));
            }

            // A property of the root's name written alone - { root, test: ... } - gives the root a variable holds, which the
            // reader does not read.
            if (rule is { } shorthand && holder is not null && _scan.IsName(at) && _scan.Text(at) == shorthand.Key
                && (_scan.Is(previous, "{") || _scan.Is(previous, ",")) && (_scan.Is(_scan.Next(at), ",") || _scan.Is(_scan.Next(at), "}")))
            {
                holder.Root = (RunnerRoot.Untold, _scan[at].Line);
            }

            // A key of an object: a name or a string before a colon, where a brace or a comma begins the property.
            var key = _scan.IsName(at) ? _scan.Text(at) : NamedBy(_scan, at);
            var value = _scan.Next(_scan.Next(at));

            if (key is null || !_scan.Is(_scan.Next(at), ":") || !(_scan.Is(previous, "{") || _scan.Is(previous, ",")) || value >= _scan.Count)
            {
                at = _scan.Next(at);
                continue;
            }

            if (rule is { } given && key == given.Key && holder is not null)
            {
                holder.Root = (RootAt(value, ValueEnd(value)), _scan[value].Line);
            }
            else if (NpmTools.Loads.Contains(key))
            {
                // What the value holds is the load's alone: read by its own reading, never as keys of the configuration.
                var end = ValueEnd(value);
                loads.Add((key, value, end, holder));
                at = end;
                continue;
            }

            at = _scan.Next(at);
        }

        // The root each object's loads are named from, the outermost made first: its own; where a root reaches inside, the
        // nearest around it; and whether an object on the way spreads another in - or, held by no other and giving no root in
        // a file that gives one, may be placed under a root by a name (const test = { setupFiles }; export default { root,
        // test }), as one spread in may bring a root.
        var rootGiven = frames.Exists(frame => frame.Root is { Root.Given: true });

        foreach (var frame in frames)
        {
            var outer = rule is { Reaches: true } ? frame.Outer : null;
            frame.From = frame.Root is { Root.Given: true } own ? own : outer?.From;
            frame.Spread = frame.Spreads || (frame.Root is not { Root.Given: true } && (outer?.Spread == true || (frame.Outer is null && rootGiven)));
        }

        // Every root the file gives, for an object that spreads another in, and its directory's, each once.
        var rooted = frames.Select(frame => frame.Root).OfType<(RunnerRoot Root, int Line)>().ToList();

        // A root the reader cannot tell is a doubt of the projects' tests, at each line that gives one: what the file loads, or
        // a configuration that merges it in, may be named from it. Every one it reads is the file's, for such a configuration.
        foreach (var line in rooted.Where(root => root.Root.Unread).Select(root => root.Line).Distinct())
        {
            _extract.Dynamic(line, "the root the files it loads are named from, given a value the reader does not read", NpmTools.RunnerLoad);
        }

        List<ExtractRoot> roots = [.. rooted.Where(root => root.Root.Directory is not null).Select(root => new ExtractRoot(CodeGraphIds.Clean(root.Root.Directory!)) { Beside = root.Root.Beside }).Distinct()];

        // The objects a load is in and those around them, and each at the top: a configuration spread into one may give the
        // root its loads, or a configuration's that merges this one in, are named from. Each object added once.
        var reaching = new HashSet<LoadFrame>(frames.Where(frame => frame.Outer is null));

        foreach (var (_, _, _, holder) in loads)
        {
            for (var frame = holder; frame is not null && reaching.Add(frame); frame = frame.Outer)
            {
                Work.Step();
            }
        }

        // Each configuration the file merges in from elsewhere, by mergeConfig or spread into such an object: each file of the
        // tree's it may be, by an import of it - as the file's language finds it, and as a runner tries a configuration; a doubt
        // where the reader cannot place it or tell its root. Whether one comes after another argument of its mergeConfig, whose
        // root it may give over, and whether one is spread in, before or after a root of the object's own.
        var crosses = new List<IReadOnlyList<string>>();
        var (overridden, spreadIn, unplaced) = (false, false, false);

        foreach (var (source, named, later, spread) in merges.SelectMany(MergedIn).Concat(spreads.Where(one => reaching.Contains(one.Frame)).Select(one => SpreadIn(one.At))))
        {
            Work.Step();
            var text = _scan.Text(source);

            // One the file binds to an object it writes alone: its roots are the file's.
            if (named && !_bindings.ContainsKey(text) && objects.Contains(text) && !others.Contains(text))
            {
                continue;
            }

            List<string> configs = named && _bindings.TryGetValue(text, out var binding) && SpecifierForm(binding.Specifier) == CodeImportForms.Relative
                ? [.. NodePaths.Tried(binding.Specifier, typescript: _typescript, node: !_typescript).Concat(PackageManifest.Module(binding.Specifier)).Select(CodeGraphIds.Clean).Where(path => NpmTools.IsRunnerConfiguration(CodeGraphIds.FileName(path))).Distinct(StringComparer.Ordinal)]
                : [];

            if (configs.Count > 0)
            {
                crosses.Add(configs);
            }
            else
            {
                _extract.Dynamic(_scan[source].Line, "a configuration merged in, whose root - from which what this one loads is named - the reader does not read", NpmTools.RunnerLoad);
                unplaced = true;
            }

            overridden |= later;
            spreadIn |= spread;
        }

        // The roots the file gives, as a configuration that merges this one in names its loads from them: not told where one is
        // given a value the reader does not read, or where one merged in from elsewhere may give the root - under none of the
        // file's own, after one, or spread in - which no reader of a configuration that merges this one in follows.
        if (!rooted.Exists(root => root.Root.Unread) && !((crosses.Count > 0 || unplaced) && (roots.Count == 0 || overridden || spreadIn)))
        {
            _extract.LoadRoots = roots;
        }

        List<string> every = [.. rooted.Select(root => root.Root.Directory).OfType<string>().Prepend(".").Distinct(StringComparer.Ordinal)];

        foreach (var (key, value, end, holder) in loads)
        {
            var line = _scan[value].Line;
            var from = holder?.From;
            var spread = holder?.Spread == true || overridden;

            IReadOnlyList<string> froms = spread ? every : [from?.Root.Directory ?? "."];

            if (LoadedBy(value, end) is not { } texts)
            {
                _extract.Dynamic(line, $"what {key} loads, given a value the reader does not read", NpmTools.RunnerLoad);
                continue;
            }

            // A path joined from __dirname is the file's own directory's, whatever root the runner names the rest from. One named
            // from no root the file gives, or one a configuration merged in may give over it, where the file merges in one of
            // another file, is named from that one's roots first - each file it may be - and from the file's own directory where
            // it is none of the tree's: a run for each. A path of the machine is named from none of them, and is one run.
            foreach (var (text, written) in texts)
            {
                var beside = written || CodeGraphTreeRoot.IsAbsolute(text);

                foreach (var root in beside ? ["."] : froms)
                {
                    List<(string Target, string? Config)> tried = [.. NpmTools.Loaded(text, root).Select(target => (target, (string?)null))];
                    IEnumerable<IReadOnlyList<string>> across = !beside && (from is null || spread) && root == "." ? crosses : [];

                    foreach (var run in across.Select(configs => (List<(string Target, string? Config)>)[.. configs.SelectMany(config => tried.Select(one => (one.Target, (string?)config))), .. tried]).DefaultIfEmpty(tried))
                    {
                        var first = true;

                        foreach (var (target, config) in run)
                        {
                            var form = CodeImportForms.OfPath(target);
                            _extract.Import(new ExtractImport(form, form == CodeImportForms.Relative ? CodeGraphIds.Clean(target) : target, line) { Show = [], Fallback = !first, RootFrom = config });
                            first = false;
                        }
                    }
                }
            }
        }

        // The arguments of the mergeConfig call opened at the parenthesis at <call> whose root the reader does not read in this
        // file - each that is no object and no define* call of one - each with whether it is a name alone and whether another
        // argument comes before it.
        IEnumerable<(int At, bool Named, bool Later, bool Spread)> MergedIn(int call)
            => ScanCalls.Split(_scan, call + 1, _scan.CloseOf(call), _types)
                .Select((argument, index) => (argument.Start, argument.End, Later: index > 0))
                .Where(argument => !_scan.Is(argument.Start, "{") && !(_scan.IsName(argument.Start) && _scan.Text(argument.Start).StartsWith("define", StringComparison.Ordinal) && _scan.Is(_scan.Next(argument.Start), "(")))
                .Select(argument => (argument.Start, _scan.IsName(argument.Start) && _scan.Next(argument.Start) >= argument.End, argument.Later, false));

        // What the spread at <spread> spreads in, with whether it is a name alone; its object reads it wherever it stands.
        (int At, bool Named, bool Later, bool Spread) SpreadIn(int spread)
            => (_scan.Next(spread), _scan.IsName(_scan.Next(spread)) && (_scan.Is(_scan.Next(_scan.Next(spread)), ",") || _scan.Is(_scan.Next(_scan.Next(spread)), "}")), false, true);

        // The token that begins the value a declaration of the name at <bound> binds it to, past a type it is given; -1 where it
        // gives none. A type's tokens are gone through a second time here, a step each.
        int DeclaredValue(int bound)
        {
            var at = _scan.Next(bound);

            if (_scan.Is(at, ":"))
            {
                for (at = _scan.Next(at); at < _scan.Count && !_scan.Is(at, "=") && !_scan.Is(at, ";") && !_scan.Is(at, ","); at = _scan.Opens(at) ? _scan.Past(at) : _scan.Next(at))
                {
                    Work.Step();
                }
            }

            return _scan.Is(at, "=") ? _scan.Next(at) : -1;
        }

        // Whether the value that begins at <value> is an object the file writes: { ... }, or a define* call of one.
        bool Written(int value)
            => value >= 0 && value < _scan.Count && (_scan.Is(value, "{")
                || (_scan.IsName(value) && _scan.Text(value).StartsWith("define", StringComparison.Ordinal) && _scan.Is(_scan.Next(value), "(") && _scan.Is(_scan.Next(_scan.Next(value)), "{")));
    }

    /// <summary>
    /// The root the value from <paramref name="value"/> to <paramref name="end"/> of a runner's configuration gives
    /// (<see cref="NpmTools.Root"/>): a string, or a path joined from <c>__dirname</c> and strings, the file's own directory and
    /// what follows; one the reader cannot tell where it is any other.
    /// </summary>
    private RunnerRoot RootAt(int value, int end)
        => _scan.Next(value) >= end ? NpmTools.Root(NamedBy(_scan, value))
            : !_scan.Is(value, "[") && !_scan.Is(value, "{") && LoadedBy(value, end) is [{ Beside: true } joined] ? NpmTools.Root(joined.Text) with { Beside = true }
            : RunnerRoot.Untold;

    /// <summary>Where the value of a property that begins at <paramref name="value"/> ends: at the comma or the bracket after it, past every group it holds.</summary>
    private int ValueEnd(int value)
    {
        var at = value;

        while (at < _scan.Count && !_scan.Is(at, ",") && !_scan.Is(at, "}") && !_scan.Is(at, "]") && !_scan.Is(at, ")") && !_scan.Is(at, ";"))
        {
            at = _scan.Opens(at) ? _scan.Past(at) : _scan.Next(at);
        }

        return at;
    }

    /// <summary>
    /// The strings the value from <paramref name="value"/> to <paramref name="end"/> of a runner's configuration names the
    /// files it loads by (<see cref="RunnerLoads"/>), each with whether it is from the file's own directory rather than the
    /// runner's root, in the order the file writes them: a string; each one of a list's items and an object's values, however
    /// deep, followed on a stack of its own; a path joined from <c>__dirname</c> and strings - <c>path.join(__dirname,
    /// 'setup.js')</c> - as <c>./</c> and those, from the file's directory; none for <c>true</c>, <c>false</c>, <c>null</c>,
    /// <c>undefined</c>, a number and <c>require.resolve</c> of a string, imported where it is called; <see langword="null"/>
    /// where the reader does not read it, or a part of it.
    /// </summary>
    private List<(string Text, bool Beside)>? LoadedBy(int value, int end)
    {
        var texts = new List<(string Text, bool Beside)>();
        var pending = new Stack<(int Value, int End)>([(value, end)]);

        while (pending.TryPop(out var one))
        {
            Work.Step();

            if (one.Value >= one.End)
            {
                return null;
            }

            if (_scan.Next(one.Value) >= one.End)
            {
                if (NamedBy(_scan, one.Value) is { } text)
                {
                    texts.Add((text, false));
                }
                else if (!(_scan.Is(one.Value, "false") || _scan.Is(one.Value, "true") || _scan.Is(one.Value, "null") || _scan.Is(one.Value, "undefined") || _scan[one.Value].Kind == ScanTokenKind.Number))
                {
                    return null;
                }

                continue;
            }

            // A list's items, an object's values - a transformer's options, a module mapping's files - each read so, the
            // first on top.
            if ((_scan.Is(one.Value, "[") || _scan.Is(one.Value, "{")) && _scan.Past(one.Value) >= one.End)
            {
                var listed = _scan.Is(one.Value, "[");
                var items = ScanCalls.Split(_scan, one.Value + 1, _scan.CloseOf(one.Value), _types);

                for (var at = items.Count - 1; at >= 0; at--)
                {
                    var (start, stop) = items[at];

                    // An object's property is a key, a colon and its value; any other - a spread, a computed key - is not read.
                    var colon = _scan.Next(start);

                    if (!listed && !_scan.Is(colon, ":"))
                    {
                        return null;
                    }

                    pending.Push((listed ? start : _scan.Next(colon), stop));
                }

                continue;
            }

            if (JoinedOrResolved(one.Value, one.End) is not { } joined)
            {
                return null;
            }

            texts.AddRange(joined);
        }

        return texts;
    }

    /// <summary>
    /// What the call from <paramref name="value"/> to <paramref name="end"/> names (<see cref="LoadedBy"/>):
    /// <c>require.resolve</c> of a string none, for it is imported where it is called; <c>path.join</c> or <c>path.resolve</c>
    /// of <c>__dirname</c> and strings the path they make, from the file's directory; <see langword="null"/> for any other.
    /// </summary>
    private List<(string Text, bool Beside)>? JoinedOrResolved(int value, int end)
    {
        // require.resolve('./x'), or path.join(__dirname, 'x'): a name, a dot, the call's name and its parentheses alone.
        var member = _scan.Next(_scan.Next(value));
        var open = _scan.Next(member);

        if (!_scan.IsName(value) || !_scan.Is(_scan.Next(value), ".") || !_scan.Is(open, "(") || _scan.Past(open) < end)
        {
            return null;
        }

        if (_scan.Is(value, "require") && _scan.Is(member, "resolve"))
        {
            return WholeSpecifier(_scan, open) is not null ? [] : null;
        }

        var pieces = ScanCalls.Split(_scan, open + 1, _scan.CloseOf(open), _types);
        var names = pieces.Skip(1).Select(piece => _scan.Next(piece.Start) >= piece.End ? NamedBy(_scan, piece.Start) : null).ToList();

        return (_scan.Is(member, "join") || _scan.Is(member, "resolve")) && pieces.Count > 1 && _scan.Is(pieces[0].Start, "__dirname") && _scan.Next(pieces[0].Start) >= pieces[0].End && names.TrueForAll(piece => piece is not null)
            ? [($"./{string.Join('/', names)}", true)]
            : null;
    }

    /// <summary>
    /// An object a runner's configuration opens (<see cref="RunnerLoads"/>): the one around it, the root it gives and its line,
    /// whether it spreads another in, and - once the file is gone through - the root its loads are named from and whether an
    /// object on the way to that spreads another in.
    /// </summary>
    /// <param name="outer">The object around it; <see langword="null"/> for one at the top.</param>
    private sealed class LoadFrame(LoadFrame? outer)
    {
        public LoadFrame? Outer { get; } = outer;

        public (RunnerRoot Root, int Line)? Root { get; set; }

        public bool Spreads { get; set; }

        public (RunnerRoot Root, int Line)? From { get; set; }

        public bool Spread { get; set; }
    }

    // ---- Statements: what stands at a module's top and in a namespace ----

    /// <summary>
    /// The statement that begins at <paramref name="at"/>, read in <paramref name="frame"/>: a declaration, an export, or
    /// code - what a declaration not exported is seen in being <paramref name="hidden"/>, none where the scope the frame puts
    /// a declaration in says it alone: an open one, seen from everywhere, or a wrapper's body, seen from its own code alone
    /// (<see cref="Wrapping"/>). Answers where the next begins.
    /// </summary>
    private int Statement(int at, int end, ScanFrame frame, QualifiedName? hidden)
    {
        var start = at;
        var marks = new List<string>();
        var decorators = new List<(int Start, int End)>();
        at = Decorators(at, end, marks, decorators);
        var head = at;

        if (at >= end)
        {
            return end;
        }

        if (_scan.Is(at, ";"))
        {
            return at + 1;
        }

        if (IsStatement(at, "import"))
        {
            return StatementEnd(at, end);
        }

        var modifiers = new List<string>();
        var exported = false;
        var isDefault = false;

        if (IsStatement(at, "export"))
        {
            var next = _scan.Next(at);
            var listed = _typescript && _scan.Is(next, "type") && _scan.Is(_scan.Next(next), "{") ? _scan.Next(next) : next;

            // export ... from, read with the imports; export { a, b as c }; TypeScript's export = and export as namespace.
            if (_scan.Is(listed, "*") || (_scan.Is(listed, "{") && _scan.Is(_scan.Past(listed), "from")) || _scan.Is(listed, "as") || _scan.Is(listed, "import"))
            {
                return StatementEnd(at, end);
            }

            if (_scan.Is(listed, "{"))
            {
                ExportList(listed, end);
                return StatementEnd(at, end);
            }

            if (_scan.Is(listed, "="))
            {
                var assigned = _scan.Next(listed);

                if (_scan.IsName(assigned) && IsEnded(_scan.Next(assigned), end))
                {
                    Export(_scan.Text(assigned), "default", _scan[assigned].Line);
                }

                return StatementEnd(at, end);
            }

            exported = true;
            modifiers.Add("export");
            at = next;

            if (_scan.Is(at, "default"))
            {
                isDefault = true;
                modifiers.Add("default");
                at = _scan.Next(at);

                // export default name;
                if (_scan.IsName(at) && !IsDeclarationWord(at) && IsEnded(_scan.Next(at), end))
                {
                    Export(_scan.Text(at), "default", _scan[at].Line);
                    return StatementEnd(at, end);
                }
            }

            at = Decorators(at, end, marks, decorators);
        }

        // A default export is exported by the name default alone: its own name is the module's, as an alias's is.
        var seenIn = exported && !isDefault ? null : hidden;

        while (true)
        {
            if (_typescript && _scan.Is(at, "declare") && _scan.IsName(_scan.Next(at)))
            {
                modifiers.Add("declare");
            }
            else if (_typescript && _scan.Is(at, "abstract") && _scan.Is(_scan.Next(at), "class"))
            {
                modifiers.Add("abstract");
            }
            else if (_scan.Is(at, "async") && _scan.Is(_scan.Next(at), "function"))
            {
                modifiers.Add("async");
            }
            else
            {
                break;
            }

            at = _scan.Next(at);
        }

        var ambient = _declarations || modifiers.Contains("declare", StringComparer.Ordinal);

        if (_scan.Is(at, "class"))
        {
            return Class(start, head, at, end, frame, modifiers, marks, decorators, seenIn, isDefault ? "default" : null, nameIsDefault: isDefault, ambient);
        }

        if (_typescript && _scan.Is(at, "interface") && _scan.IsName(_scan.Next(at)))
        {
            if (isDefault)
            {
                Export(_scan.Text(_scan.Next(at)), "default", _scan[at].Line);
            }

            return Interface(start, head, _scan.Next(at), end, frame, modifiers, marks, seenIn);
        }

        if (_typescript && (_scan.Is(at, "enum") || (_scan.Is(at, "const") && _scan.Is(_scan.Next(at), "enum"))))
        {
            if (_scan.Is(at, "const"))
            {
                modifiers.Add("const");
                at = _scan.Next(at);
            }

            if (_scan.IsName(_scan.Next(at)))
            {
                return Enum(start, head, _scan.Next(at), end, frame, modifiers, marks, seenIn);
            }
        }

        if (_typescript && _scan.Is(at, "type") && _scan.IsName(_scan.Next(at)) && (_scan.Is(_scan.Next(_scan.Next(at)), "=") || _scan.Is(_scan.Next(_scan.Next(at)), "<")))
        {
            return TypeAlias(start, head, _scan.Next(at), end, frame, modifiers, marks, seenIn);
        }

        if (_typescript && (_scan.Is(at, "namespace") || _scan.Is(at, "module")) && (_scan.IsName(_scan.Next(at)) || IsText(_scan.Next(at))))
        {
            // An ambient module, named by a string, is every file's: what it declares is a module another file imports.
            return Namespace(start, head, _scan.Next(at), end, frame, modifiers, marks, IsText(_scan.Next(at)) ? null : seenIn, ambient);
        }

        if (_typescript && ambient && _scan.Is(at, "global") && _scan.Is(_scan.Next(at), "{"))
        {
            return Global(_scan.Next(at), end, frame);
        }

        if (_scan.Is(at, "function"))
        {
            return Function(start, head, at, end, frame, modifiers, marks, decorators, seenIn, isDefault, ambient);
        }

        if ((_scan.Is(at, "const") || _scan.Is(at, "let") || _scan.Is(at, "var")) && (_scan.IsName(_scan.Next(at)) || _scan.Opens(_scan.Next(at))))
        {
            return Variables(start, head, at, end, frame, modifiers, marks, decorators, seenIn, ambient);
        }

        if (isDefault)
        {
            return DefaultExport(start, head, at, end, frame, marks, decorators);
        }

        if (CommonJs(start, at, end, frame) is var common and > 0)
        {
            return common;
        }

        // A constructor function assigned to a chain whose prototype the file writes - App.Cart = function () {} - is the type it is.
        if (AssignedConstructor(start, head, at, end, frame, marks, decorators) is var constructed and >= 0)
        {
            return constructed;
        }

        // A member a statement adds to a type from outside its body - X.prototype.y = function () {} - is a member of that type.
        if (Prototyped(start, head, at, end, frame, marks, decorators) is var prototyped and >= 0)
        {
            return prototyped;
        }

        // At the file's top, an AMD factory's return is the module's export, and a wrapper's body is read as the top is.
        if (IsTop(frame))
        {
            if (_factory && _scan.Is(at, "return"))
            {
                return Factory(at, end, frame);
            }

            if (Wrapped(at, end) is { } wrapped)
            {
                return Wrapper(at, end, wrapped, frame);
            }
        }

        // Code: what it calls is the module's - but the CommonJS exports its blocks hold, read as the top's are.
        var stop = StatementEnd(at, end);
        NestedCommonJs(at, stop, frame);
        return stop;
    }

    /// <summary>
    /// The CommonJS exports a statement of code at a module's top, from <paramref name="from"/> to <paramref name="to"/>,
    /// holds where a statement begins in its blocks - <c>if (typeof module !== 'undefined') { module.exports = ... }</c> -
    /// each read as one at the top is (<see cref="CommonJs"/>), on a walk of the file's, so what each declares is read
    /// before the next; once they are, the rest - whose calls are the module's - read as code, in order.
    /// </summary>
    private void NestedCommonJs(int from, int to, ScanFrame frame)
    {
        var rest = new List<(int From, int To)>();
        var begins = from;

        void Rest()
        {
            rest.Add((begins, to));

            foreach (var (codeFrom, codeTo) in rest.Where(span => span.To > span.From))
            {
                Defer(() => Calls(_text, codeFrom, codeTo, null, new Locals(), null));
            }
        }

        if (!_module || frame.Parent is not null)
        {
            Rest();
            return;
        }

        _walks.Walk(
            from,
            to,
            at =>
            {
                if (at == from || !(_scan.Is(at, "module") || _scan.Is(at, "exports")) || IsMember(_scan, _scan.Previous(at))
                    || !(_scan.Is(_scan.Previous(at), "{") || _scan.Is(_scan.Previous(at), ";") || _scan.Is(_scan.Previous(at), "}") || _scan.Is(_scan.Previous(at), ")")))
                {
                    return at + 1;
                }

                if (CommonJs(at, at, to, frame) is var past and > 0)
                {
                    rest.Add((begins, at));
                    begins = past;
                    return past;
                }

                return at + 1;
            },
            end: Rest);
    }

    /// <summary>Whether the token at <paramref name="at"/> begins a declaration after <c>export default</c>: <c>class</c>, <c>function</c>, <c>async function</c>, <c>abstract class</c>, <c>interface</c>.</summary>
    private bool IsDeclarationWord(int at)
        => _scan.Is(at, "class") || _scan.Is(at, "function") || _scan.Is(at, "interface")
            || (_scan.Is(at, "async") && _scan.Is(_scan.Next(at), "function")) || (_scan.Is(at, "abstract") && _scan.Is(_scan.Next(at), "class"));

    /// <summary>Whether a statement ends at <paramref name="at"/>: a <c>;</c>, a closing brace, the text's end, or a line break before it.</summary>
    private bool IsEnded(int at, int end)
        => at >= end || at >= _scan.Count || _scan.Is(at, ";") || _scan.Is(at, "}") || _scan[at].Line > _scan[_scan.Previous(at)].EndLine;

    /// <summary>An export list - <c>{ a, b as c }</c> - at <paramref name="open"/>: each name exported by the name it is given, once the file is read.</summary>
    private void ExportList(int open, int end)
    {
        var inner = _scan.Bounds(open, end).Inner;

        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, open + 1, inner, null))
        {
            if (Specified(pieceStart, pieceEnd) is var (local, exported, _))
            {
                Export(local, exported, _scan[pieceStart].Line);
            }
        }
    }

    /// <summary>
    /// What an <c>export default</c> at <paramref name="at"/> exports that is no declaration: a function or an arrow, a
    /// function named <c>default</c>; any other value, a variable so named, what it calls its own.
    /// </summary>
    private int DefaultExport(int start, int head, int at, int end, ScanFrame frame, List<string> marks, List<(int Start, int End)> decorators)
    {
        var stop = StatementEnd(at, end);
        var boundary = _scan.Is(_scan.LastOf(stop), ";") ? _scan.LastOf(stop) : stop;

        if (FunctionAt(at, boundary) is { } function)
        {
            Bound(start, head, at, "default", function, frame, marks, decorators, ["export", "default"], "function", seenIn: null, exports: null);
            return stop;
        }

        var key = _extract.Add(new ExtractNode(Id(frame.Qualify("default")), CodeNodeKinds.Member, "default", frame.Qualify("default"), _scan[start].Line, _scan[_scan.LastOf(stop)].EndLine, _scan.Signature(head, at))
        {
            SubKind = "variable",
            Scope = frame.Scope,
            Parent = frame.Parent,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = ["export", "default", .. marks],
        });

        Registered(key, frame, "default");
        Placed(key, start, start, _scan.LastOf(stop));

        if (_component && OptionsAt(at, boundary) is var open and >= 0)
        {
            Options(at, open, boundary, key, frame);
            return stop;
        }

        Defer(() => Calls(_text, at, boundary, key, new Locals(), null));
        return stop;
    }

    // ---- A component's options ----

    /// <summary>
    /// Where the options object a component's default export from <paramref name="at"/> writes begins: the object itself,
    /// or the first argument of the call it is given to - <c>defineComponent({...})</c>, <c>Vue.extend({...})</c>; -1
    /// where it writes neither.
    /// </summary>
    private int OptionsAt(int at, int end)
    {
        if (_scan.Is(at, "{"))
        {
            return at;
        }

        if (!_scan.IsName(at))
        {
            return -1;
        }

        var past = ChainAt(_scan, at, end).Past;

        if (_typescript && _scan.Is(past, "<"))
        {
            past = Angle(_scan, past, end);
        }

        return _scan.Is(past, "(") && _scan.Next(past) is var first && first < end && _scan.Is(first, "{") ? first : -1;
    }

    /// <summary>
    /// A component's options object at <paramref name="open"/>, its default export's node <paramref name="key"/>, read as
    /// Vue reads one: each key of its <c>methods</c> and its <c>computed</c>, each prop and each injection its
    /// <c>props</c> and its <c>inject</c> name - an array's strings or an object's keys - and each function it holds,
    /// <c>data</c>, <c>setup</c> and a lifecycle hook among them, a member of the component, on its own lines, with the
    /// code it holds; each property <c>data()</c> and <c>setup()</c> return a member too; each key of its <c>watch</c> a
    /// use of the member it watches, a handler a string names a call of that method and every handler's code the
    /// component's; and everything else it holds - its name, its components, the call it is given to - the component's
    /// code.
    /// </summary>
    private void Options(int at, int open, int end, QualifiedName key, ScanFrame frame)
    {
        var close = Math.Min(_scan.Bounds(open, end).Inner, end);
        var members = frame.Inside(frame.Prefix, frame.Scope, key, frame.Owner);
        var seenIn = _module ? QualifiedName.Of(_path) : null;

        Code(at, open, key);
        Code(Math.Min(close + 1, end), end, key);

        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, open + 1, close, null))
        {
            var option = _scan.IsName(pieceStart) ? _scan.Text(pieceStart) : null;
            var valueAt = option is not null && _scan.Is(_scan.Next(pieceStart), ":") ? _scan.Next(_scan.Next(pieceStart)) : -1;
            var opens = valueAt >= 0 && valueAt < pieceEnd ? _scan.Text(valueAt) : null;

            switch (option, opens)
            {
                case ("methods" or "computed", "{"):
                    OptionMembers(valueAt, pieceEnd, key, members, option == "methods" ? "method" : "computed", seenIn);
                    continue;

                case ("props" or "inject", "{"):
                    OptionMembers(valueAt, pieceEnd, key, members, "property", seenIn);
                    continue;

                case ("props" or "inject", "["):
                    foreach (var (itemStart, itemEnd) in ScanCalls.Split(_scan, valueAt + 1, Math.Min(_scan.Bounds(valueAt, pieceEnd).Inner, pieceEnd), null))
                    {
                        if (_scan.Next(itemStart) >= itemEnd && MemberName(itemStart) is { } listed)
                        {
                            OptionMember(itemStart, itemEnd, listed, members, "property", seenIn);
                        }
                    }

                    Code(pieceStart, pieceEnd, key);
                    continue;

                case ("watch", "{"):
                    Watched(valueAt, pieceEnd, key);
                    continue;
            }

            if (OptionFunction(pieceStart, pieceEnd) is var (nameAt, function))
            {
                var name = _scan.Text(nameAt);
                var own = Callable(pieceStart, pieceStart, nameAt, name, function, members, [], [], [], "method", seenIn, exports: null);

                // data, setup, a hook, a guard: the framework runs it wherever it makes the component, and no name calls it.
                _extract.Change(own, node => node with { WithHolder = true });

                if (name is "data" or "setup")
                {
                    Returned(function, members, seenIn);
                }

                continue;
            }

            Code(pieceStart, pieceEnd, key);
        }
    }

    /// <summary>
    /// The keys of an option's object at <paramref name="open"/> - a <c>methods</c>', a <c>computed</c>'s, a
    /// <c>props</c>' - each a member of the component of <paramref name="subKind"/> over its piece: a function its
    /// function, a value a member whose code is what the value holds; a key written alone names the script's own
    /// declaration, already the component's, and is its code. A key among <paramref name="hashes"/> whose value is an object is
    /// read by the framework's own rule (<see cref="Watched"/>), and the functions its constructor calls
    /// (<see cref="BackboneMakes"/>) are run as one is; a value is a member of <paramref name="fields"/> where it is given,
    /// as a Backbone object's fields are.
    /// </summary>
    private void OptionMembers(int open, int end, QualifiedName? key, ScanFrame members, string subKind, QualifiedName? seenIn, IReadOnlyDictionary<string, Hash>? hashes = null, string? fields = null, List<string>? modifiers = null, string? extends = null)
    {
        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, open + 1, Math.Min(_scan.Bounds(open, end).Inner, end), null))
        {
            var name = MemberName(pieceStart);
            var next = _scan.Next(pieceStart);

            // A hash the framework reads by its own rule: a Backbone object's events or routes.
            if (name is not null && hashes is not null && key is { } owner && _scan.Is(next, ":") && _scan.Is(_scan.Next(next), "{") && hashes.TryGetValue(name, out var hash))
            {
                Watched(_scan.Next(next), pieceEnd, owner, hash);
                continue;
            }

            QualifiedName? made = null;

            if (MethodNameAt(pieceStart, pieceEnd) is var methodAt and >= 0 && FunctionAt(methodAt, pieceEnd, methodName: true) is { } method)
            {
                made = Callable(pieceStart, pieceStart, methodAt, _scan.Text(methodAt), method, members, [], [], [.. modifiers ?? []], subKind, seenIn, exports: null, extends);
            }
            else if (name is not null && _scan.Is(next, ":") && FunctionAt(_scan.Next(next), pieceEnd) is { } function)
            {
                made = Callable(pieceStart, pieceStart, _scan.Next(next), name, function, members, [], [], [.. modifiers ?? []], subKind, seenIn, exports: null, extends);
            }
            else if (name is not null && _scan.Is(next, ":"))
            {
                var member = OptionMember(pieceStart, pieceEnd, name, members, fields ?? subKind, seenIn, modifiers, extends);
                var valueAt = _scan.Next(next);
                Defer(() => Calls(_text, valueAt, pieceEnd, member, new Locals(), null));
            }
            else
            {
                Code(pieceStart, pieceEnd, key);
            }

            if (made is not null && hashes is not null && BackboneMakes.Contains(_extract.Node(made).Name))
            {
                _extract.Change(made, node => node with { WithHolder = true });
            }
        }
    }

    /// <summary>A member of the component named <paramref name="name"/> over the piece from <paramref name="start"/> to <paramref name="end"/>, with <paramref name="modifiers"/> and extending the type <paramref name="extends"/> where they are given; answers its key.</summary>
    private QualifiedName OptionMember(int start, int end, string name, ScanFrame members, string subKind, QualifiedName? seenIn, List<string>? modifiers = null, string? extends = null)
    {
        var key = _extract.Add(new ExtractNode(Id(members.Qualify(name)), CodeNodeKinds.Member, name, members.Qualify(name), _scan[start].Line, _scan[_scan.LastOf(end)].EndLine, ExtractText.Signature(name))
        {
            SubKind = subKind,
            Scope = members.Scope,
            Parent = members.Parent,
            SeenIn = seenIn,
            Modifiers = modifiers is { Count: > 0 } ? [.. modifiers] : [],
            Extends = extends,
            Joined = extends is not null,
            MembersByReceiver = extends is not null,
        });

        Placed(key, NameAt(start, end, name), start, _scan.LastOf(end));
        return key;
    }

    /// <summary>
    /// The function an option's piece from <paramref name="start"/> writes - <c>data() { }</c>, <c>mounted: function () { }</c>,
    /// <c>setup: () =&gt; ...</c> - with where its name stands; <see langword="null"/> where it writes none.
    /// </summary>
    private (int NameAt, FunctionShape Function)? OptionFunction(int start, int end)
    {
        if (MethodNameAt(start, end) is var methodAt and >= 0 && FunctionAt(methodAt, end, methodName: true) is { } method)
        {
            return (methodAt, method);
        }

        return _scan.IsName(start) && _scan.Is(_scan.Next(start), ":") && FunctionAt(_scan.Next(_scan.Next(start)), end) is { } function ? (start, function) : null;
    }

    /// <summary>
    /// Each property the object <paramref name="function"/> - <c>data</c>, <c>setup</c> - returns at its body's own level
    /// names, or its arrow's body is: a member of the component over its piece, its code the function's.
    /// </summary>
    private void Returned(FunctionShape function, ScanFrame members, QualifiedName? seenIn)
    {
        var objects = new List<int>();

        if (function.Arrow)
        {
            var body = _scan.Next(function.Body);

            if (_scan.Is(body, "(") && _scan.Is(_scan.Next(body), "{"))
            {
                objects.Add(_scan.Next(body));
            }
        }
        else if (function.Body >= 0)
        {
            for (var at = function.Body + 1; at < function.Last && at < _scan.Count; at = _scan.Opens(at) ? Math.Max(_scan.Past(at), at + 1) : at + 1)
            {
                if (_scan.Is(at, "return") && _scan.Is(_scan.Next(at), "{"))
                {
                    objects.Add(_scan.Next(at));
                }
            }
        }

        foreach (var open in objects)
        {
            var end = Math.Min(_scan.Past(open), function.Last + 1);

            foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, open + 1, Math.Min(_scan.Bounds(open, end).Inner, end), null))
            {
                if ((MethodNameAt(pieceStart, pieceEnd) is var methodAt and >= 0 ? _scan.Text(methodAt) : MemberName(pieceStart)) is { } name)
                {
                    OptionMember(pieceStart, pieceEnd, name, members, "field", seenIn);
                }
            }
        }
    }

    /// <summary>
    /// A component's <c>watch</c> option at <paramref name="open"/> (<see cref="Hash.Watch"/>): each key a use of the member it
    /// watches - the first name of a path - a handler a string names a call of that method, and every handler's code the
    /// component's. A Backbone object's <c>events</c> hash (<see cref="Hash.Events"/>): each key a use of every rule its selector
    /// names - <c>'click .save'</c> the rule <c>.save</c> - and a handler a string names a call of that method; its <c>routes</c>
    /// (<see cref="Hash.Routes"/>): each handler a string names a call of that method, as a watch's does.
    /// </summary>
    private void Watched(int open, int end, QualifiedName key, Hash hash = Hash.Watch)
    {
        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, open + 1, Math.Min(_scan.Bounds(open, end).Inner, end), null))
        {
            var next = _scan.Next(pieceStart);
            var valueAt = _scan.Next(next);

            if (hash == Hash.Watch && MemberName(pieceStart, path: true) is { } watched)
            {
                _extract.Reference(key, CodeEdgeKinds.Uses, watched, _scan[pieceStart].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.This));
            }

            // An event's selector names the rules that style the element the handler is bound to: a use of each, as markup's class is.
            if (hash == Hash.Events && IsText(pieceStart) && _scan.Value(pieceStart) is { } selector)
            {
                foreach (Match rule in EventRules.Matches(selector))
                {
                    _extract.Reference(key, CodeEdgeKinds.Uses, rule.Value, _scan[pieceStart].Line, qualifier: MarkupDialect.Selector);
                }
            }

            if (_scan.Is(next, ":") && valueAt < pieceEnd && _scan.Next(valueAt) >= pieceEnd && MemberName(valueAt) is { } method && IsText(valueAt))
            {
                _extract.Reference(key, CodeEdgeKinds.Calls, method, _scan[valueAt].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.This));
            }

            Code(pieceStart, pieceEnd, key);
        }
    }

    /// <summary>What an object a framework is given holds, each read as the framework reads it.</summary>
    private enum Hash
    {
        /// <summary>A Vue component's <c>watch</c>: a key a path, a handler the method it names.</summary>
        Watch,

        /// <summary>A Backbone object's <c>events</c>: a key an event and a selector, a handler the method it names.</summary>
        Events,

        /// <summary>A Backbone router's <c>routes</c>: a key a path, a handler the method it names.</summary>
        Routes,
    }

    /// <summary>The rules an event's selector names, as Backbone binds a handler to an element: each class's and each id's, with its marker.</summary>
    private static readonly Regex EventRules = LinearRegex.Compile(@"[.#][A-Za-z_][\w-]*");

    /// <summary>
    /// The name the token at <paramref name="at"/> gives a member: a name, or a string's value that is one - the first
    /// name of a path where <paramref name="path"/>, as a <c>watch</c> key writes one; <see langword="null"/> otherwise.
    /// </summary>
    private string? MemberName(int at, bool path = false)
    {
        var written = _scan.IsName(at) ? _scan.Text(at) : IsText(at) ? _scan.Value(at) : null;

        if (written is null)
        {
            return null;
        }

        var name = path ? written.Split('.')[0] : written;
        return name.Length > 0 && (char.IsLetter(name[0]) || name[0] is '_' or '$') && name.All(character => char.IsLetterOrDigit(character) || character is '_' or '$') ? name : null;
    }

    /// <summary>
    /// The props a <c>&lt;script setup&gt;</c>'s <c>defineProps</c> at <paramref name="at"/> - past its name - declares,
    /// each a member of the component at the script's top, as Vue gives its template them: an array's strings, an object's
    /// keys, the keys of the type it is given - one written there, or an interface or a type alias of an object type the
    /// script declares at its top.
    /// </summary>
    private void DefinedProps(int at, int end)
    {
        var top = new ScanFrame(_scope, _scope, null, null);
        var seenIn = _module ? QualifiedName.Of(_path) : null;
        var keys = new List<int>();

        if (_typescript && _scan.Is(at, "<"))
        {
            var type = _scan.Next(at);

            if (_scan.Is(type, "{"))
            {
                keys.AddRange(TypeKeys(type, Math.Min(_scan.Bounds(type, end).Inner, end)));
            }
            else if (_scan.IsName(type) && _typeBodies.TryGetValue(_scan.Text(type), out var body))
            {
                keys.AddRange(TypeKeys(body.Open, body.Inner));
            }

            at = Angle(_scan, at, end);
        }

        if (_scan.Is(at, "(") && _scan.Next(at) is var argument && argument < end && (_scan.Is(argument, "[") || _scan.Is(argument, "{")))
        {
            foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, argument + 1, Math.Min(_scan.Bounds(argument, end).Inner, end), null))
            {
                if (_scan.Is(argument, "[") ? _scan.Next(pieceStart) >= pieceEnd && IsText(pieceStart) : _scan.IsName(pieceStart) || IsText(pieceStart))
                {
                    keys.Add(pieceStart);
                }
            }
        }

        foreach (var key in keys)
        {
            if (MemberName(key) is { } name)
            {
                OptionMember(key, key + 1, name, top, "property", seenIn);
            }
        }
    }

    /// <summary>The tokens that name the members of the object type at <paramref name="open"/>: each first in its member, its type passed over.</summary>
    private IEnumerable<int> TypeKeys(int open, int inner)
    {
        var first = true;

        for (var at = open + 1; at < inner && at < _scan.Count; at = _scan.Opens(at) ? Math.Max(_scan.Past(at), at + 1) : at + 1)
        {
            if (_scan.Is(at, ";") || _scan.Is(at, ","))
            {
                first = true;
                continue;
            }

            first |= _scan[at].Line > _scan[_scan.Previous(at)].EndLine && at > open + 1;

            if (first && _scan.Is(at, "readonly") && _scan.IsName(_scan.Next(at)))
            {
                continue;
            }

            if (first && (_scan.IsName(at) || IsText(at)) && (_scan.Is(_scan.Next(at), ":") || _scan.Is(_scan.Next(at), "?") || _scan.Is(_scan.Next(at), "(")))
            {
                yield return at;
            }

            first = false;
        }
    }

    /// <summary>Reads the tokens from <paramref name="from"/> to <paramref name="to"/> as code of the node of <paramref name="key"/> - the file's top's where none is given - once the file's declarations are read.</summary>
    private void Code(int from, int to, QualifiedName? key)
    {
        if (from < to)
        {
            Defer(() => Calls(_text, from, to, key, new Locals(), null));
        }
    }

    /// <summary>
    /// A CommonJS export at <paramref name="at"/> - <c>module.exports = ...</c>, <c>module.exports.x = ...</c>,
    /// <c>exports.x = ...</c> - what it assigns exported by its name, <c>default</c> for the whole of it
    /// (<see cref="ExportedValue"/>), at the file's top or a wrapper's; answers where the next statement begins, or 0 where none
    /// is there.
    /// </summary>
    private int CommonJs(int start, int at, int end, ScanFrame frame)
    {
        if (frame.Parent is not null || !_module)
        {
            return 0;
        }

        var next = _scan.Next(at);
        int target;

        if (_scan.Is(at, "module") && _scan.Is(next, ".") && _scan.Is(_scan.Next(next), "exports"))
        {
            target = _scan.Next(_scan.Next(next));
        }
        else if (_scan.Is(at, "exports") && _scan.Is(next, "."))
        {
            target = next;
        }
        else
        {
            return 0;
        }

        string exported;
        int assign;

        if (_scan.Is(target, "="))
        {
            (exported, assign) = ("default", target);
        }
        else if (_scan.Is(target, ".") && _scan.IsName(_scan.Next(target)) && _scan.Is(_scan.Next(_scan.Next(target)), "="))
        {
            (exported, assign) = (_scan.Text(_scan.Next(target)), _scan.Next(_scan.Next(target)));
        }
        else
        {
            return 0;
        }

        var stop = StatementEnd(at, end);
        ExportedValue(start, assign, _scan.Next(assign), stop, exported, frame, _scan[at].Line);
        return stop;
    }

    /// <summary>
    /// What a module exports by <paramref name="exported"/> - <c>default</c> for the whole of it - given the value at
    /// <paramref name="value"/> of the statement from <paramref name="start"/> to <paramref name="stop"/>, its head written to
    /// <paramref name="head"/>: a CommonJS export's (<see cref="CommonJs"/>) and an AMD factory's <c>return</c>
    /// (<see cref="Factory"/>) alike. A name the module declares or binds exported by it; a <c>require</c>'s file re-exported - all
    /// of it by <c>default</c>, its namespace alone by any other name; an object given the whole export each of its names and
    /// functions (<see cref="ExportedObject"/>); a class, a function or any other value declared where it is written - named by
    /// its own name where a class or a default's function expression writes one, by <paramref name="exported"/> otherwise - and
    /// exported by the one rule every export is (<see cref="Export(QualifiedName, string, int)"/>), so what a wrapper's body
    /// declares so is its importers' as what the file's top declares is.
    /// </summary>
    private void ExportedValue(int start, int head, int value, int stop, string exported, ScanFrame frame, int line)
    {
        var boundary = _scan.Is(_scan.LastOf(stop), ";") ? _scan.LastOf(stop) : stop;

        if (value >= boundary)
        {
            return;
        }

        if (_scan.IsName(value) && _scan.Next(value) >= boundary && !Reserved.Contains(_scan.Text(value)))
        {
            Export(_scan.Text(value), exported, line);
        }
        else if (RequireAt(value) is { } required && required.Past >= boundary)
        {
            // module.exports = require('./x') is ./x's every name; exports.k = require('./x') its namespace alone, by k.
            Run(required.Specifier, line, null, exported == "default" ? null : [], export: exported == "default");
            _required.Add(required.Specifier);
        }
        else if (exported == "default" && _scan.Is(value, "{") && _scan.Bounds(value, boundary).Past >= boundary)
        {
            ExportedObject(value, boundary, frame);
        }
        else if (_scan.Is(value, "class"))
        {
            var name = _scan.IsName(_scan.Next(value)) && !_scan.Is(_scan.Next(value), "extends") ? _scan.Text(_scan.Next(value)) : exported;

            if (DeclaredClass(start, start, value, boundary, frame, [], [], [], seenIn: _scope, name, nameIsDefault: false, ambient: false).Key is { } key)
            {
                Export(key, exported, line);
            }
        }
        else if (FunctionAt(value, boundary) is { } function)
        {
            var name = function.Name >= 0 && exported == "default" ? _scan.Text(function.Name) : exported;
            Export(Callable(start, start, value, name, function, frame, [], [], [], "function", seenIn: _scope, exports: null), exported, line);
        }
        else
        {
            var key = _extract.Add(new ExtractNode(Id(frame.Qualify(exported)), CodeNodeKinds.Member, exported, frame.Qualify(exported), _scan[start].Line, _scan[_scan.LastOf(stop)].EndLine, _scan.Signature(start, head))
            {
                SubKind = "variable",
                Scope = frame.Scope,
                Summary = ScanComments.Summary(_scan, start),
                SeenIn = _scope,

                // The whole export, made as the file is loaded: a name a require binds reaches its members, and never it.
                WithHolder = exported == "default",
            });

            Registered(key, frame, exported);
            Placed(key, exported == "default" ? start : NameAt(start, head, exported), start, _scan.LastOf(stop));
            Export(key, exported, line);
            Defer(() => Calls(_text, value, boundary, key, new Locals(), null));
        }
    }

    /// <summary>
    /// The object literal <c>module.exports</c> - or an AMD factory's <c>return</c> - is given at <paramref name="open"/>: each
    /// name it takes by itself (<c>{ a }</c>) or as another's (<c>{ b: c }</c>) exported by its key, each function it holds a
    /// function of its key exported by it.
    /// </summary>
    private void ExportedObject(int open, int end, ScanFrame frame)
    {
        var inner = Math.Min(_scan.Bounds(open, end).Inner, end);

        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, open + 1, inner, null))
        {
            var key = _scan.IsName(pieceStart) ? _scan.Text(pieceStart) : null;
            var next = _scan.Next(pieceStart);
            var line = _scan[pieceStart].Line;

            // ...require('./b'): every name the file exports, as an export * is.
            if (_scan.Is(pieceStart, "...") && RequireAt(next) is { } spread && spread.Past >= pieceEnd)
            {
                Run(spread.Specifier, line, null, null, export: true, hide: ["default"]);
                continue;
            }

            // key: require('./a') - the file is imported, its namespace no name of this one's importers.
            if (key is not null && _scan.Is(next, ":") && RequiredValue(_scan.Next(next)) is { } required && required.Past >= pieceEnd)
            {
                Run(required.Specifier, line, null, [], export: false);
                continue;
            }

            if (key is not null && next >= pieceEnd)
            {
                Export(key, key, line);
            }
            else if (key is not null && _scan.Is(next, ":") && _scan.IsName(_scan.Next(next)) && _scan.Next(_scan.Next(next)) >= pieceEnd)
            {
                Export(_scan.Text(_scan.Next(next)), key, line);
            }
            else if (key is not null && _scan.Is(next, ":") && FunctionAt(_scan.Next(next), pieceEnd) is { } function)
            {
                Export(Callable(pieceStart, pieceStart, _scan.Next(next), key, function, frame, [], [], [], "function", seenIn: _scope, exports: null), key, line);
            }
            else if (MethodNameAt(pieceStart, pieceEnd) is var methodAt and >= 0 && FunctionAt(methodAt, pieceEnd, methodName: true) is { } method)
            {
                Export(Callable(pieceStart, pieceStart, methodAt, _scan.Text(methodAt), method, frame, [], [], [], "function", seenIn: _scope, exports: null), _scan.Text(methodAt), line);
            }
            else
            {
                // Any other value - a call's result, a spread of a name: what it calls is the module's.
                var from = key is not null && _scan.Is(next, ":") ? _scan.Next(next) : pieceStart;
                var to = pieceEnd;
                Defer(() => Calls(_text, from, to, null, new Locals(), null));
            }
        }
    }

    /// <summary>
    /// Where the name of a method an object literal writes from <paramref name="at"/> stands - past <c>async</c>,
    /// <c>get</c>, <c>set</c> and a generator's <c>*</c>, its parameters after it - or -1 where none is written there.
    /// </summary>
    private int MethodNameAt(int at, int end)
    {
        while (at < end && (_scan.Is(at, "async") || _scan.Is(at, "get") || _scan.Is(at, "set") || _scan.Is(at, "*")) && !_scan.Is(_scan.Next(at), "("))
        {
            at = _scan.Next(at);
        }

        return at < end && _scan.IsName(at) && _scan.Is(_scan.Next(at), "(") ? at : -1;
    }

    // ---- Backbone and Angular ----

    /// <summary>
    /// A call of <c>extend</c> on a chain of names that names a type, given what Backbone's <c>extend</c> takes and nothing past it,
    /// from <paramref name="at"/> to <paramref name="end"/>: what Backbone builds a type by - <c>Backbone.View.extend({...})</c>,
    /// <c>BaseView.extend({...}, {...})</c> - one object, the prototype's, or two, the second the type's static properties. The
    /// link before <c>extend</c> names a type - written as a type's name is, capitalized, or a type the file declares - so a merge of
    /// objects, <c>_.extend({}, a)</c> or <c>$.extend({ debug: false }, b)</c>, is none. Answers the chain it extends and the braces of
    /// each object it is given; <see langword="null"/> where none is written there.
    /// </summary>
    private (List<string> Chain, List<(int Open, int Close)> Objects)? ExtendedAt(int at, int end)
    {
        var (names, past) = ChainAt(_scan, at, end);

        if (names.Count < 2 || !_scan.Is(names[^1], "extend") || !_scan.Is(past, "("))
        {
            return null;
        }

        var extended = _scan.Text(names[^2]);

        if (Builtins.Contains(extended) || !(IsTypeName(extended) || TopKeys(extended).Any(key => _extract.Node(key).Kind == CodeNodeKinds.Type)))
        {
            return null;
        }

        var (inner, close) = _scan.Bounds(past, end);
        var pieces = ScanCalls.Split(_scan, past + 1, Math.Min(inner, end), _types);
        var objects = new List<(int Open, int Close)>();

        // The call is the whole value, and each argument an object alone.
        if (close < end || pieces.Count is < 1 or > 2)
        {
            return null;
        }

        foreach (var (pieceStart, pieceEnd) in pieces)
        {
            if (!_scan.Is(pieceStart, "{") || _scan.Bounds(pieceStart, pieceEnd).Past < pieceEnd)
            {
                return null;
            }

            objects.Add((pieceStart, pieceEnd));
        }

        return ([.. names[..^1].Select(index => _scan.Text(index))], objects);
    }

    /// <summary>
    /// The type a call of <c>extend</c> builds, named <paramref name="name"/> at <paramref name="nameAt"/>, given the objects
    /// <paramref name="objects"/>, over the declarator to <paramref name="last"/>: a type node, an <c>inherits</c> edge to what the
    /// chain <paramref name="chain"/> names - <c>Backbone.View</c>, a repository type's - and each object's keys its members, each
    /// function a method and each value a field, those of the second its static ones; the first's <c>events</c> hash's keys uses of
    /// the rules their selectors name and its handlers calls of the methods they name, and its <c>routes</c>' handlers calls of
    /// theirs. Its members are reached by a receiver alone, as a class's are (<see cref="ExtractNode.MembersByReceiver"/>).
    /// </summary>
    private void Extended(int start, int head, int nameAt, string name, List<string> chain, List<(int Open, int Close)> objects, int last, ScanFrame frame, List<string> marks, List<(int Start, int End)> decorators, List<string> modifiers, QualifiedName? seenIn)
    {
        var key = DeclareType(start, head, _scan.LastOf(last), frame, name, "class", modifiers, marks, signatureEnd: objects[0].Open, seenIn);
        var members = frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name);

        _derived.Add(key);
        Mention(key, CodeEdgeKinds.Inherits, string.Join('.', chain), _scan[nameAt].Line);
        DecoratorCalls(key, decorators, frame.Owner);
        OptionMembers(objects[0].Open, objects[0].Close, key, members, "method", seenIn: null, BackboneHashes, "field");

        if (objects.Count > 1)
        {
            OptionMembers(objects[1].Open, objects[1].Close, key, members, "method", seenIn: null, null, "field", ["static"]);
        }
    }

    /// <summary>What runs as an object of a type Backbone builds is made, which no name calls: its constructor, and what Backbone's own calls.</summary>
    private static readonly HashSet<string> BackboneMakes = new(StringComparer.Ordinal) { "constructor", "initialize", "preinitialize" };

    /// <summary>The hashes of the object a call of <c>extend</c> is given, each read as Backbone reads it.</summary>
    private static readonly IReadOnlyDictionary<string, Hash> BackboneHashes = new Dictionary<string, Hash>(StringComparer.Ordinal) { ["events"] = Hash.Events, ["routes"] = Hash.Routes };

    /// <summary>
    /// The members a statement adds to a type from outside its body, as a constructor function's and Backbone's prototype
    /// assignments do - <c>X.prototype.y = function () {}</c>, <c>ns.X.prototype.y = () =&gt; {}</c>, and <c>X.prototype = { y() {} }</c>,
    /// whose object's keys are each one, and a jQuery plugin, <c>$.fn.y = function () {}</c> - <c>fn</c> jQuery's name for its
    /// prototype, <c>$</c> and <c>jQuery</c> its own (<see cref="PrototypeOf"/>) - each a member of the type the chain before <c>prototype</c> names, what its body calls
    /// its own: where the file declares that type in the frame the statement stands in - a class, a type <c>extend</c> builds, a
    /// function whose prototype the file assigns (<see cref="Constructed"/>), by its name or by the chain it is assigned to
    /// (<see cref="AssignedConstructor"/>) - one of its members, in its scope; else a member
    /// extending it (<see cref="ExtractNode.Extends"/>), in the scope the type's name names from here and in none a name written
    /// alone looks in, reached by what is called on the type, never by the file's own names nor its exports. Answers where the
    /// next statement begins, or -1 where no such assignment stands at <paramref name="at"/>.
    /// </summary>
    private int Prototyped(int start, int head, int at, int end, ScanFrame frame, List<string> marks, List<(int Start, int End)> decorators)
    {
        var (names, past) = ChainAt(_scan, at, end);
        var assigned = _scan.Next(past);
        var stop = StatementEnd(at, end);
        var whole = names.Count >= 2 && PrototypeOf(names, names.Count - 1) && _scan.Is(past, "=") && _scan.Is(assigned, "{");

        if (!whole && (names.Count < 3 || !PrototypeOf(names, names.Count - 2) || !_scan.Is(past, "=")))
        {
            return -1;
        }

        var function = whole ? null : FunctionAt(assigned, stop);

        if (!whole && function is null)
        {
            return -1;
        }

        List<string> written = [.. names[..(whole ? ^1 : ^2)].Select(index => _scan.Text(index))];
        var extended = string.Join('.', written);
        var type = DeclaredType(frame, extended);

        // The type's own scope where the file declares it, else the one its name names from here, which holds nothing else and
        // is declared in the scope the statement stands in, so what its members' code names by itself is looked for there.
        var scope = type is { } declared ? _extract.Node(declared).Qualified : frame.Qualify(extended);
        var members = frame.Inside(scope, scope, type, extended);

        // A type the file does not declare is the one a call or a new of its chain makes, as the linker reads that chain (Called):
        // a constructor function an import binds, its module's default where a require or a default import binds it.
        var extends = type is null ? string.Join('.', Called(written)) : null;

        if (type is null)
        {
            _extract.Scope(scope, open: true, parent: frame.Scope);
        }

        var last = whole ? Math.Min(_scan.Bounds(assigned, stop).Past, stop) - 1 : function!.Last;

        if (whole)
        {
            OptionMembers(assigned, last + 1, type, members, "method", seenIn: null, fields: "field", extends: extends);
        }
        else
        {
            var nameAt = names[^1];
            Bound(start, head, nameAt, _scan.Text(nameAt), function!, members, marks, decorators, [], "method", seenIn: null, exports: null, extends);
        }

        // A type the file declares holds the members its prototype is given, wherever they are written: its lines hold theirs.
        if (type is { } holder)
        {
            _extract.Change(holder, node => node with { Start = Math.Min(node.Start, _scan[start].Line), End = Math.Max(node.End, _scan[last].EndLine) });
        }

        return last + 1;
    }

    /// <summary>
    /// Whether the name at <paramref name="at"/> among the chain <paramref name="names"/> is the prototype of the names before it: a
    /// <c>prototype</c>; or <c>fn</c> after jQuery's own names alone, <c>$</c> or <c>jQuery</c>, its name for its prototype - what a
    /// plugin is added to, <c>$.fn.y = function () {}</c>, and every jQuery object a call of <c>$</c> makes holds.
    /// </summary>
    private bool PrototypeOf(List<int> names, int at)
        => _scan.Is(names[at], "prototype") || (at == 1 && _scan.Is(names[at], "fn") && (_scan.Is(names[0], "$") || _scan.Is(names[0], "jQuery")));

    /// <summary>Whether <paramref name="frame"/> is the file's top, or one a wrapper's body is read in (<see cref="Wrapping"/>): where a wrapper's body is read as the top is.</summary>
    private bool IsTop(ScanFrame frame) => ReferenceEquals(frame, _top) || _wrappers.Contains(frame);

    /// <summary>
    /// The frame the body of the wrapper whose function begins at <paramref name="at"/> and ends at <paramref name="last"/>, written
    /// where <paramref name="frame"/> stands, is read in. The body's code outside its declarations is the calls of a node of its
    /// own - as the file's top's is of the module's - named by where its function begins, <c>(wrapper 3:2)</c>, its line and its
    /// column, so no two wrappers of a file, nor of a page's scripts, share one; and the body is a closed scope under that node's
    /// name, as a function's body is - a member's body (<see cref="ExtractScope"/>), what it declares seen from its own code and
    /// the scopes inside it alone, and found by its name from no other code of the file - whose parent is the scope the wrapper
    /// stands in: the module's in a module, the one of the wrapper around it, and in a script, whose top is no
    /// scope, a closed scope of the file's alone, its path, which declares nothing itself. Its declarations keep the file's path
    /// before their names.
    /// </summary>
    private ScanFrame Wrapping(ScanFrame frame, int at, int last)
    {
        var parent = frame.Scope;

        if (parent is null)
        {
            _extract.Scope(_path, open: false, parent: null);
            parent = QualifiedName.Of(_path);
        }

        var line = _scan[at].Line;
        var name = string.Create(CultureInfo.InvariantCulture, $"(wrapper {line}:{_scan[at].Start - _text.Lines.Starts[line - 1] + 1})");
        var qualified = QualifiedName.Of(_path).Under(name);
        var code = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, line, _scan[last].EndLine, name)
        {
            SubKind = "module",
            Scope = frame.Scope,
            SeenIn = _module ? QualifiedName.Of(_path) : null,

            // Run as the file is loaded, as its top is.
            WithHolder = true,
        });

        _extract.Scope(qualified, open: false, parent: parent);
        _regions[qualified] = (_region, code);
        Placed(code, at, at, last);

        var inside = frame.Inside(QualifiedName.Of(_path), qualified, frame.Parent, frame.Owner);
        _wrappers.Add(inside);
        return inside;
    }

    /// <summary>
    /// The wrapper a statement at the file's top is, from <paramref name="at"/> to <paramref name="end"/>, where one is: an
    /// AMD module's <c>define</c> given its factory (<see cref="AmdAt"/>), or a function called where it is written -
    /// <c>(function ($) {...})(jQuery)</c>, <c>(function () {...}())</c>, <c>!function () {...}()</c>,
    /// <c>(() =&gt; {...})()</c>, <c>(function () {...}).call(this)</c> - the statement whole. Answers the function, the index
    /// it begins at, and each of its parameters by its name with the dependency an AMD factory is given for it, where one is;
    /// <see langword="null"/> where the statement is none of them.
    /// </summary>
    private (FunctionShape Function, int Start, List<(string Name, string? Specifier)> Parameters, bool Factory)? Wrapped(int at, int end)
    {
        if (AmdAt(at, end) is { } amd)
        {
            return amd;
        }

        var head = _scan.Is(at, "!") || _scan.Is(at, "+") || _scan.Is(at, "-") || _scan.Is(at, "~") || _scan.Is(at, "void") ? _scan.Next(at) : at;
        int start;
        FunctionShape? function;
        int call;

        if (_scan.Is(head, "(") && _scan.Match(head) is var close and > 0 && close < end)
        {
            start = _scan.Next(head);
            function = Block(FunctionAt(start, close));

            if (function is null)
            {
                return null;
            }

            // (function () {...})() calls the group; (function () {...}()) is a call inside it, the group nothing more.
            call = function.Last + 1 == close ? CallPast(close + 1, end) ?? -1 : CallPast(function.Last + 1, close) == close ? close + 1 : -1;
        }
        else if (head != at && _scan.Is(head, "function"))
        {
            start = head;
            function = Block(FunctionAt(start, end));
            call = function is null ? -1 : CallPast(function.Last + 1, end) ?? -1;
        }
        else
        {
            return null;
        }

        return function is not null && call >= 0 && IsEnded(call, end)
            ? (function, start, [.. ParameterNames(start, function).Select(name => (name, (string?)null))], false)
            : null;

        // Its body a block: an arrow's expression holds no statement.
        FunctionShape? Block(FunctionShape? shape) => shape is { Arrow: false, Body: >= 0 } && _scan.Is(shape.Body, "{") ? shape : null;
    }

    /// <summary>Where a call written at <paramref name="at"/> - <c>(...)</c>, <c>.call(...)</c>, <c>.apply(...)</c> - ends, before <paramref name="end"/>; <see langword="null"/> where none is written there.</summary>
    private int? CallPast(int at, int end)
    {
        if (_scan.Is(at, ".") && (_scan.Is(_scan.Next(at), "call") || _scan.Is(_scan.Next(at), "apply")))
        {
            at = _scan.Next(_scan.Next(at));
        }

        return at < end && _scan.Is(at, "(") && _scan.Match(at) is var close and > 0 && close < end ? close + 1 : null;
    }

    /// <summary>
    /// An AMD module's <c>define</c> at <paramref name="at"/>, given its factory last - its name and its dependencies, an array
    /// of strings, written before it or not: <c>define(['backbone', './base'], function (Backbone, Base) {...})</c> - the
    /// statement whole. Answers the factory, the index it begins at, and each of its parameters by its name with the
    /// dependency the array gives it, by place; <see langword="null"/> where none is there.
    /// </summary>
    private (FunctionShape Function, int Start, List<(string Name, string? Specifier)> Parameters, bool Factory)? AmdAt(int at, int end)
    {
        var open = _scan.Next(at);

        if (!_scan.Is(at, "define") || IsMember(_scan, _scan.Previous(at)) || !_scan.Is(open, "(") || _scan.Match(open) is not (var close and > 0) || close >= end || !IsEnded(close + 1, end))
        {
            return null;
        }

        var pieces = ScanCalls.Split(_scan, open + 1, close, _types);

        if (pieces.Count is < 1 or > 3 || FunctionAt(pieces[^1].Start, pieces[^1].End) is not { Arrow: false, Body: >= 0 } factory || !_scan.Is(factory.Body, "{") || factory.Last + 1 != pieces[^1].End)
        {
            return null;
        }

        // Its own name first, which names no dependency; then its dependencies, an array of strings.
        var heads = pieces[..^1];

        if (heads.Count > 0 && IsText(heads[0].Start) && _scan.Next(heads[0].Start) == heads[0].End)
        {
            heads = heads[1..];
        }

        if (heads.Count > 1 || (heads.Count == 1 && (!_scan.Is(heads[0].Start, "[") || _scan.Match(heads[0].Start) + 1 != heads[0].End)))
        {
            return null;
        }

        List<string?> dependencies = heads.Count == 0
            ? []
            : [.. ScanCalls.Split(_scan, heads[0].Start + 1, _scan.Match(heads[0].Start), null).Select(item => IsText(item.Start) && _scan.Next(item.Start) == item.End ? Specifier(item.Start) : null)];

        var names = ParameterNames(pieces[^1].Start, factory);
        return (factory, pieces[^1].Start, [.. names.Select((name, place) => (name, place < dependencies.Count ? dependencies[place] : null))], true);
    }

    /// <summary>
    /// The dependencies an AMD loader makes itself and gives a factory - its own <c>require</c>, the module's <c>exports</c> and
    /// <c>module</c> - which name no module: the one set both a factory given a dependency array and one given none are read by
    /// (<see cref="Wrapper"/>).
    /// </summary>
    private static readonly HashSet<string> AmdOwn = new(StringComparer.Ordinal) { "require", "exports", "module" };

    /// <summary>The names of the parameters of <paramref name="function"/>, written from <paramref name="start"/>, in order; a pattern's place none of them, so each name keeps its own.</summary>
    private List<string> ParameterNames(int start, FunctionShape function)
    {
        var at = start;

        while (at < function.Body && !_scan.Is(at, "("))
        {
            // x => {...}: the one parameter, written without parentheses.
            if (_scan.IsName(at) && _scan.Is(_scan.Next(at), "=>"))
            {
                return [_scan.Text(at)];
            }

            at = _scan.Next(at);
        }

        if (at >= function.Body)
        {
            return [];
        }

        return [.. ScanCalls.Split(_scan, at + 1, _scan.Match(at), _types).Select(piece => _scan.IsName(piece.Start) ? _scan.Text(piece.Start) : string.Empty)];
    }

    /// <summary>
    /// The wrapper at <paramref name="at"/>, <paramref name="wrapped"/>: what its function's body declares is read as statements
    /// of the file's top are, in a closed scope of its own (<see cref="Wrapping"/>), its imports and requires among them - the
    /// names it declares looked for from its own code and the wrappers inside it (<see cref="TopKeys(string, QualifiedName?)"/>) - and its other code the
    /// calls of the wrapper's own node; each
    /// parameter an AMD factory is given a dependency for an import of it by that name, as a <c>require</c> declared by it is, but
    /// one given a dependency the loader makes itself (<see cref="AmdOwn"/>), and each other a value the body reads; what the
    /// statement does besides - the call it is, its dependencies and arguments, its parameters' defaults - the file's code. An AMD
    /// factory's own <c>return</c> is the module's export (<see cref="Factory"/>). Answers where the next statement begins.
    /// </summary>
    private int Wrapper(int at, int end, (FunctionShape Function, int Start, List<(string Name, string? Specifier)> Parameters, bool Factory) wrapped, ScanFrame frame)
    {
        var (function, functionStart, parameters, factory) = wrapped;
        var stop = StatementEnd(at, end);
        var line = _scan[at].Line;
        var body = function.Body + 1;
        var inner = function.Last;

        foreach (var (name, specifier) in parameters.Where(parameter => parameter.Name.Length > 0))
        {
            // The loader's own require, exports and module - by the dependency the factory is given, else by the parameter's name,
            // as AMD gives them where it names none - are neither an import nor a value: the body's require(...), exports.x and
            // module.exports are read as CommonJS's are.
            if (AmdOwn.Contains(specifier ?? name))
            {
                continue;
            }

            if (specifier is not null)
            {
                Bind(name, specifier, null, line);
            }
            else
            {
                _values.Add(name);
            }
        }

        foreach (var (from, to) in ((int, int)[])[(at, functionStart), (function.Last + 1, stop), .. function.Parameters.Defaults])
        {
            if (to > from)
            {
                Defer(() => Calls(_text, from, to, null, new Locals(), null));
            }
        }

        Directives(body, inner);

        var inside = Wrapping(frame, functionStart, function.Last);
        var (outer, around) = (false, _region);
        _walks.Walk(
            body,
            inner,
            statement => Statement(statement, inner, inside, hidden: null),
            begin: () => (outer, _factory, around, _region) = (_factory, factory, _region, inside.Scope),
            end: () => (_factory, _region) = (outer, around));

        return stop;
    }

    /// <summary>
    /// An AMD factory's <c>return</c> at <paramref name="at"/>: what it returns the module's export by <c>default</c>, read as
    /// <c>module.exports = ...</c>'s is (<see cref="ExportedValue"/>) - a name it declares, an object's names and functions, a
    /// function, a class or any other value. Answers where the next statement begins.
    /// </summary>
    private int Factory(int at, int end, ScanFrame frame)
    {
        var stop = StatementEnd(at, end);
        ExportedValue(at, _scan.Next(at), _scan.Next(at), stop, "default", frame, _scan[at].Line);
        return stop;
    }

    /// <summary>The key of the type <paramref name="frame"/> declares by the name <paramref name="name"/> - a chain of names where a constructor function is assigned to one (<see cref="AssignedConstructor"/>), the last declared, as JavaScript's last binding of a name wins - where it is the file's top; <see langword="null"/> where it declares none.</summary>
    private QualifiedName? DeclaredType(ScanFrame frame, string name)
        => frame.Parent is null && TopKeys(name).LastOrDefault(key => _extract.Node(key).Kind == CodeNodeKinds.Type) is { } type ? type : null;

    /// <summary>
    /// The names and the chains a constructor function is declared or assigned by - <c>function Cart() {}</c>,
    /// <c>var Cart = function () {}</c>, <c>App.Cart = function () {}</c> - each one whose prototype the file writes
    /// (<c>Cart.prototype</c>, <c>App.Cart.prototype</c>), its names joined by dots: read once, before the file's statements, so the
    /// function is read as the type it is.
    /// </summary>
    private HashSet<string> Constructors()
    {
        var named = new HashSet<string>(StringComparer.Ordinal);
        var chain = new List<string>();

        for (var at = 0; at < _scan.Count; at++)
        {
            if (!_scan.Is(at, "prototype") || !IsMember(_scan, _scan.Previous(at)))
            {
                continue;
            }

            // The names before the prototype, back to the first: a chain of names alone, not a member of a call's result.
            chain.Clear();
            var name = _scan.Previous(_scan.Previous(at));

            while (name >= 0 && _scan.IsName(name))
            {
                chain.Add(_scan.Text(name));
                name = IsMember(_scan, _scan.Previous(name)) ? _scan.Previous(_scan.Previous(name)) : -2;
            }

            if (name == -2)
            {
                chain.Reverse();
                named.Add(string.Join('.', chain));
            }
        }

        return named;
    }

    /// <summary>
    /// A constructor function, named <paramref name="name"/> at <paramref name="nameAt"/>, of <paramref name="function"/>'s shape: a
    /// type node over it, as a class is - its members reached by a receiver alone (<see cref="ExtractNode.MembersByReceiver"/>) -
    /// whose <c>constructor</c> is its body, what that calls its own, and whose prototype's members are its members
    /// (<see cref="Prototyped"/>). Answers where the next declaration begins.
    /// </summary>
    private int Constructed(int start, int head, int nameAt, string name, FunctionShape function, ScanFrame frame, List<string> marks, List<(int Start, int End)> decorators, List<string> modifiers, QualifiedName? seenIn, string? registeredAs = null)
    {
        var key = DeclareType(start, head, function.Last, frame, name, "class", modifiers, marks, signatureEnd: function.Body >= 0 ? function.Body : function.SignatureEnd, seenIn, registeredAs);
        Callable(start, head, nameAt, "constructor", function, frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name), [], decorators, [], "constructor", seenIn: null, exports: null);
        return function.Last + 1;
    }

    /// <summary>
    /// A constructor function assigned to a chain of names whose prototype the file writes, at <paramref name="at"/> -
    /// <c>App.Cart = function () {}</c> beside <c>App.Cart.prototype.add = ...</c>, as namespaced code before classes writes one:
    /// the type it is, as a constructor function a declaration names is (<see cref="Constructed"/>), named by the chain's last name
    /// in an open scope of the names before it, and registered by the whole chain, which a prototype assignment names it by
    /// (<see cref="DeclaredType"/>) - no name of the file's - and seen wherever the object it is a property of is, so no scope, a
    /// wrapper's neither, keeps it to itself. Answers where the next statement begins, or -1 where no such
    /// assignment stands at <paramref name="at"/>.
    /// </summary>
    private int AssignedConstructor(int start, int head, int at, int end, ScanFrame frame, List<string> marks, List<(int Start, int End)> decorators)
    {
        if (!_scan.IsName(at) || IsMember(_scan, _scan.Previous(at)))
        {
            return -1;
        }

        var (names, past) = ChainAt(_scan, at, end);

        if (names.Count < 2 || !_scan.Is(past, "=") || !_constructors.Contains(string.Join('.', names.Select(index => _scan.Text(index)))))
        {
            return -1;
        }

        var stop = StatementEnd(at, end);

        // An arrow is no constructor.
        if (FunctionAt(_scan.Next(past), stop) is not { Arrow: false } function || _scan.Is(function.SignatureEnd, "=>"))
        {
            return -1;
        }

        var outer = frame.Qualify(string.Join('.', names[..^1].Select(index => _scan.Text(index))));
        _extract.Scope(outer, open: true, parent: frame.Scope);

        var nameAt = names[^1];
        return Constructed(start, head, nameAt, _scan.Text(nameAt), function, frame.Inside(outer, outer, frame.Parent, frame.Owner), marks, decorators, [], seenIn: null, registeredAs: string.Join('.', names.Select(index => _scan.Text(index))));
    }

    /// <summary>
    /// What an Angular <c>@Component</c>'s, <c>@Directive</c>'s or <c>@Pipe</c>'s object says of the type of <paramref name="key"/>,
    /// among its <paramref name="decorators"/> - a decorator an import of <c>@angular/core</c> binds (<see cref="AngularDecorator"/>):
    /// a component's or a directive's <c>selector</c>'s element selectors, and a pipe's <c>name</c> after a bar, the names the type is
    /// reached by from markup (<see cref="ExtractNode.Selectors"/>); a component's <c>templateUrl</c> the file that is its template
    /// (<see cref="ExtractNode.Templates"/>), imported as a page's script is, and its <c>styleUrl</c> and each of its <c>styleUrls</c> a
    /// file imported. What the object's code reads and the strings it holds are its decorator's call's (<see cref="DecoratorCalls"/>);
    /// an inline <c>template</c> and <c>styles</c> are read as no markup and no style sheet.
    /// </summary>
    private void Angular(QualifiedName key, List<(int Start, int End)> decorators)
    {
        var selectors = new List<string>();
        var templates = new List<string>();

        foreach (var (start, end) in decorators)
        {
            var (names, past) = ChainAt(_scan, _scan.Next(start), end);
            var open = _scan.Next(past);

            if (names.Count == 0 || AngularDecorator([.. names.Select(index => _scan.Text(index))]) is not { } decorator || !_scan.Is(past, "(") || !_scan.Is(open, "{"))
            {
                continue;
            }

            foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, open + 1, Math.Min(_scan.Bounds(open, end).Inner, end), null))
            {
                var option = _scan.IsName(pieceStart) ? _scan.Text(pieceStart) : null;
                var valueAt = option is null || !_scan.Is(_scan.Next(pieceStart), ":") ? -1 : _scan.Next(_scan.Next(pieceStart));
                var line = _scan[Math.Clamp(pieceStart, 0, _scan.Count - 1)].Line;

                if (valueAt < 0 || valueAt >= pieceEnd)
                {
                    continue;
                }

                switch (option)
                {
                    case "selector" when decorator is "Component" or "Directive" && _scan.Value(valueAt) is { } written:
                        selectors.AddRange(written.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(part => part.Trim()).Where(ExtractNode.IsSelector));
                        break;

                    case "name" when decorator == "Pipe" && _scan.Value(valueAt) is { } pipe && ExtractNode.IsSelector($"|{pipe}"):
                        selectors.Add($"|{pipe}");
                        break;

                    case "templateUrl" when decorator == "Component" && Specifier(valueAt) is { } url:
                        var template = Beside(url);
                        templates.Add(template);
                        Run(template, line, null, null, export: false);
                        break;

                    case "styleUrl" when decorator == "Component" && Specifier(valueAt) is { } sheet:
                        Run(Beside(sheet), line, null, null, export: false);
                        break;

                    case "styleUrls" when decorator == "Component" && _scan.Is(valueAt, "["):
                        foreach (var (itemStart, itemEnd) in ScanCalls.Split(_scan, valueAt + 1, Math.Min(_scan.Bounds(valueAt, pieceEnd).Inner, pieceEnd), null))
                        {
                            if (itemStart < itemEnd && Specifier(itemStart) is { } style)
                            {
                                Run(Beside(style), line, null, null, export: false);
                            }
                        }

                        break;
                }
            }
        }

        if (selectors.Count > 0 || templates.Count > 0)
        {
            _extract.Change(key, node => node with { Selectors = selectors.Count == 0 ? null : selectors, Templates = templates.Count == 0 ? null : templates });
        }

        // A path a component names is relative to its own file's directory, as Angular resolves it, whatever it writes.
        static string Beside(string path) => SpecifierForm(path) == CodeImportForms.Relative ? path : "./" + path;
    }

    /// <summary>
    /// The Angular decorator the chain <paramref name="written"/> names - <c>Component</c>, <c>Directive</c> or <c>Pipe</c> - by what
    /// it is: what an import of <c>@angular/core</c> binds its first name to, the export it names or, through the package's namespace,
    /// the name after it; <see langword="null"/> where it is no import's of that package, a decorator of the same name another
    /// package or the repository declares among them.
    /// </summary>
    private string? AngularDecorator(IReadOnlyList<string> written)
    {
        if (!_bindings.TryGetValue(written[0], out var binding) || binding.Specifier != "@angular/core")
        {
            return null;
        }

        var export = written.Count == 1 ? binding.Export : written.Count == 2 && binding.Export is null ? written[1] : null;
        return export is "Component" or "Directive" or "Pipe" ? export : null;
    }

    /// <summary>
    /// Whether the chain <paramref name="written"/> a decorator names is what an import of a package binds - a specifier of the
    /// address form (<see cref="SpecifierForm"/>), no path's and none that names nothing of the tree: a framework's decorator,
    /// <c>@Component</c> of <c>@angular/core</c>, a decorator library's - which the repository need not declare, so its call asks
    /// whether it does (<see cref="ExtractReference.Probe"/>).
    /// </summary>
    private bool Packaged(IReadOnlyList<string> written)
        => _bindings.TryGetValue(written[0], out var binding) && SpecifierForm(binding.Specifier) == CodeImportForms.Address;

    // ---- Decorators ----

    /// <summary>
    /// Past the decorators at <paramref name="at"/> - <c>@name</c>, <c>@a.b</c>, each with its type's arguments and its
    /// own - each named among <paramref name="marks"/> and its span among <paramref name="spans"/> where they are given.
    /// </summary>
    private int Decorators(int at, int end, List<string>? marks, List<(int Start, int End)>? spans)
    {
        while (at < end && _scan.Is(at, "@") && _scan.IsName(_scan.Next(at)))
        {
            var (names, past) = ChainAt(_scan, _scan.Next(at), end);

            if (_typescript && _scan.Is(past, "<"))
            {
                past = Angle(_scan, past, end);
            }

            if (_scan.Is(past, "("))
            {
                past = _scan.Past(past);
            }

            marks?.Add("@" + string.Join('.', names.Select(index => _scan.Text(index))));
            spans?.Add((at, past));
            at = past;
        }

        return at;
    }

    /// <summary>
    /// What each decorator of <paramref name="decorators"/> calls, from the node of <paramref name="key"/>: a call of what it names -
    /// of as many arguments as it is given, of none it says where it is written alone - and what its arguments' code reads and calls
    /// and the strings it holds, the node's, read whole whatever the decorator is: an Angular <c>@NgModule</c>'s declarations, a
    /// component's providers and imports among them. A decorator an import of a package binds (<see cref="Packaged"/>) asks whether
    /// the repository declares it (<see cref="ExtractReference.Probe"/>): a framework's, which is no doubt where it declares none.
    /// </summary>
    private void DecoratorCalls(QualifiedName key, List<(int Start, int End)> decorators, string? owner)
    {
        foreach (var (start, end) in decorators)
        {
            var (names, past) = ChainAt(_scan, _scan.Next(start), end);

            if (names.Count == 0)
            {
                continue;
            }

            var written = names.Select(index => _scan.Text(index)).ToList();
            var open = past;
            int? arity = null;

            // Its type's arguments are types it names: @Decorator<Options>(...).
            if (_typescript && _scan.Is(open, "<"))
            {
                open = Angle(_scan, open, end);
                TypeReferences(key, _scan.Next(past), _scan.Previous(open));
            }

            if (open < end && _scan.Is(open, "("))
            {
                var close = Math.Min(_scan.Bounds(open, end).Inner, end);
                arity = ScanCalls.CallArity(_scan, open, close, _calls);
                Calls(_text, open + 1, close, key, new Locals(), owner);
            }

            var (name, qualifier) = written.Count == 1 ? Callee(written[0]) : (written[^1], ChainQualifier(written[..^1], null, out _));
            _extract.Reference(key, CodeEdgeKinds.Calls, name, _scan[names[^1]].Line, arity, qualifier, probe: Packaged(written));
        }
    }

    // ---- Types ----

    /// <summary>
    /// A class at <paramref name="at"/>'s <c>class</c>: a type node over its head and body named by its name -
    /// <paramref name="named"/> where a binding or an export names it - its clauses' edges, its decorators' calls, and its
    /// members read in its own scope; <paramref name="nameIsDefault"/> where it is a module's default export, and
    /// <paramref name="bindingNames"/> where the binding's name is its name whatever its own.
    /// </summary>
    private int Class(int start, int head, int at, int end, ScanFrame frame, List<string> modifiers, List<string> marks, List<(int Start, int End)> decorators, QualifiedName? seenIn, string? named, bool nameIsDefault, bool ambient, bool bindingNames = false)
        => DeclaredClass(start, head, at, end, frame, modifiers, marks, decorators, seenIn, named, nameIsDefault, ambient, bindingNames).Close;

    /// <summary>The class <see cref="Class"/> reads: where the next declaration begins, and the key of the class's node - none where no class is declared there.</summary>
    private (int Close, QualifiedName? Key) DeclaredClass(int start, int head, int at, int end, ScanFrame frame, List<string> modifiers, List<string> marks, List<(int Start, int End)> decorators, QualifiedName? seenIn, string? named, bool nameIsDefault, bool ambient, bool bindingNames = false)
    {
        var cursor = _scan.Next(at);
        string name;

        if (_scan.IsName(cursor) && !_scan.Is(cursor, "extends") && !_scan.Is(cursor, "implements"))
        {
            // const A = class B {}: the class is A's, its own name its body's alone.
            name = bindingNames && named is not null ? named : _scan.Text(cursor);
            cursor = _scan.Next(cursor);
        }
        else if (named is not null)
        {
            name = named;
        }
        else
        {
            return (StatementEnd(at, end), null);
        }

        var typeParameters = _typescript && _scan.Is(cursor, "<") ? TypeParameters(cursor, end) : [];

        if (_typescript && _scan.Is(cursor, "<"))
        {
            cursor = Angle(_scan, cursor, end);
        }

        var open = BodyOpen(cursor, end);

        if (open < 0)
        {
            return (StatementEnd(at, end), null);
        }

        var (inner, close) = _scan.Bounds(open, end);
        if (nameIsDefault)
        {
            Export(name, "default", _scan[start].Line);
        }

        var key = DeclareType(start, head, Math.Min(inner, _scan.Count - 1), frame, name, "class", modifiers, marks, signatureEnd: open, seenIn);

        if (_scan.Is(cursor, "extends"))
        {
            _derived.Add(key);
        }

        if (decorators.Count > 0)
        {
            _decorated.Add(key);
        }

        // Its type parameters are its clauses' and its members', which are read once this reading is done.
        using (HoldingTypeParameters(typeParameters))
        {
            Clauses(key, cursor, open);
            DecoratorCalls(key, decorators, frame.Owner);
            Angular(key, decorators);
            Members(open, inner, frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name), MemberPlace.Class, ambient);
        }

        return (close, key);
    }

    /// <summary>
    /// Holds <paramref name="typeParameters"/> - those not already in force - as type parameters in force for what the
    /// reading under way reads and every walk it begins (<see cref="ScanStack.Holding"/>): no type the repository declares.
    /// </summary>
    private IDisposable HoldingTypeParameters(IEnumerable<string> typeParameters)
    {
        var added = typeParameters.Where(parameter => !_typeParameters.Contains(parameter)).Distinct(StringComparer.Ordinal).ToList();

        return _walks.Holding(() => _typeParameters.UnionWith(added), () => _typeParameters.ExceptWith(added));
    }

    /// <summary>An interface named at <paramref name="nameAt"/>: a type node - its parts in the file one - its <c>extends</c> an <c>inherits</c> edge each, and its members, each without a body.</summary>
    private int Interface(int start, int head, int nameAt, int end, ScanFrame frame, List<string> modifiers, List<string> marks, QualifiedName? seenIn)
    {
        var name = _scan.Text(nameAt);
        var cursor = _scan.Next(nameAt);
        var typeParameters = _scan.Is(cursor, "<") ? TypeParameters(cursor, end) : [];

        if (_scan.Is(cursor, "<"))
        {
            cursor = Angle(_scan, cursor, end);
        }

        var open = BodyOpen(cursor, end);

        if (open < 0)
        {
            return StatementEnd(head, end);
        }

        var (inner, close) = _scan.Bounds(open, end);
        var key = _extract.Part(TypeNode(start, head, Math.Min(inner, _scan.Count - 1), frame, name, "interface", modifiers, marks, open, seenIn));
        Placed(key, NameAt(head, open, name), start, Math.Min(inner, _scan.Count - 1));
        Registered(key, frame, name);

        if (frame.Parent is null)
        {
            _typeBodies.TryAdd(name, (open, inner));
        }

        using (HoldingTypeParameters(typeParameters))
        {
            Clauses(key, cursor, open);
            Members(open, inner, frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name), MemberPlace.Interface, ambient: true);
        }

        return close;
    }

    /// <summary>
    /// An enum named at <paramref name="nameAt"/>: a type node, each of its members a constant of its type, the value it
    /// is given - <c>Active = 'active'</c>, <c>All = Read | Write</c> - code read from the member's node.
    /// </summary>
    private int Enum(int start, int head, int nameAt, int end, ScanFrame frame, List<string> modifiers, List<string> marks, QualifiedName? seenIn)
    {
        var name = _scan.Text(nameAt);
        var open = BodyOpen(_scan.Next(nameAt), end);

        if (open < 0)
        {
            return StatementEnd(head, end);
        }

        var (inner, close) = _scan.Bounds(open, end);
        var key = DeclareType(start, head, Math.Min(inner, _scan.Count - 1), frame, name, "enum", modifiers, marks, signatureEnd: open, seenIn);
        var inside = frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name);

        var follows = false;

        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, open + 1, inner, _types))
        {
            var assign = ScanCalls.TopLevel(_scan, pieceStart, pieceEnd, "=", _types);

            // What the value of one that nothing names calls is its type's.
            var memberKey = DeclaredName(pieceStart) is not { } member ? key
                : _extract.Add(new ExtractNode(Id(inside.Qualify(member)), CodeNodeKinds.Member, member, inside.Qualify(member), _scan[pieceStart].Line, _scan[_scan.LastOf(pieceEnd)].EndLine, _scan.Signature(pieceStart, pieceEnd))
                {
                    SubKind = "constant",
                    Scope = inside.Scope,
                    Parent = key,
                    Summary = ScanComments.Summary(_scan, pieceStart),
                    ValueType = name,
                    CountsOn = follows && assign >= pieceEnd,

                    // With the comma that ends it, which would else be the enum's own.
                    Written = Compared ? [(_scan[pieceStart].Start, _scan[_scan.Is(pieceEnd, ",") ? pieceEnd : _scan.LastOf(pieceEnd)].End)] : null,
                    Counted = Compared ? new CodeCounted(_scan[open].Start) : null,
                });

            follows = true;

            if (memberKey != key)
            {
                Placed(memberKey, pieceStart, pieceStart, _scan.LastOf(pieceEnd));
            }

            if (assign < pieceEnd)
            {
                var (valueAt, to) = (_scan.Next(assign), pieceEnd);
                Defer(() => Calls(_text, valueAt, to, memberKey, new Locals(), null));
            }
        }

        return close;
    }

    /// <summary>
    /// A type alias named at <paramref name="nameAt"/>: a type node over its statement, referencing what it names; one of an object's type, or of
    /// several joined by <c>&amp;</c>, holds the members written there, each without a body, as an interface does.
    /// </summary>
    private int TypeAlias(int start, int head, int nameAt, int end, ScanFrame frame, List<string> modifiers, List<string> marks, QualifiedName? seenIn)
    {
        var stop = StatementEnd(nameAt, end);
        var last = _scan.LastOf(stop);
        var name = _scan.Text(nameAt);
        var cursor = _scan.Next(nameAt);
        var typeParameters = _scan.Is(cursor, "<") ? TypeParameters(cursor, stop) : [];

        if (_scan.Is(cursor, "<"))
        {
            cursor = Angle(_scan, cursor, stop);
        }

        var aliasEnd = _scan.Is(last, ";") ? last : stop;
        var key = DeclareType(start, head, last, frame, name, "type", modifiers, marks, signatureEnd: _scan.Is(cursor, "=") ? cursor : aliasEnd, seenIn);

        if (!_scan.Is(cursor, "="))
        {
            return stop;
        }

        var typeAt = _scan.Next(cursor);

        if (frame.Parent is null && _scan.Is(typeAt, "{"))
        {
            _typeBodies.TryAdd(name, (typeAt, _scan.Bounds(typeAt, aliasEnd).Inner));
        }

        using (HoldingTypeParameters(typeParameters))
        {
            foreach (var (open, inner) in ObjectTypes(typeAt, aliasEnd))
            {
                TypeReferences(key, typeAt, open);
                Members(open, inner, frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name), MemberPlace.Interface, ambient: true);
                typeAt = _scan.Next(inner);
            }

            if (typeAt < aliasEnd)
            {
                TypeReferences(key, typeAt, aliasEnd);
            }
        }

        return stop;
    }

    /// <summary>
    /// The braces of each object's type the type from <paramref name="from"/> to <paramref name="to"/> is, or is joined of by <c>&amp;</c>, where it has
    /// every member of each: none of a union, a condition's or a function's.
    /// </summary>
    private List<(int Open, int Inner)> ObjectTypes(int from, int to)
    {
        var bodies = new List<(int Open, int Inner)>();

        if (new[] { "|", "?", "=>" }.Any(sign => ScanCalls.TopLevel(_scan, from, to, sign, _types) < to))
        {
            return bodies;
        }

        for (var at = _scan.Is(from, "&") ? _scan.Next(from) : from; at < to;)
        {
            var next = ScanCalls.TopLevel(_scan, at, to, "&", _types);

            if (_scan.Is(at, "{") && _scan.Bounds(at, to).Inner is var inner && _scan.Next(inner) == next)
            {
                bodies.Add((at, inner));
            }

            at = _scan.Next(next);
        }

        return bodies;
    }

    /// <summary>
    /// A namespace or a module block named at <paramref name="nameAt"/> - <c>A.B</c>, or a string an ambient module is
    /// named by - an open scope of its name, nested a node for each name of it, its parts in the file one: its statements
    /// read in it, those it does not export seen in it alone but in an ambient one, where all are.
    /// </summary>
    private int Namespace(int start, int head, int nameAt, int end, ScanFrame frame, List<string> modifiers, List<string> marks, QualifiedName? seenIn, bool ambient)
    {
        List<string> names;
        int cursor;

        if (IsText(nameAt))
        {
            names = [ExtractText.Flat(_scan.Text(nameAt))];
            cursor = _scan.Next(nameAt);
        }
        else
        {
            var (chain, past) = ChainAt(_scan, nameAt, end);
            names = [.. chain.Select(index => _scan.Text(index))];
            cursor = past;
        }

        if (!_scan.Is(cursor, "{"))
        {
            return StatementEnd(head, end);
        }

        var (inner, close) = _scan.Bounds(cursor, end);
        var inside = frame;
        var subKind = IsText(nameAt) ? "module" : "namespace";
        var outermost = true;

        foreach (var name in names)
        {
            var qualified = inside.Qualify(name);
            var key = _extract.Part(new ExtractNode(Id(qualified), CodeNodeKinds.Namespace, name, qualified, _scan[start].Line, _scan[Math.Min(inner, _scan.Count - 1)].EndLine, _scan.Signature(head, cursor))
            {
                SubKind = subKind,
                Scope = inside.Scope,
                Parent = inside.Parent,
                Summary = ScanComments.Summary(_scan, start),
                Modifiers = [.. modifiers, .. marks],
                SeenIn = outermost ? seenIn : null,
            });

            Placed(key, NameAt(head, cursor, name), start, Math.Min(inner, _scan.Count - 1));

            if (outermost)
            {
                Registered(key, frame, name);
            }

            if (IsShared(inside))
            {
                _shared.Add(qualified);
            }

            _extract.Scope(qualified, open: true, parent: inside.Scope);
            inside = inside.Inside(qualified, qualified, key, null);
            outermost = false;
        }

        // Its statements are a walk of the file's, read once this one is: a namespace nested any depth is read whole.
        var hidden = ambient ? null : inside.Scope;
        _walks.Walk(cursor + 1, inner, at => Statement(at, inner, inside, hidden));
        return close;
    }

    /// <summary>A <c>declare global</c> block at <paramref name="open"/>: its declarations the repository's, at the top of no scope.</summary>
    private int Global(int open, int end, ScanFrame frame)
    {
        var (inner, close) = _scan.Bounds(open, end);
        var global = frame.Inside(null, null, null, null);

        _walks.Walk(open + 1, inner, at => Statement(at, inner, global, null));
        return close;
    }

    /// <summary>
    /// A type node over the tokens from <paramref name="start"/> to <paramref name="last"/>, its signature from <paramref name="head"/>
    /// before <paramref name="signatureEnd"/>, registered by its name - or by the chain <paramref name="registeredAs"/> an assignment
    /// writes it by, no name of the file's; answers its key.
    /// </summary>
    private QualifiedName DeclareType(int start, int head, int last, ScanFrame frame, string name, string subKind, List<string> modifiers, List<string> marks, int signatureEnd, QualifiedName? seenIn, string? registeredAs = null)
    {
        var key = _extract.Add(TypeNode(start, head, last, frame, name, subKind, modifiers, marks, signatureEnd, seenIn));
        Placed(key, NameAt(start, signatureEnd, name), start, Math.Clamp(last, start, _scan.Count - 1));
        Registered(key, frame, registeredAs ?? name);
        return key;
    }

    private ExtractNode TypeNode(int start, int head, int last, ScanFrame frame, string name, string subKind, List<string> modifiers, List<string> marks, int signatureEnd, QualifiedName? seenIn)
        => new(Id(frame.Qualify(name)), CodeNodeKinds.Type, name, frame.Qualify(name), _scan[start].Line, _scan[Math.Clamp(last, start, _scan.Count - 1)].EndLine, _scan.Signature(head, signatureEnd))
        {
            SubKind = subKind,
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = _scan.Is(signatureEnd, "{") ? _scan[signatureEnd].Line : null,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = [.. modifiers, .. marks],
            SeenIn = seenIn,
            MembersByReceiver = subKind == "class",
        };

    /// <summary>
    /// Says where the node of <paramref name="key"/> stands: its name at the token <paramref name="name"/>, and the code it holds the
    /// tokens from <paramref name="first"/> to <paramref name="last"/>; none where the last is before the first. A name a string writes
    /// stands inside its quotes, as TypeScript says it does.
    /// </summary>
    private void Placed(QualifiedName key, int name, int first, int last)
        => _extract.Place(key, _scan[name].Start + (IsText(name) && _scan[name].Length > 2 ? 1 : 0), _scan[first].Start, last < first ? _scan[first].Start : _scan[last].End);

    /// <summary>The first token from <paramref name="from"/> to <paramref name="to"/> that is the name <paramref name="name"/>, an accessor's without its mark; the first of them where none is.</summary>
    private int NameAt(int from, int to, string name)
    {
        var written = name.AsSpan().TrimEnd('=');

        for (var at = from; at < Math.Min(to, _scan.Count); at++)
        {
            Work.Step();

            if (DeclaredName(at) is { } word && written.SequenceEqual(word))
            {
                return at;
            }
        }

        return from;
    }

    /// <summary>
    /// Whether every file may declare in what <paramref name="frame"/> does - the program itself, or a namespace of it that
    /// no module holds - so that an interface there may be one with a class another file declares, whose values it names.
    /// </summary>
    private bool IsShared(ScanFrame frame) => frame.Scope is not { } scope || _shared.Contains(scope);

    /// <summary>Notes that the node of <paramref name="key"/>, named <paramref name="name"/>, stands at the file's top - or a wrapper's, as of the place the reading stands (<see cref="_region"/>) - where <paramref name="frame"/> is the top's: what an export list names.</summary>
    private void Registered(QualifiedName key, ScanFrame frame, string name)
    {
        if (frame.Parent is null)
        {
            (_topKeys.TryGetValue((_region, name), out var keys) ? keys : _topKeys[(_region, name)] = []).Add(key);
        }
    }

    /// <summary>
    /// A type's clauses from <paramref name="at"/> to <paramref name="end"/>: <c>extends</c> an <c>inherits</c> edge to
    /// each type it names - a call it writes instead, a mixin's, read as calls - and <c>implements</c> an
    /// <c>implements</c> edge each, each type's arguments referenced.
    /// </summary>
    private void Clauses(QualifiedName key, int at, int end)
    {
        string? kind = null;

        while (at < end)
        {
            if (_scan.Is(at, "extends"))
            {
                kind = CodeEdgeKinds.Inherits;
            }
            else if (_scan.Is(at, "implements"))
            {
                kind = CodeEdgeKinds.Implements;
            }
            else if (kind is not null && _scan.IsName(at))
            {
                var (chain, past) = Chain(_scan, at, end);

                if (_scan.Is(past, "("))
                {
                    var call = Math.Min(_scan.Past(past), end);
                    var from = at;
                    Defer(() => Calls(_text, from, call, key, new Locals(), null));
                    at = call;
                    continue;
                }

                if (!Builtins.Contains(chain!))
                {
                    Mention(key, kind, chain!, _scan[at].Line);
                }

                if (_typescript && _scan.Is(past, "<"))
                {
                    var arguments = Angle(_scan, past, end);
                    TypeReferences(key, past + 1, arguments - 1);
                    past = arguments;
                }

                at = past;
                continue;
            }

            at = _scan.Next(at);
        }
    }

    /// <summary>Where a member is declared: what tells its kinds apart.</summary>
    private enum MemberPlace
    {
        /// <summary>A class's body.</summary>
        Class,

        /// <summary>An interface's body, whose members have no bodies.</summary>
        Interface,
    }

    /// <summary>
    /// The members of the body <paramref name="open"/> opens, read in <paramref name="frame"/> on a walk of the file's -
    /// once the reading under way is done, before the walk it is read in goes on - their bodies read once every member is
    /// declared, each body a later one adds among them.
    /// </summary>
    private void Members(int open, int inner, ScanFrame frame, MemberPlace place, bool ambient)
    {
        List<Action>? outer = null;

        _walks.Walk(
            open + 1,
            inner,
            at => Member(at, inner, frame, place, ambient),
            begin: () =>
            {
                outer = _bodies;
                _bodies = [];
            },
            end: () =>
            {
                for (var at = 0; at < _bodies!.Count; at++)
                {
                    _bodies[at]();
                }

                _bodies = outer;
            });
    }

    // ---- Members ----

    /// <summary>
    /// A member at <paramref name="at"/>, past its decorators and modifiers: a constructor, a method, a getter, a setter, a
    /// field - one an arrow or a function is given a method - or a static block, whose calls are its type's; a call, a
    /// construct or an index signature, and a member a computed name names, are no node.
    /// </summary>
    private int Member(int at, int end, ScanFrame frame, MemberPlace place, bool ambient)
    {
        var start = at;
        var marks = new List<string>();
        var decorators = new List<(int Start, int End)>();
        at = Decorators(at, end, marks, decorators);

        if (at >= end)
        {
            return end;
        }

        if (_scan.Is(at, ";") || _scan.Is(at, ","))
        {
            return at + 1;
        }

        var head = at;
        var modifiers = new List<string>();

        while (_scan.IsName(at) && MemberModifiers.Contains(_scan.Text(at)) && !IsMemberName(at))
        {
            modifiers.Add(_scan.Text(at));
            at = _scan.Next(at);
        }

        // static { ... }: what it calls is its type's.
        if (modifiers is ["static"] && _scan.Is(at, "{"))
        {
            var (inner, close) = _scan.Bounds(at, end);
            var block = at;
            var holder = frame.Parent!;
            Defer(() => Calls(_text, block + 1, inner, holder, new Locals(), frame.Owner));
            return close;
        }

        if (_scan.Is(at, "*"))
        {
            modifiers.Add("*");
            at = _scan.Next(at);
        }

        var subKind = "method";

        if ((_scan.Is(at, "get") || _scan.Is(at, "set")) && !IsMemberName(at))
        {
            subKind = _scan.Is(at, "get") ? "getter" : "setter";
            at = _scan.Next(at);
        }

        // A call or a construct signature, an index signature, a computed name: no node.
        if (_scan.Is(at, "(") || _scan.Is(at, "<") || _scan.Is(at, "[") || (_scan.Is(at, "new") && _scan.Is(_scan.Next(at), "(")))
        {
            return Unnamed(at, end, frame);
        }

        if ((_scan[at].Kind == ScanTokenKind.Number ? _scan.Text(at) : DeclaredName(at)) is not { } name)
        {
            return IsText(at) ? Unnamed(at, end, frame) : StatementEnd(at, end, commas: place == MemberPlace.Interface, typed: place == MemberPlace.Interface);
        }

        var nameAt = at;
        var next = _scan.Next(at);

        if (_scan.Is(next, "?") || _scan.Is(next, "!"))
        {
            next = _scan.Next(next);
        }

        // A private member - #name, or TypeScript's private - is its type's alone.
        var seenIn = name.StartsWith('#') || modifiers.Contains("private", StringComparer.Ordinal) ? frame.Scope : null;

        if (name == "constructor" && place == MemberPlace.Class && subKind == "method" && _scan.Is(next, "("))
        {
            return Constructor(start, head, nameAt, next, end, frame, marks, decorators, modifiers, ambient);
        }

        if (_scan.Is(next, "(") || (_typescript && _scan.Is(next, "<")))
        {
            var noBody = place == MemberPlace.Interface || ambient;
            var function = Declared(next, end, noBody);

            if (function is null)
            {
                return StatementEnd(at, end, commas: place == MemberPlace.Interface, typed: place == MemberPlace.Interface);
            }

            var shown = subKind == "setter" ? name + "=" : name;
            return Bound(start, head, nameAt, shown, function, frame, marks, decorators, modifiers, subKind, seenIn, exports: null);
        }

        return Field(start, head, nameAt, name, next, end, frame, marks, decorators, modifiers, place, ambient, seenIn);
    }

    /// <summary>
    /// Whether the word at <paramref name="at"/> is the name a member declares, not one of its modifiers: what follows it
    /// ends a name - its parameters, a type, a value, an optional mark - or a line break does.
    /// </summary>
    private bool IsMemberName(int at)
    {
        var next = _scan.Next(at);

        return next >= _scan.Count || _scan.Is(next, "(") || _scan.Is(next, "=") || _scan.Is(next, ";") || _scan.Is(next, ":") || _scan.Is(next, "?")
            || _scan.Is(next, "!") || _scan.Is(next, "<") || _scan.Is(next, "}") || _scan.Is(next, ",") || _scan[next].Line > _scan[at].EndLine;
    }

    /// <summary>
    /// A member no name of its own names - a signature's, one the code computes, a string that gives none
    /// (<see cref="DeclaredName"/>) - at <paramref name="at"/>: passed over to its end, what a body or a value of it calls
    /// its type's.
    /// </summary>
    private int Unnamed(int at, int end, ScanFrame frame)
    {
        var holder = frame.Parent!;
        var cursor = _scan.Is(at, "[") ? _scan.Past(at) : IsText(at) ? _scan.Next(at) : at;

        if (_scan.Is(cursor, "?"))
        {
            cursor = _scan.Next(cursor);
        }

        if ((_scan.Is(cursor, "(") || _scan.Is(cursor, "<")) && Declared(cursor, end, noBody: false) is { Body: >= 0 } function)
        {
            var locals = new Locals(function.Parameters);
            Defer(() => Calls(_text, function.Body + 1, function.Last + (function.Arrow ? 1 : 0), holder, locals, frame.Owner));
            return function.Last + 1;
        }

        var stop = StatementEnd(at, end, commas: true, typed: true);

        if (ScanCalls.TopLevel(_scan, cursor, stop, "=", _types) is var assign && assign < stop)
        {
            var valueAt = _scan.Next(assign);
            Defer(() => Calls(_text, valueAt, stop, holder, new Locals(), frame.Owner));
        }

        return stop;
    }

    /// <summary>
    /// A field named <paramref name="name"/> at <paramref name="nameAt"/>, its type or its value from
    /// <paramref name="at"/>: a member node of the type it is declared with or its value makes, what its value calls - a
    /// method where an arrow or a function is its value.
    /// </summary>
    private int Field(int start, int head, int nameAt, string name, int at, int end, ScanFrame frame, List<string> marks, List<(int Start, int End)> decorators, List<string> modifiers, MemberPlace place, bool ambient, QualifiedName? seenIn)
    {
        var stop = StatementEnd(nameAt, end, commas: place == MemberPlace.Interface, typed: place == MemberPlace.Interface || (_typescript && _scan.Is(at, ":")));
        var last = _scan.LastOf(stop);
        var boundary = _scan.Is(last, ";") || _scan.Is(last, ",") ? last : stop;
        var typeStart = _typescript && _scan.Is(at, ":") ? _scan.Next(at) : -1;
        var assign = typeStart >= 0 ? ScanCalls.TopLevel(_scan, typeStart, boundary, "=", _types) : _scan.Is(at, "=") ? at : boundary;
        var typeEnd = typeStart >= 0 ? assign : -1;

        if (assign < boundary && FunctionAt(_scan.Next(assign), boundary) is { } function)
        {
            Bound(start, head, nameAt, name, function, frame, marks, decorators, modifiers, "method", seenIn, exports: null);
            return stop;
        }

        var key = _extract.Add(new ExtractNode(Id(frame.Qualify(name)), CodeNodeKinds.Member, name, frame.Qualify(name), _scan[start].Line, _scan[last].EndLine, _scan.Signature(head, assign < boundary ? assign : boundary))
        {
            SubKind = place == MemberPlace.Interface ? "property" : "field",
            Scope = frame.Scope,
            Parent = frame.Parent,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = [.. modifiers, .. marks],
            Prototype = _declarations,
            ValueType = ValueTypeOf(typeStart, typeEnd, assign, boundary),
            SeenIn = seenIn,

            // Its value is made with each object of its type; a static one's, with the type.
            WithHolder = assign < boundary && !ambient,
        });

        Placed(key, nameAt, start, last);

        if (typeStart >= 0 && IsFunctionType(typeStart, typeEnd) && frame.Owner is { } owner)
        {
            (_functionFields.TryGetValue(owner, out var fields) ? fields : _functionFields[owner] = new(StringComparer.Ordinal)).Add(name);
        }

        if (typeStart >= 0)
        {
            TypeReferences(key, typeStart, typeEnd, runs: decorators.Count > 0 ? Written.Alone : Written.Erased);
        }

        Overriding(key, name, nameAt, modifiers, declared: false);
        DecoratorCalls(key, decorators, frame.Owner);

        if (assign < boundary && !ambient)
        {
            var value = _scan.Next(assign);
            Defer(() => Calls(_text, value, boundary, key, new Locals(), frame.Owner));
        }

        return stop;
    }

    /// <summary>
    /// A constructor at <paramref name="nameAt"/>, its parameters at <paramref name="open"/>: a member node named
    /// <c>constructor</c>, each parameter property a field of its type, and what its body calls.
    /// </summary>
    private int Constructor(int start, int head, int nameAt, int open, int end, ScanFrame frame, List<string> marks, List<(int Start, int End)> decorators, List<string> modifiers, bool ambient)
    {
        if (Declared(open, end, ambient) is not { } function)
        {
            return StatementEnd(nameAt, end);
        }

        Callable(start, head, nameAt, "constructor", function, frame, marks, decorators, modifiers, "constructor", seenIn: null, exports: null);

        foreach (var property in function.Parameters.Properties)
        {
            var name = _scan.Text(property.NameAt);
            var fieldKey = _extract.Add(new ExtractNode(Id(frame.Qualify(name)), CodeNodeKinds.Member, name, frame.Qualify(name), _scan[property.Start].Line, _scan[_scan.LastOf(property.End)].EndLine, _scan.Signature(property.Start, property.End))
            {
                SubKind = "field",
                Scope = frame.Scope,
                Parent = frame.Parent,
                Modifiers = property.Modifiers,
                ValueType = property.TypeStart >= 0 ? TypeKey(_scan, property.TypeStart, property.TypeEnd) : null,
                SeenIn = property.Modifiers.Contains("private", StringComparer.Ordinal) ? frame.Scope : null,
            });

            Placed(fieldKey, property.NameAt, property.Start, property.Start - 1);

            if (property.TypeStart >= 0)
            {
                TypeReferences(fieldKey, property.TypeStart, property.TypeEnd);

                if (IsFunctionType(property.TypeStart, property.TypeEnd) && frame.Owner is { } owner)
                {
                    (_functionFields.TryGetValue(owner, out var fields) ? fields : _functionFields[owner] = new(StringComparer.Ordinal)).Add(name);
                }
            }
        }

        return function.Last + 1;
    }

    /// <summary>
    /// An <c>overrides</c> edge from the member of <paramref name="key"/>, named at <paramref name="nameAt"/>, to the one of
    /// its name its bases declare: where TypeScript's <c>override</c> marks it - and where no word does, for neither
    /// language needs one, from a function the body of a class that extends another declares (<paramref name="declared"/>),
    /// which asks whether a base declares one (<see cref="ExtractReference.Probe"/>).
    /// </summary>
    private void Overriding(QualifiedName key, string name, int nameAt, List<string> modifiers, bool declared)
    {
        var marked = modifiers.Contains("override", StringComparer.Ordinal);

        if (marked || (declared && !name.StartsWith('#') && !modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal)))
        {
            _extract.Reference(key, CodeEdgeKinds.Overrides, name, _scan[nameAt].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.Base), probe: !marked);
        }
    }

    // ---- Functions ----

    /// <summary>
    /// A function's shape: its parameters, its return type's span - -1 twice where it writes none - the index of its body's
    /// <c>{</c> or arrow - -1 where it has none - its last token, whether its body is an arrow's expression, where its
    /// signature ends, and the name it is written with, where an expression writes one (-1 otherwise).
    /// </summary>
    private sealed record FunctionShape(Parameters Parameters, int ReturnStart, int ReturnEnd, int Body, int Last, bool Arrow, int SignatureEnd, int Name = -1)
    {
        /// <summary>The names of its own type parameters: no type the repository declares, in its signature and its body.</summary>
        public IReadOnlyList<string> Own { get; init; } = [];
    }

    /// <summary>
    /// A declared function's shape from <paramref name="at"/> - its type parameters, its parameters, its return type and
    /// its body, a block - or, where <paramref name="noBody"/> or none follows, its signature alone;
    /// <see langword="null"/> where no parameters are there.
    /// </summary>
    private FunctionShape? Declared(int at, int end, bool noBody)
    {
        IReadOnlyList<string> own = [];

        if (_typescript && _scan.Is(at, "<"))
        {
            own = TypeParameters(at, end);
            at = Angle(_scan, at, end);
        }

        if (!_scan.Is(at, "(") || _scan.Match(at) is not (var close and > 0) || close >= end)
        {
            return null;
        }

        var parameters = ParametersOf(_scan, at, close);
        var after = _scan.Next(close);
        var (returnStart, returnEnd) = (-1, -1);

        if (_typescript && _scan.Is(after, ":"))
        {
            returnStart = _scan.Next(after);
            returnEnd = TypeEnd(_scan, returnStart, end);
            after = returnEnd;
        }

        if (!noBody && _scan.Is(after, "{") && after < end)
        {
            var inner = Math.Min(_scan.Bounds(after, end).Inner, _scan.Count - 1);
            return new FunctionShape(parameters, returnStart, returnEnd, after, inner, Arrow: false, SignatureEnd: after) { Own = own };
        }

        // A signature alone ends at its ';', else at its last token.
        var last = after < end && _scan.Is(after, ";") ? after : Math.Max(close, _scan.Previous(Math.Min(after, _scan.Count)));
        return new FunctionShape(parameters, returnStart, returnEnd, -1, last, Arrow: false, SignatureEnd: Math.Min(after, last + 1)) { Own = own };
    }

    /// <summary>
    /// The function expression that begins at <paramref name="at"/> and ends by <paramref name="end"/>, where one does - a
    /// <c>function</c>, an arrow, either <c>async</c> - or, where <paramref name="methodName"/>, an object's method by its
    /// name; <see langword="null"/> where none is there.
    /// </summary>
    private FunctionShape? FunctionAt(int at, int end, bool methodName = false)
    {
        if (at >= end)
        {
            return null;
        }

        if (methodName)
        {
            return Declared(_scan.Next(at), end, noBody: false) is { Body: >= 0 } method ? method : null;
        }

        if (_scan.Is(at, "async") && _scan.Next(at) < end)
        {
            at = _scan.Next(at);
        }

        if (_scan.Is(at, "function"))
        {
            var next = FunctionName(_scan, at).Name;
            var name = _scan.IsName(next) ? next : -1;

            if (name >= 0)
            {
                next = _scan.Next(next);
            }

            return Declared(next, end, noBody: false) is { Body: >= 0 } function ? function with { Name = name } : null;
        }

        // x => ...
        if (_scan.IsName(at) && _scan.Is(_scan.Next(at), "=>"))
        {
            var single = new Parameters(_typescript ? 1 : 0, _typescript ? 1 : null, [], new Dictionary<string, string?>(StringComparer.Ordinal) { [_scan.Text(at)] = null }, new HashSet<string>(StringComparer.Ordinal), []);
            return Arrowed(single, -1, -1, _scan.Next(at), end);
        }

        var open = at;
        IReadOnlyList<string> own = [];

        if (_typescript && _scan.Is(open, "<"))
        {
            own = TypeParameters(open, end);
            open = Angle(_scan, open, end);
        }

        if (!_scan.Is(open, "(") || _scan.Match(open) is not (var close and > 0) || close >= end)
        {
            return null;
        }

        var after = _scan.Next(close);
        var (returnStart, returnEnd) = (-1, -1);

        if (_typescript && _scan.Is(after, ":"))
        {
            returnStart = _scan.Next(after);
            returnEnd = TypeEnd(_scan, returnStart, end);
            after = returnEnd;
        }

        return _scan.Is(after, "=>") && after < end ? Arrowed(ParametersOf(_scan, open, close), returnStart, returnEnd, after, end) with { Own = own } : null;
    }

    /// <summary>An arrow function's shape, its arrow at <paramref name="arrow"/>: a block's body to its brace, an expression's to <paramref name="end"/>.</summary>
    private FunctionShape Arrowed(Parameters parameters, int returnStart, int returnEnd, int arrow, int end)
    {
        var body = _scan.Next(arrow);

        if (_scan.Is(body, "{") && body < end && _scan.Bounds(body, end).Past is var past && (past >= end || IsEnded(past, end) || _scan.Is(past, ",") || _scan.Is(past, ")")))
        {
            return new FunctionShape(parameters, returnStart, returnEnd, body, Math.Min(_scan.Bounds(body, end).Inner, _scan.Count - 1), Arrow: false, SignatureEnd: arrow);
        }

        return new FunctionShape(parameters, returnStart, returnEnd, arrow, Math.Max(arrow, _scan.LastOf(Math.Min(end, _scan.Count))), Arrow: true, SignatureEnd: arrow);
    }

    /// <summary>A <c>function</c> declaration at <paramref name="at"/>: a member node of its name - <c>default</c> where a default export's has none.</summary>
    private int Function(int start, int head, int at, int end, ScanFrame frame, List<string> modifiers, List<string> marks, List<(int Start, int End)> decorators, QualifiedName? seenIn, bool isDefault, bool ambient)
    {
        var (next, generator) = FunctionName(_scan, at);

        if (generator)
        {
            modifiers.Add("*");
        }

        string name;
        var nameAt = next;

        if (_scan.IsName(next) && !Reserved.Contains(_scan.Text(next)))
        {
            name = _scan.Text(next);
            next = _scan.Next(next);
        }
        else if (isDefault)
        {
            name = "default";
            nameAt = at;
        }
        else
        {
            return StatementEnd(at, end);
        }

        if (Declared(next, end, ambient) is not { } function)
        {
            return StatementEnd(at, end);
        }

        if (isDefault)
        {
            Export(name, "default", _scan[start].Line);
        }

        // A function whose prototype the file writes is a constructor function: the type it is.
        if (name != "default" && !generator && !modifiers.Contains("async", StringComparer.Ordinal) && _constructors.Contains(name))
        {
            return Constructed(start, head, nameAt, name, function, frame, marks, decorators, modifiers, seenIn);
        }

        return Bound(start, head, nameAt, name, function, frame, marks, decorators, modifiers, "function", seenIn, exports: null);
    }

    /// <summary>
    /// The variables a <c>const</c>, <c>let</c> or <c>var</c> at <paramref name="at"/> declares: each a function where a
    /// function or an arrow is its value, a class where a class is, and a member node of the type it is declared with or its
    /// value makes otherwise, what its value calls; one a <c>require</c> binds is an import, and no node.
    /// </summary>
    private int Variables(int start, int head, int at, int end, ScanFrame frame, List<string> modifiers, List<string> marks, List<(int Start, int End)> decorators, QualifiedName? seenIn, bool ambient)
    {
        var word = _scan.Text(at);
        var stop = StatementEnd(head, end);
        var last = _scan.LastOf(stop);
        var boundary = _scan.Is(last, ";") ? last : stop;
        var named = new List<string>(modifiers) { word };
        var pieces = Declarators(_scan.Next(at), boundary);

        // Each declarator a step of a walk of the file's, so what a class one declares holds is read before the next.
        int Declarator(int index)
        {
            var (pieceStart, pieceEnd) = pieces[index];

            // A declarator after the first begins where it is written, its header its own: const a = 1, b = () => 2.
            var (begins, header) = pieceStart == _scan.Next(at) ? (start, head) : (pieceStart, pieceStart);

            if (!_scan.IsName(pieceStart))
            {
                // A pattern binds names of no declaration: what its value calls is the module's.
                var value = ScanCalls.TopLevel(_scan, pieceStart, pieceEnd, "=", _types);

                if (value < pieceEnd && RequireDeclared(pieceStart, pieceEnd) is null)
                {
                    var from = _scan.Next(value);
                    var to = pieceEnd;
                    Defer(() => Calls(_text, from, to, null, new Locals(), null));
                }

                return index + 1;
            }

            var nameAt = pieceStart;
            var name = _scan.Text(nameAt);
            var cursor = _scan.Next(nameAt);

            if (_scan.Is(cursor, "!"))
            {
                cursor = _scan.Next(cursor);
            }

            var typeStart = _typescript && _scan.Is(cursor, ":") ? _scan.Next(cursor) : -1;
            var assign = ScanCalls.TopLevel(_scan, typeStart >= 0 ? typeStart : cursor, pieceEnd, "=", _types);
            var typeEnd = typeStart >= 0 ? assign : -1;
            var valueAt = assign < pieceEnd ? _scan.Next(assign) : -1;

            if (RequireDeclared(pieceStart, pieceEnd) is not null)
            {
                return index + 1;
            }

            if (valueAt >= 0 && FunctionAt(valueAt, pieceEnd) is { } function)
            {
                // A function whose prototype the file writes is a constructor function - an arrow is none - the type it is.
                if (!function.Arrow && !_scan.Is(function.SignatureEnd, "=>") && _constructors.Contains(name))
                {
                    Constructed(begins, header, nameAt, name, function, frame, marks, decorators, named, seenIn);
                    return index + 1;
                }

                Bound(begins, header, nameAt, name, function, frame, marks, decorators, named, "function", seenIn, exports: null);
                return index + 1;
            }

            if (valueAt >= 0 && _scan.Is(valueAt, "class"))
            {
                Class(begins, header, valueAt, pieceEnd, frame, named, marks, decorators, seenIn, name, nameIsDefault: false, ambient, bindingNames: true);
                return index + 1;
            }

            // A type Backbone builds by a call of extend on another - `var View = Backbone.View.extend({...})`: a type that
            // inherits what it extends, the objects it is given its members.
            if (valueAt >= 0 && ExtendedAt(valueAt, pieceEnd) is { } extended)
            {
                Extended(begins, header, nameAt, name, extended.Chain, extended.Objects, pieceEnd, frame, marks, decorators, named, seenIn);
                return index + 1;
            }

            var key = _extract.Add(new ExtractNode(Id(frame.Qualify(name)), CodeNodeKinds.Member, name, frame.Qualify(name), _scan[begins].Line, _scan[_scan.LastOf(pieceEnd)].EndLine, ExtractText.Signature(ExtractText.Flat($"{_scan.Spelled(head, _scan.Next(at))} {_scan.Spelled(nameAt, assign)}")))
            {
                SubKind = word == "const" ? "constant" : "variable",
                Scope = frame.Scope,
                Parent = frame.Parent,
                Summary = ScanComments.Summary(_scan, begins),
                Modifiers = [.. named, .. marks],
                Prototype = ambient,
                ValueType = ValueTypeOf(typeStart, typeEnd, assign, pieceEnd),
                SeenIn = seenIn,

                // Made with each component, whatever names it.
                WithHolder = frame.Parent is null && valueAt >= 0 && !ambient && IsSetup(_scan[begins].Line),
            });

            Placed(key, nameAt, begins, _scan.LastOf(pieceEnd));

            Registered(key, frame, name);

            if (frame.Parent is null && !(typeStart >= 0 && IsFunctionType(typeStart, typeEnd)))
            {
                _values.Add(name);
            }

            if (typeStart >= 0)
            {
                TypeReferences(key, typeStart, typeEnd);
            }

            if (valueAt >= 0 && !ambient)
            {
                var to = pieceEnd;
                Defer(() => Calls(_text, valueAt, to, key, new Locals(), null));
            }

            return index + 1;
        }

        _walks.Walk(0, pieces.Count, Declarator);
        return stop;
    }

    /// <summary>
    /// The declarators from <paramref name="from"/> to <paramref name="to"/>, split at their top-level commas: groups
    /// passed over, and a list of type arguments or of a generic arrow's type parameters (<c>&lt;T,&gt;(x: T) =&gt; x</c>).
    /// </summary>
    private List<(int Start, int End)> Declarators(int from, int to)
    {
        var pieces = new List<(int Start, int End)>();
        var start = -1;

        for (var at = from; at < to && at < _scan.Count; at++)
        {
            if (_scan.Is(at, ","))
            {
                if (start >= 0)
                {
                    pieces.Add((start, at));
                }

                start = -1;
                continue;
            }

            start = start < 0 ? at : start;

            if (_scan.Opens(at))
            {
                at = Math.Max(at, Math.Min(_scan.Past(at), to) - 1);
            }
            else if (_types is not null && _scan.Is(at, "<") && ScanCalls.TypeArgumentsEnd(_scan, at, _types) is var past and > 0 && past <= to
                && (_scan.IsName(_scan.Previous(at)) || _scan.Is(past, "(")))
            {
                at = past - 1;
            }
        }

        if (start >= 0)
        {
            pieces.Add((start, Math.Min(to, _scan.Count)));
        }

        return pieces;
    }

    /// <summary>The type a value is declared with - its annotation's from <paramref name="typeStart"/> - or that its value from past <paramref name="assign"/> makes; <see langword="null"/> where neither says one.</summary>
    private string? ValueTypeOf(int typeStart, int typeEnd, int assign, int end)
        => typeStart >= 0 ? TypeKey(_scan, typeStart, typeEnd) is { } declared and not "any" ? declared : null
            : assign < end ? Made(_scan, _scan.Next(assign), end)
            : null;

    /// <summary>
    /// A function, a method, an accessor or an arrow bound to a name, named <paramref name="name"/> at
    /// <paramref name="nameAt"/>, of <paramref name="function"/>'s shape: a member node over its head and body, what its
    /// signature names, the member it overrides, its decorators' calls and what its body calls - a member that extends the type
    /// <paramref name="extends"/> names where one is given (<see cref="ExtractNode.Extends"/>). Answers where the next
    /// declaration begins.
    /// </summary>
    private int Bound(int start, int head, int nameAt, string name, FunctionShape function, ScanFrame frame, List<string> marks, List<(int Start, int End)> decorators, List<string> modifiers, string subKind, QualifiedName? seenIn, IReadOnlyList<string>? exports, string? extends = null)
    {
        Callable(start, head, nameAt, name, function, frame, marks, decorators, modifiers, subKind, seenIn, exports, extends);
        return function.Last + 1;
    }

    /// <summary>What JavaScript calls of any value it has to turn into a text, a number or JSON, of one it awaits, and of one it goes over, by its iterator.</summary>
    private static readonly HashSet<string> CalledByJavaScript = new(StringComparer.Ordinal) { "toString", "valueOf", "toJSON", "then", "next", "return", "throw" };

    /// <summary>
    /// Whether code may run <paramref name="node"/> and write no name of it: a constructor, which <c>new</c> runs by its type's name, and what JavaScript calls itself
    /// (<see cref="CalledByJavaScript"/>). A member whose name is a symbol's is no node.
    /// </summary>
    internal static bool RunsUnnamed(ExtractNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.SubKind == "constructor"
            || (node.SubKind == "method" && node.Parent is not null && CalledByJavaScript.Contains(node.Name) && !node.Modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal));
    }

    /// <summary>The member node <see cref="Bound"/> makes, a member extending the type <paramref name="extends"/> where one is given; answers its key.</summary>
    private QualifiedName Callable(int start, int head, int nameAt, string name, FunctionShape function, ScanFrame frame, List<string> marks, List<(int Start, int End)> decorators, List<string> modifiers, string subKind, QualifiedName? seenIn, IReadOnlyList<string>? exports, string? extends = null)
    {
        var qualified = frame.Qualify(name);
        var getter = subKind == "getter";
        var prototype = function.Body < 0 || _declarations;
        var parameters = function.Parameters;

        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[start].Line, _scan[Math.Max(function.Last, start)].EndLine, _scan.Signature(head, function.SignatureEnd))
        {
            SubKind = subKind,
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = function.Body >= 0 ? _scan[function.Body].Line : null,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = [.. modifiers.Distinct(StringComparer.Ordinal), .. marks],
            MinArity = getter ? null : parameters.Least,
            MaxArity = getter ? null : parameters.Most,
            Prototype = prototype,
            ValueType = getter && function.ReturnStart >= 0 && TypeKey(_scan, function.ReturnStart, function.ReturnEnd) is { } type and not "any" ? type : null,
            SeenIn = seenIn,
            Exports = exports,
            Extends = extends,
            Joined = extends is not null,
            MembersByReceiver = extends is not null,
            WithHolder = subKind == "constructor",
        });

        Placed(key, subKind == "constructor" ? start : name == "default" ? (function.Name >= 0 ? function.Name : start) : NameAt(start, nameAt + 1, name), start, Math.Max(function.Last, start));

        // A member extending a type from outside its body binds no name of its file's: what is called on the type reaches it.
        if (extends is null)
        {
            Registered(key, frame, name);
        }

        var own = function.Own.Where(_typeParameters.Add).ToList();
        var runs = decorators.Count > 0 || parameters.Decorators.Count > 0 || (subKind == "constructor" && frame.Parent is { } made && _decorated.Contains(made)) ? Written.Alone : Written.Erased;

        try
        {
            if (function.ReturnStart >= 0)
            {
                TypeReferences(key, function.ReturnStart, function.ReturnEnd, runs: runs);
            }

            foreach (var (spanStart, spanEnd) in parameters.TypeSpans)
            {
                TypeReferences(key, spanStart, spanEnd, runs: runs);
            }
        }
        finally
        {
            _typeParameters.ExceptWith(own);
        }

        Overriding(key, name, nameAt, modifiers, declared: subKind != "constructor" && frame.Parent is { } holder && _derived.Contains(holder));
        DecoratorCalls(key, decorators, frame.Owner);

        // What its parameters' decorators call, and what their defaults read and hold.
        DecoratorCalls(key, [.. parameters.Decorators], frame.Owner);

        foreach (var (defaultStart, defaultEnd) in parameters.Defaults)
        {
            Calls(_text, defaultStart, defaultEnd, key, new Locals(), frame.Owner);
        }

        if (function.Body >= 0)
        {
            var typeParameters = _typeParameters.Concat(function.Own).ToList();
            var owner = frame.Owner;

            Defer(() =>
            {
                var added = typeParameters.Where(_typeParameters.Add).ToList();

                try
                {
                    // A function expression's own name is its body's to call itself by: const f = function g() { g(); }.
                    var locals = new Locals(parameters);

                    if (function.Name >= 0 && _scan.Text(function.Name) != name)
                    {
                        locals.LocalFunction(_scan.Text(function.Name));
                    }

                    Calls(_text, function.Body + 1, function.Last + (function.Arrow ? 1 : 0), key, locals, owner);
                }
                finally
                {
                    _typeParameters.ExceptWith(added);
                }
            });
        }

        return key;
    }

    /// <summary>
    /// Reads <paramref name="read"/> once the declarations around it are: the file's every one, or its type's every member - in
    /// the wrapper's body it is written in (<see cref="_region"/>), as it is read then.
    /// </summary>
    private void Defer(Action read)
    {
        if (_bodies is null)
        {
            read();
            return;
        }

        var region = _region;

        _bodies.Add(() =>
        {
            var outer = _region;
            _region = region;

            try
            {
                read();
            }
            finally
            {
                _region = outer;
            }
        });
    }

    /// <summary>
    /// The keys of the declarations named <paramref name="name"/> at the top that <paramref name="region"/> - a wrapper's scope,
    /// none for the file's top - stands in: its own where it declares that name, else those of the wrapper around it, and so out
    /// to the file's top, as a function's body sees what is around it unless it declares the name itself; none where nothing does.
    /// </summary>
    private IReadOnlyList<QualifiedName> TopKeys(string name, QualifiedName? region)
    {
        while (true)
        {
            if (_topKeys.TryGetValue((region, name), out var keys))
            {
                return keys;
            }

            if (region is null)
            {
                return [];
            }

            region = _regions[region].Around;
        }
    }

    /// <summary>The keys of the declarations named <paramref name="name"/> seen from where the reading stands (<see cref="_region"/>).</summary>
    private IReadOnlyList<QualifiedName> TopKeys(string name) => TopKeys(name, _region);

    /// <summary>Notes that the file exports what <paramref name="local"/> names, by <paramref name="exported"/>, as of the place the reading stands (<see cref="_region"/>).</summary>
    private void Export(string local, string exported, int line) => _exported.Add((local, exported, line, _region, null));

    /// <summary>
    /// Notes that the file exports the declaration of <paramref name="key"/>, which the export at <paramref name="line"/> declares
    /// where it is written, by <paramref name="exported"/>: made visible by the one rule every export is (<see cref="Exported"/>).
    /// </summary>
    private void Export(QualifiedName key, string exported, int line) => _exported.Add((_extract.Node(key).Name, exported, line, _region, key));

    /// <summary>The index of the <c>{</c> that opens a type's body from <paramref name="at"/>, past its clauses; -1 where a <c>;</c> or a closing brace comes first.</summary>
    private int BodyOpen(int at, int end)
    {
        for (; at < end && at < _scan.Count; at++)
        {
            if (_scan.Is(at, "{"))
            {
                return at;
            }

            if (_scan.Is(at, ";") || _scan.Is(at, "}"))
            {
                return -1;
            }

            if (_scan.Is(at, "(") || _scan.Is(at, "["))
            {
                at = _scan.Bounds(at, end).Past - 1;
            }
            else if (_typescript && _scan.Is(at, "<"))
            {
                at = Angle(_scan, at, end) - 1;
            }
        }

        return -1;
    }

    /// <summary>The names of the type parameters the list at <paramref name="less"/> declares.</summary>
    private List<string> TypeParameters(int less, int end) => TypeParameters(_scan, less, end);

    /// <summary>The names of the type parameters the list at <paramref name="less"/> of <paramref name="scan"/> declares.</summary>
    private List<string> TypeParameters(ScannedText scan, int less, int end)
    {
        var past = Angle(scan, less, end);

        return [.. ScanCalls.Split(scan, less + 1, past - 1, _types)
            .Select(piece => scan.Code(piece.Start, piece.End).FirstOrDefault(index => scan.IsName(index) && !(scan.Text(index) is "const" or "in" or "out"), -1))
            .Where(index => index >= 0)
            .Select(index => scan.Text(index))];
    }

    // ---- Statements' ends ----

    /// <summary>The index past the statement that begins at <paramref name="at"/>, within <paramref name="end"/> (<see cref="JsStatements.End"/>).</summary>
    private int StatementEnd(int at, int end, bool commas = false, bool typed = false) => _statements.End(at, end, commas, typed);

    /// <summary>
    /// The index past the type that begins at <paramref name="at"/>, within <paramref name="end"/>: names and their
    /// chains, type arguments, unions and intersections, arrays, tuples and object types, function types and their
    /// arrows, conditional types, predicates, literal types - stopping where a type is complete and what follows goes on
    /// with none, as a body's brace or an arrow function's arrow.
    /// </summary>
    private static int TypeEnd(ScannedText scan, int at, int end)
    {
        var expected = true;
        var conditions = 0;

        while (at < end && at < scan.Count)
        {
            if (expected)
            {
                if (scan.Is(at, "(") || scan.Is(at, "{") || scan.Is(at, "["))
                {
                    var past = Math.Min(scan.Past(at), end);

                    // A function type's parameters: its arrow, then its return type.
                    if (scan.Is(at, "(") && scan.Is(past, "=>"))
                    {
                        at = scan.Next(past);
                        continue;
                    }

                    at = past;
                    expected = false;
                }
                else if (scan.Is(at, "<"))
                {
                    at = Angle(scan, at, end);
                }
                else if (scan.IsName(at) && scan.Text(at) is "typeof" or "keyof" or "readonly" or "unique" or "infer" or "new" or "abstract" or "asserts")
                {
                    at = scan.Next(at);
                }
                else if (scan.Is(at, "import") && scan.Is(scan.Next(at), "("))
                {
                    // typeof import('./x')
                    at = Math.Min(scan.Past(scan.Next(at)), end);
                    expected = false;
                }
                else if (scan.IsName(at) || scan[at].Kind is ScanTokenKind.Number or ScanTokenKind.Text)
                {
                    at = scan.Next(at);
                    expected = false;
                }
                else if (scan.Is(at, "|") || scan.Is(at, "&") || scan.Is(at, "-") || scan.Is(at, "..."))
                {
                    at = scan.Next(at);
                }
                else
                {
                    return at;
                }
            }
            else if (scan.Is(at, "<"))
            {
                at = Angle(scan, at, end);
            }
            else if (scan.Is(at, "["))
            {
                at = Math.Min(scan.Past(at), end);
            }
            else if (scan.Is(at, "|") || scan.Is(at, "&") || scan.Is(at, "."))
            {
                at = scan.Next(at);
                expected = true;
            }
            else if (scan.Is(at, "extends") || scan.Is(at, "is"))
            {
                at = scan.Next(at);
                expected = true;
            }
            else if (scan.Is(at, "?") && IsConditional(scan, at))
            {
                conditions++;
                at = scan.Next(at);
                expected = true;
            }
            else if (scan.Is(at, ":") && conditions > 0)
            {
                conditions--;
                at = scan.Next(at);
                expected = true;
            }
            else
            {
                return at;
            }
        }

        return Math.Min(end, scan.Count);
    }

    /// <summary>
    /// The index past the <c>&gt;</c> that closes the <c>&lt;</c> at <paramref name="less"/>, within <paramref name="end"/>:
    /// a list of type arguments or parameters, every group within passed over - an object type's braces among them,
    /// <c>&lt;T extends object = {}&gt;</c> - and cut short at a <c>;</c>; always past <paramref name="less"/>.
    /// </summary>
    internal static int Angle(ScannedText scan, int less, int end)
    {
        var depth = 0;

        for (var at = less; at < end && at < scan.Count; at++)
        {
            if (scan.Is(at, "<"))
            {
                depth++;
            }
            else if (scan.Is(at, ">") && --depth == 0)
            {
                return at + 1;
            }
            else if (scan.Opens(at))
            {
                at = Math.Max(at, Math.Min(scan.Past(at), end) - 1);
            }
            else if (scan.Is(at, ";") || scan.Is(at, "}") || scan.Is(at, ")") || scan.Is(at, "]"))
            {
                return Math.Max(at, less + 1);
            }
        }

        return Math.Max(Math.Min(end, scan.Count), less + 1);
    }

    /// <summary>Whether the <c>?</c> at <paramref name="at"/> is a conditional type's: an <c>extends</c> stands before it, past what it tests.</summary>
    private static bool IsConditional(ScannedText scan, int at)
    {
        for (var index = scan.Previous(at); index >= 0; index = scan.Previous(index))
        {
            if (scan.Is(index, "extends"))
            {
                return true;
            }

            if (scan.Is(index, ")") || scan.Is(index, "]") || scan.Is(index, "}"))
            {
                if (scan.Match(index) is not (var open and >= 0))
                {
                    return false;
                }

                index = open;
            }
            else if (scan.Opens(index) || scan.Is(index, ";") || scan.Is(index, ",") || scan.Is(index, "=") || scan.Is(index, ":"))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>The calls a component's compiler reads the type arguments of, and makes code that runs of: the props, what it emits and its models.</summary>
    private static readonly IReadOnlySet<string> Compiled = new HashSet<string>(StringComparer.Ordinal) { "defineProps", "defineEmits", "defineModel" };

    /// <summary>What of the types a run of tokens names is left as the code runs, where TypeScript erases every type else.</summary>
    private enum Written
    {
        /// <summary>Nothing.</summary>
        Erased,

        /// <summary>
        /// Each it names, and no type argument of one: what a decorator marks - a field, a method, a constructor's class or a
        /// parameter - gives its framework the types it is written with (<c>emitDecoratorMetadata</c>, and Angular's own compiler).
        /// Which setting a file is compiled by is another file's to say, so it is taken so of each.
        /// </summary>
        Alone,

        /// <summary>Each it names, at any depth: what a component's compiler makes code of (<see cref="Compiled"/>).</summary>
        Whole,
    }

    // ---- Parameters ----

    /// <summary>A parameter property's tokens: where it begins and ends, its name, its type's span, and its modifiers.</summary>
    private sealed record ParameterProperty(int Start, int End, int NameAt, int TypeStart, int TypeEnd, List<string> Modifiers);

    /// <summary>
    /// A callable's parameters: how many a call gives - in TypeScript its required ones the fewest and all of them the
    /// most, none where a rest one takes any; in JavaScript any number - the spans of their types, the names each binds
    /// with the type it is declared with, those of a function type, the parameter properties a constructor declares, and
    /// each parameter's decorators and default, whose code is the callable's.
    /// </summary>
    private sealed record Parameters(int? Least, int? Most, IReadOnlyList<(int Start, int End)> TypeSpans, IReadOnlyDictionary<string, string?> Locals, IReadOnlySet<string> Functions, IReadOnlyList<ParameterProperty> Properties)
    {
        /// <summary>Each parameter's decorators, each from its <c>@</c> to past it.</summary>
        public IReadOnlyList<(int Start, int End)> Decorators { get; init; } = [];

        /// <summary>Each parameter's default, from past its <c>=</c> to its end.</summary>
        public IReadOnlyList<(int Start, int End)> Defaults { get; init; } = [];
    }

    /// <summary>The parameters between the parentheses at <paramref name="open"/> and <paramref name="close"/>.</summary>
    private Parameters ParametersOf(ScannedText scan, int open, int close)
    {
        var least = 0;
        var most = 0;
        var rest = false;
        var spans = new List<(int, int)>();
        var locals = new Dictionary<string, string?>(StringComparer.Ordinal);
        var functions = new HashSet<string>(StringComparer.Ordinal);
        var properties = new List<ParameterProperty>();
        var decorators = new List<(int Start, int End)>();
        var defaults = new List<(int Start, int End)>();

        foreach (var (start, end) in ScanCalls.Split(scan, open + 1, close, _types))
        {
            var at = SkipDecorators(scan, start, end, decorators);
            var modifiers = new List<string>();

            while (scan.IsName(at) && ParameterModifiers.Contains(scan.Text(at)) && scan.Next(at) < end && (scan.IsName(scan.Next(at)) || scan.Opens(scan.Next(at))))
            {
                modifiers.Add(scan.Text(at));
                at = scan.Next(at);
            }

            // TypeScript's this parameter says what the function is called on, its type's, and takes no argument.
            if (scan.Is(at, "this") && scan.Is(scan.Next(at), ":"))
            {
                spans.Add((scan.Next(scan.Next(at)), end));
                continue;
            }

            if (scan.Is(at, "..."))
            {
                rest = true;
                at = scan.Next(at);
            }

            var nameAt = scan.IsName(at) ? at : -1;
            var next = nameAt >= 0 ? scan.Next(at) : scan.Opens(at) ? Math.Min(scan.Past(at), end) : end;

            if (nameAt < 0 && scan.Opens(at))
            {
                var (bound, given) = Pattern(scan, at);

                foreach (var name in bound)
                {
                    locals[name] = null;
                }

                defaults.AddRange(given);
            }

            var optional = false;

            if (scan.Is(next, "?"))
            {
                optional = true;
                next = scan.Next(next);
            }

            var typeStart = _typescript && scan.Is(next, ":") && next < end ? scan.Next(next) : -1;
            var assign = ScanCalls.TopLevel(scan, typeStart >= 0 ? typeStart : next, end, "=", _types);
            var typeEnd = typeStart >= 0 ? assign : -1;
            optional |= assign < end;

            if (assign < end)
            {
                defaults.Add((assign + 1, end));
            }

            if (typeStart >= 0)
            {
                spans.Add((typeStart, typeEnd));
            }

            if (nameAt >= 0)
            {
                var name = scan.Text(nameAt);
                locals[name] = typeStart >= 0 ? TypeKey(scan, typeStart, typeEnd) : null;

                if (typeStart >= 0 && IsFunctionType(scan, typeStart, typeEnd))
                {
                    functions.Add(name);
                }

                if (modifiers.Count > 0)
                {
                    properties.Add(new ParameterProperty(start, end, nameAt, typeStart, typeEnd, modifiers));
                }
            }

            if (!rest)
            {
                most++;
                least += optional ? 0 : 1;
            }
        }

        return (_typescript
            ? new Parameters(least, rest ? null : most, spans, locals, functions, properties)
            : new Parameters(0, null, spans, locals, functions, properties)) with { Decorators = decorators, Defaults = defaults };
    }

    /// <summary>Past the decorators of a parameter at <paramref name="at"/>, within <paramref name="end"/>, each from its <c>@</c> to past it among <paramref name="decorators"/>.</summary>
    private static int SkipDecorators(ScannedText scan, int at, int end, List<(int Start, int End)> decorators)
    {
        while (at < end && scan.Is(at, "@") && scan.IsName(scan.Next(at)))
        {
            var (_, past) = ChainAt(scan, scan.Next(at), end);
            var decorator = at;
            at = scan.Is(past, "(") ? Math.Min(scan.Past(past), end) : past;
            decorators.Add((decorator, at));
        }

        return at;
    }

    /// <summary>The names the pattern the bracket at <paramref name="open"/> opens binds: each name a comma, a closer or a default follows, and no key's.</summary>
    private static List<string> PatternNames(ScannedText scan, int open) => Pattern(scan, open).Names;

    /// <summary>
    /// The names a list of patterns binds as JavaScript binds a function's parameters - <c>item, index</c>,
    /// <c>{ row: line }</c> <c>line</c> alone, <c>[first, ...rest]</c> both, a default's value none: what a markup's loop
    /// or slot declares for what it holds, as the code of its framework's compiled template binds it.
    /// </summary>
    /// <param name="patterns">The patterns, written as a parameter list's are, without its parentheses.</param>
    internal static List<string> Binds(string patterns)
    {
        var scan = JsLexer.Scan($"[{patterns}]", markup: false).Scan;
        return scan.Count > 0 ? PatternNames(scan, 0) : [];
    }

    /// <summary>
    /// What the pattern the bracket at <paramref name="open"/> opens binds - each name a comma, a closer or a default
    /// follows, and no key's - and the spans of the default values it gives them: code, which binds no name of its own -
    /// <c>{ size = fallback }</c> binds <c>size</c> and reads <c>fallback</c> -, a key it computes among them:
    /// <c>{ [key]: value }</c> binds <c>value</c> and reads <c>key</c>.
    /// </summary>
    private static (List<string> Names, List<(int Start, int End)> Defaults) Pattern(ScannedText scan, int open)
    {
        var names = new List<string>();
        var defaults = new List<(int Start, int End)>();
        var close = scan.Match(open) is var matched and > 0 ? matched : open;

        for (var at = open + 1; at < close; at++)
        {
            var next = scan.Next(at);

            if (scan.Is(at, "[") && scan.Match(at) is var key && key > at && scan.Is(scan.Next(key), ":"))
            {
                defaults.Add((next, key));
                at = key;
                continue;
            }

            if (scan.Is(at, "="))
            {
                // A default runs to the comma or the closer that ends it, a bracket it holds passed over.
                var end = next;

                while (end < close && !(scan.Is(end, ",") || scan.Is(end, "}") || scan.Is(end, "]") || scan.Is(end, ")")))
                {
                    end = scan.Opens(end) ? Math.Max(Math.Min(scan.Past(end), close), end + 1) : end + 1;
                }

                defaults.Add((next, end));
                at = end - 1;
                continue;
            }

            if (scan.IsName(at) && !IsMember(scan, scan.Previous(at)) && (scan.Is(next, ",") || scan.Is(next, "}") || scan.Is(next, "]") || scan.Is(next, "=")))
            {
                names.Add(scan.Text(at));
            }
        }

        return (names, defaults);
    }

    // ---- What a body calls ----

    /// <summary>
    /// The names a body binds, scope by scope as JavaScript scopes them: each local's and parameter's type where the code
    /// says one, those of a function type, and its local functions. What a block declares by <c>let</c>, <c>const</c>,
    /// <c>class</c> and <c>function</c> is the block's, a <c>var</c> and a parameter the function's: a name a scope binds
    /// hides the same name an outer scope binds, or the file's or an import's, until that scope ends - and no further.
    /// </summary>
    /// <remarks>
    /// The scopes are a stack the reading opens and closes as it reaches them, each name's bindings one of its own, the
    /// innermost last: a name is looked up at once, and a scope closed takes back what it bound - so code nested any depth
    /// costs what it writes, and memory alone bounds the nesting.
    /// </remarks>
    private sealed class Locals
    {
        /// <summary>The scopes open, the body's own first: a function's, which no text's end closes.</summary>
        private readonly List<LocalScope> _scopes = [new LocalScope(null, int.MaxValue, Function: true)];

        /// <summary>Where in <see cref="_scopes"/> each function's scope stands, the innermost last: where a <c>var</c> is bound.</summary>
        private readonly List<int> _functions = [0];

        /// <summary>Each name's bindings, by the scope each is of, the outermost first.</summary>
        private readonly Dictionary<string, List<(int Scope, LocalName Name)>> _names = new(StringComparer.Ordinal);

        /// <summary>Code outside every function its caller calls: a file's top, a value's initializer.</summary>
        public Locals()
        {
        }

        /// <summary>A function's body, which its callers call, with what its <paramref name="parameters"/> bind.</summary>
        public Locals(Parameters parameters)
        {
            Called = 1;
            Bind(parameters);
        }

        /// <summary>
        /// How many functions their callers call are open - the body's own among them, where it is one's - and not run
        /// where they are written, as a test's function and a repeat's are: a test made in any of them is run in groups
        /// the caller's code makes.
        /// </summary>
        public int Called { get; private set; }

        /// <summary>
        /// The types the body writes - a declarator's annotation, a parameter's, a return type, a call's type arguments -
        /// each by where its first token begins in the source, with the text it is read in and the index past it: names
        /// a type's, which the code read references and goes on past.
        /// </summary>
        public Dictionary<long, (ScannedText Scan, int End)> Typed { get; } = [];

        /// <summary>The type parameters of the generic functions the body writes: no type the repository declares.</summary>
        public HashSet<string> TypeParameters { get; } = new(StringComparer.Ordinal);

        /// <summary>Notes the type of <paramref name="scan"/> from <paramref name="start"/> to <paramref name="end"/> among those the body writes (<see cref="Typed"/>).</summary>
        public void Type(ScannedText scan, int start, int end)
        {
            if (start >= 0 && start < end && start < scan.Count)
            {
                Typed[scan[start].Start] = (scan, end);
            }
        }

        /// <summary>How many scopes are open: what a run of code of its own closes back to once it is read (<see cref="CloseTo"/>).</summary>
        public int Depth => _scopes.Count;

        /// <summary>
        /// Opens a scope of <paramref name="scan"/> that ends at the token <paramref name="end"/>: a block's, or a
        /// function's - which binds its <c>var</c>s and its parameters too - where <paramref name="function"/>, one its
        /// caller calls where <paramref name="called"/> (<see cref="Called"/>).
        /// </summary>
        public void Open(ScannedText scan, int end, bool function, bool called = false)
        {
            if (function)
            {
                _functions.Add(_scopes.Count);
            }

            _scopes.Add(new LocalScope(scan, end, function) { Called = function && called });
            Called += function && called ? 1 : 0;
        }

        /// <summary>Closes each scope of <paramref name="scan"/> the reading has come to the end of at <paramref name="at"/>, the innermost first.</summary>
        public void Reach(ScannedText scan, int at)
        {
            while (_scopes.Count > 1 && _scopes[^1].Scan == scan && _scopes[^1].End <= at)
            {
                Close();
            }
        }

        /// <summary>Closes the scopes opened past the first <paramref name="depth"/> (<see cref="Depth"/>).</summary>
        public void CloseTo(int depth)
        {
            while (_scopes.Count > Math.Max(depth, 1))
            {
                Close();
            }
        }

        /// <summary>Whether a scope open binds <paramref name="name"/> at all.</summary>
        public bool Binds(string name) => _names.ContainsKey(name);

        /// <summary>Whether the innermost scope that binds <paramref name="name"/> binds it a value: a local, a parameter.</summary>
        public bool HoldsValue(string name) => Innermost(name) is { Value: true };

        /// <summary>The type of the value <paramref name="name"/> is where it is one (<see cref="HoldsValue"/>) - none where the code says none - and whether it is.</summary>
        public bool TryGetType(string name, out string? type)
        {
            if (Innermost(name) is { Value: true } bound)
            {
                type = bound.Type;
                return true;
            }

            type = null;
            return false;
        }

        /// <summary>Whether the innermost scope that binds <paramref name="name"/> binds it a value of a function type.</summary>
        public bool IsFunctionValue(string name) => Innermost(name) is { FunctionValue: true };

        /// <summary>Whether the innermost scope that binds <paramref name="name"/> binds it a function the body declares.</summary>
        public bool IsLocalFunction(string name) => Innermost(name) is { LocalFunction: true };

        /// <summary>Binds <paramref name="name"/> a value of <paramref name="type"/>, in the innermost scope - its function's where <paramref name="ofFunction"/>, as a <c>var</c> is.</summary>
        public void Value(string name, string? type, bool ofFunction = false) => Declare(name, ofFunction, bound => bound with { Value = true, Type = type });

        /// <summary>Binds <paramref name="name"/> a value of a function type (<see cref="Value"/>).</summary>
        public void FunctionValue(string name, bool ofFunction = false) => Declare(name, ofFunction, bound => bound with { FunctionValue = true });

        /// <summary>Binds <paramref name="name"/> a function the body declares, whose calls are the body's own (<see cref="Value"/>).</summary>
        public void LocalFunction(string name, bool ofFunction = false) => Declare(name, ofFunction, bound => bound with { LocalFunction = true });

        /// <summary>Binds the names <paramref name="parameters"/> bind in the innermost function's scope.</summary>
        public void Bind(Parameters parameters)
        {
            foreach (var (name, type) in parameters.Locals)
            {
                Value(name, type, ofFunction: true);
            }

            foreach (var name in parameters.Functions)
            {
                FunctionValue(name, ofFunction: true);
            }
        }

        /// <summary>What the innermost scope that binds <paramref name="name"/> binds it; none where no scope open does.</summary>
        private LocalName? Innermost(string name) => _names.TryGetValue(name, out var bindings) ? bindings[^1].Name : null;

        /// <summary>
        /// Binds <paramref name="name"/> as <paramref name="bind"/> says in the innermost scope, or the innermost function's
        /// where <paramref name="ofFunction"/>: beside what that scope binds it already, under what scopes within bind it.
        /// </summary>
        private void Declare(string name, bool ofFunction, Func<LocalName, LocalName> bind)
        {
            var scope = ofFunction ? _functions[^1] : _scopes.Count - 1;

            if (!_names.TryGetValue(name, out var bindings))
            {
                _names[name] = bindings = [];
            }

            var at = bindings.Count;

            while (at > 0 && bindings[at - 1].Scope > scope)
            {
                at--;
            }

            if (at > 0 && bindings[at - 1].Scope == scope)
            {
                bindings[at - 1] = (scope, bind(bindings[at - 1].Name));
                return;
            }

            bindings.Insert(at, (scope, bind(default)));
            _scopes[scope].Bound.Add(name);
        }

        /// <summary>Closes the innermost scope: each name it bound bound as the scope around binds it, or not at all.</summary>
        private void Close()
        {
            var index = _scopes.Count - 1;

            // The scopes within it are closed: each name's binding of it is the innermost.
            foreach (var name in _scopes[index].Bound)
            {
                var bindings = _names[name];
                bindings.RemoveAt(bindings.Count - 1);

                if (bindings.Count == 0)
                {
                    _names.Remove(name);
                }
            }

            if (_functions[^1] == index)
            {
                _functions.RemoveAt(_functions.Count - 1);
            }

            Called -= _scopes[index].Called ? 1 : 0;
            _scopes.RemoveAt(index);
        }
    }

    /// <summary>
    /// One scope <see cref="Locals"/> holds: the text it is of and the token it ends at - none for a body's own, which no
    /// token ends - whether it is a function's, and the names it binds.
    /// </summary>
    private sealed record LocalScope(ScannedText? Scan, int End, bool Function)
    {
        /// <summary>The names it binds, each once, in the order bound.</summary>
        public List<string> Bound { get; } = [];

        /// <summary>Whether it is a function's its caller calls (<see cref="Locals.Called"/>).</summary>
        public bool Called { get; init; }
    }

    /// <summary>What one scope binds a name: a value - of a type where the code says one - a value of a function type, a function the body declares; any of them together.</summary>
    private readonly record struct LocalName(bool Value, string? Type, bool FunctionValue, bool LocalFunction);

    /// <summary>
    /// Each call the tokens of <paramref name="text"/> from <paramref name="from"/> to <paramref name="to"/> make, from the
    /// node of <paramref name="key"/> - where none is given the wrapper's whose body is read (<see cref="Wrapping"/>), else the
    /// module's, made where it is first needed: a reference by
    /// its name and arity, qualified by its receiver where the code says - a member's, <c>this</c>, <c>super</c>, an
    /// import's prefix - <c>new</c> an <c>instantiates</c> one, a JSX element's component a call, and what it cannot bind
    /// marked dynamic. A template's and an element's code are read as text of their own, an import a call makes an import
    /// with the names the code takes of it used (<see cref="Loaded"/>), what a call reads by what it is given kept
    /// (<see cref="Given"/>), each string's path too, and a test's and a group's calls nodes of their own.
    /// <paramref name="owner"/> is the type whose members the body sees.
    /// </summary>
    /// <remarks>
    /// What a template's holes and an element's expressions hold, and what a test group's arguments hold, is a run of
    /// code of its own, read on a stack of runs - never a call into this - before the run it stands in goes on; so code
    /// nested any depth is read whole, and memory alone bounds the nesting.
    /// </remarks>
    private void Calls(InterpolatedText text, int from, int to, QualifiedName? key, Locals locals, string? owner)
    {
        // A wrapper's body's code outside its declarations is the calls of the wrapper's node, as the top's are of the module's.
        key ??= _region is { } region ? _regions[region].Code : null;

        var runs = new Stack<CallsRun>();
        runs.Push(new CallsRun(text, from, to, key, Outermost: true));

        while (runs.TryPeek(out var run))
        {
            if (!run.Begun)
            {
                run.Begun = true;
                run.Depth = locals.Depth;

                // A function a body declares is its own from the body's first line: JavaScript hoists it.
                if (run.Key is not null)
                {
                    Hoisted(run.Text.Scan, run.At, run.To, locals);
                }
                else if (run.Outermost)
                {
                    TopCode(run.Text.Scan, run.At, run.To);
                }
            }

            // What the run goes on with once the runs it began are read: an element's components after its expressions.
            if (run.After is { } after)
            {
                run.After = null;
                after();
            }

            // A run read to its end closes the scopes it opened: the code around it goes on in its own.
            if (!CallsOf(run, runs, locals, owner))
            {
                locals.CloseTo(run.Depth);
                runs.Pop();
            }
        }
    }

    /// <summary>
    /// One run of code <see cref="Calls"/> reads: its text, where it stands and ends, the node of what it calls, whether it
    /// is the run its caller asked for - the code itself, not a hole's or a group's - where the loop it stands in ends, and
    /// what it goes on with once the runs it began are read.
    /// </summary>
    private sealed record CallsRun(InterpolatedText Text, int From, int To, QualifiedName? Key, bool Outermost)
    {
        /// <summary>Where the run goes on.</summary>
        public int At { get; set; } = From;

        /// <summary>Whether its first token was reached, and what it hoists read.</summary>
        public bool Begun { get; set; }

        /// <summary>What it goes on with first, once the runs it began are read; none where nothing is.</summary>
        public Action? After { get; set; }

        /// <summary>How many scopes were open as it was reached: what it closes back to once it is read (<see cref="Locals.Depth"/>).</summary>
        public int Depth { get; set; }

        /// <summary>The token the last loop to end of those it has reached ends at: what it makes before that it may make many times.</summary>
        public int LoopEnd { get; set; }

        /// <summary>
        /// Whether its code says a test's description, in which a call makes no test: a test's name is its description, written
        /// whole, so no text is part of two names, however they nest.
        /// </summary>
        public bool Describes { get; init; }
    }

    /// <summary>
    /// Reads <paramref name="run"/> on from where it stands (<see cref="Calls"/>): answers <see langword="true"/> where it
    /// stopped at code of a run of its own - each pushed on <paramref name="runs"/>, the first on top, the run itself to
    /// go on past it once they are read - and <see langword="false"/> where it read to its end.
    /// </summary>
    private bool CallsOf(CallsRun run, Stack<CallsRun> runs, Locals locals, string? owner)
    {
        var text = run.Text;
        var scan = text.Scan;
        var key = run.Key;
        var to = run.To;
        QualifiedName From() => key ?? ModuleKey();

        for (var at = run.At; at < to && at < scan.Count; at++)
        {
            var token = scan[at];
            _extract.Here = token.Start;
            locals.Reach(scan, at);

            // A type the body writes - an annotation, a return type, a call's type arguments - names types, no value the
            // code reads: its references, and the reading goes on past it.
            if (locals.Typed.TryGetValue(token.Start, out var written) && written.Scan == scan)
            {
                locals.Typed.Remove(token.Start);

                if (scan == _scan)
                {
                    TypeReferences(From(), at, Math.Min(written.End, to), locals.TypeParameters);
                }

                at = Math.Max(at, Math.Min(written.End, to) - 1);
                continue;
            }

            if (token.Kind == ScanTokenKind.Text)
            {
                // The literal's constant parts - a template's holes are code, read as code - are its data; markup holds
                // none but its attributes' strings.
                var joined = _paths.Joins(scan, at, key, text.Interpolations);

                foreach (var (value, part) in scan.LiteralParts(token))
                {
                    _extract.Literal(value, part, key, joined);
                }

                // A JSX attribute's string - className, class, id - names the rules that style the element, as any markup's do.
                Selects(scan, token, From);

                var tags = text.Elements is { } elements && elements.TryGetValue(token.Start, out var named) ? named : null;

                void Components()
                {
                    foreach (var (tagStart, tagEnd) in tags ?? [])
                    {
                        Component(scan.Source.Slice(tagStart, tagEnd), text.Lines.LineAt(tagStart), From, locals);
                    }
                }

                // Each hole's code a run of its own, read first; the element's components once they are, then the rest.
                if (text.Interpolations.TryGetValue(token.Start, out var spans) && spans.Count > 0)
                {
                    var holes = spans.Select(span => JsLexer.Scan(scan.Source, span.Start, span.End, text.Lines, _markup, text.Closes)).ToList();

                    for (var hole = holes.Count - 1; hole >= 0; hole--)
                    {
                        runs.Push(new CallsRun(holes[hole], 0, holes[hole].Scan.Count, key, Outermost: false) { Describes = run.Describes });
                    }

                    run.At = at + 1;
                    run.After = tags is null ? null : Components;
                    return true;
                }

                Components();
                continue;
            }

            if (token.Kind != ScanTokenKind.Name)
            {
                if (scan.Is(at, "{") && scan.Match(at) is var brace and > 0 && brace > at)
                {
                    // A block is a scope: what it declares by let, const, class and function is its own, a function from its first line.
                    locals.Open(scan, brace, function: false);
                    Hoisted(scan, at + 1, brace, locals);
                }
                else if (scan.Is(at, "(") && scan.Match(at) is var close and > 0 && IsArrowParameters(scan, close))
                {
                    Signature(scan, at, close, locals);
                }
                else if (_typescript && scan.Is(at, "<") && TypeWritten(scan, at, to, From, locals) is var typedPast and > 0)
                {
                    at = typedPast - 1;
                }
                else if (scan.Is(at, "[") && scan.Match(at) is var shut and > 0 && EndsOperand(scan, scan.Previous(at)))
                {
                    Element(scan, at, shut, From, locals);
                }

                continue;
            }

            _paths.Begins(scan, at, key, text.Interpolations);

            var word = scan.Text(at);
            var line = token.Line;
            var next = scan.Next(at);
            var previous = scan.Previous(at);
            var member = IsMember(scan, previous);

            // A component's defineProps declares the props its template reads as members; the call is read as any is.
            if (!member && _component && word == "defineProps" && scan == _scan)
            {
                DefinedProps(next, to);
            }

            if (!member)
            {
                switch (word)
                {
                    case "function":
                        if (FunctionLocals(scan, at, locals, From) is var past and > 0)
                        {
                            at = past - 1;
                        }

                        continue;

                    // What a catch binds is its block's, and what a loop's head declares the loop's: its head's and its body's.
                    case "catch" when scan.Is(next, "(") && scan.Match(next) is var caught and > 0:
                        locals.Open(scan, BodyEnd(scan, scan.Next(caught), statement: true), function: false);

                        foreach (var bound in scan.Code(next + 1, caught).Where(index => scan.IsName(index) && !scan.Is(scan.Previous(index), ":")).Take(1))
                        {
                            locals.Value(scan.Text(bound), null);
                        }

                        at = caught;
                        continue;

                    case "for":
                        var head = scan.Is(next, "await") ? scan.Next(next) : next;

                        if (scan.Is(head, "(") && scan.Match(head) is var headEnd and > 0)
                        {
                            var loop = BodyEnd(scan, scan.Next(headEnd), statement: true);
                            locals.Open(scan, loop, function: false);
                            run.LoopEnd = Math.Max(run.LoopEnd, loop);
                        }

                        continue;

                    case "while" when scan.Is(next, "(") && scan.Match(next) is var condition and > 0 && !scan.Is(scan.Next(condition), ";"):
                        run.LoopEnd = Math.Max(run.LoopEnd, BodyEnd(scan, scan.Next(condition), statement: true));
                        continue;

                    case "do" when scan.Is(next, "{"):
                        run.LoopEnd = Math.Max(run.LoopEnd, BodyEnd(scan, next));
                        continue;

                    case "class":
                        LocalClass(scan, at, locals);
                        continue;

                    case "new":
                        if (Instantiated(scan, at, From, locals) is var made and > 0)
                        {
                            at = made - 1;
                        }

                        continue;

                    case "super" when scan.Is(next, "("):
                        _extract.Reference(From(), CodeEdgeKinds.Calls, "constructor", line, ScanCalls.CallArity(scan, next, scan.CloseOf(next), _calls), new ExtractQualifier(CodeQualifierKinds.Base));
                        continue;

                    // import('./x'), require('./x'): the file imported, and what is taken of it used; one the code computes
                    // may be of any file, found by its name as the code runs.
                    case "import" or "require" when scan.Is(next, "(") && !locals.HoldsValue(word) && !_bindings.ContainsKey(word):
                        if (WholeSpecifier(scan, next) is { } specifier)
                        {
                            Loaded(scan, at, scan.CloseOf(next), specifier, line, From);
                        }
                        else
                        {
                            _extract.Dynamic(line, $"an {(word == "import" ? "import" : "import by require")} of a module the code computes", ComputedImport);
                        }

                        continue;

                    // The code its string holds may name any declaration, and make some.
                    case "eval" when scan.Is(next, "("):
                        _extract.Dynamic(line, "a call of eval", ComputedCode);
                        continue;

                    case "as" or "satisfies" when _typescript && !scan.Is(next, "const"):
                        var typed = TypeEnd(scan, next, to);

                        if (scan == _scan)
                        {
                            TypeReferences(From(), next, typed);
                        }

                        at = Math.Max(at, typed - 1);
                        continue;

                    case "const" or "let" or "var" when scan.Opens(next):
                        Local(scan, next, to, locals);
                        continue;
                }

                Local(scan, at, to, locals);

                // An arrow's one parameter is its own: its scope ends where the arrow's body does.
                if (scan.Is(next, "=>"))
                {
                    var called = !_here.Contains((scan, at));
                    var past = BodyEnd(scan, scan.Next(next));
                    locals.Open(scan, past, function: true, called: called);
                    locals.Value(word, null, ofFunction: true);
                    continue;
                }
            }

            // A test call is a node of its own, what it is given a run of code of that node's, read first: a table's or a
            // condition's, then its description's and its other arguments'.
            var making = run.Describes ? null : TestWordAt(scan, at, word, member, locals);

            if (_asking is not null && !run.Describes)
            {
                Followed(scan, at, word, member, making, key, locals);
            }

            if (making is { } testWord && TestCall(scan, at, testWord) is { } test
                && Test(scan, at, test, testWord, key, locals, looped: at < run.LoopEnd) is { } tested)
            {
                runs.Push(new CallsRun(text, tested.Described, test.Close, tested.Key, Outermost: false));
                runs.Push(new CallsRun(text, tested.From, tested.Described, tested.Key, Outermost: false) { Describes = true });

                for (var before = test.Before.Count - 1; before >= 0; before--)
                {
                    runs.Push(new CallsRun(text, test.Before[before].From, test.Before[before].To, tested.Key, Outermost: false));
                }

                run.At = test.Close + 1;
                return true;
            }

            // A tagged template: a call of what stands before the template.
            if (IsTemplate(scan, next) && !NoCalls.Contains(word))
            {
                if (member)
                {
                    MemberCall(scan, previous, null, From(), locals, word, line, owner);
                }
                else if (!locals.HoldsValue(word) && !locals.IsLocalFunction(word))
                {
                    var (tagged, qualifier) = Callee(word);
                    _extract.Reference(From(), CodeEdgeKinds.Calls, tagged, line, qualifier: qualifier);
                }

                continue;
            }

            if ((ScanCalls.At(scan, at, member ? _memberCalls : _calls) ?? Optional(scan, at)) is not { } call)
            {
                Used(scan, at, member, From, locals, word, line);
                continue;
            }

            // A method's definition - an object's, a class expression's - is no call: its parameters are locals, their
            // defaults code.
            if (IsDefinition(scan, call))
            {
                if (_typescript && scan.Is(next, "<"))
                {
                    Generic(scan, next, call.Open, From, locals);
                }

                Signature(scan, call.Open, call.Close, locals);
                at = call.Open;
                continue;
            }

            Given(scan, at, call, member, key, From, locals);

            if (member)
            {
                // for (const name of names) and names.forEach(name => ...) alike, its function run where it is written.
                if (Repeats.Contains(word))
                {
                    run.LoopEnd = Math.Max(run.LoopEnd, call.Close);
                    RunHere(scan, ScanCalls.Split(scan, call.Open + 1, call.Close, _types));
                }

                MemberCall(scan, previous, call, From(), locals, word, line, owner);
                continue;
            }

            if (locals.IsLocalFunction(word))
            {
                continue;
            }

            if (locals.Binds(word) || _values.Contains(word))
            {
                _extract.Dynamic(line, $"a call through the function value {word}", FunctionValue);
                continue;
            }

            var (name, qualified) = Callee(word);
            var from = From();
            _extract.Reference(from, CodeEdgeKinds.Calls, name, line, call.Arity, qualified);
        }

        return false;
    }

    /// <summary>
    /// Where the name a <c>function</c> at <paramref name="at"/> is written with stands - past a generator's <c>*</c> - or
    /// what stands there where it has none, and whether it is a generator's.
    /// </summary>
    private static (int Name, bool Generator) FunctionName(ScannedText scan, int at)
    {
        var next = scan.Next(at);
        return scan.Is(next, "*") ? (scan.Next(next), true) : (next, false);
    }

    /// <summary>
    /// The names of the functions the tokens from <paramref name="from"/> to <paramref name="to"/> declare outside every
    /// group they hold - a <c>function</c> where a statement begins (<see cref="Declares(ScannedText, int, int)"/>) - each a local function of the
    /// innermost scope of <paramref name="locals"/>: a group's own are bound as its scope opens.
    /// </summary>
    private static void Hoisted(ScannedText scan, int from, int to, Locals locals)
    {
        for (var at = from; at < to && at < scan.Count; at++)
        {
            if (scan.Opens(at) && scan.Match(at) is var close and > 0 && close > at)
            {
                at = close;
                continue;
            }

            if (scan.Is(at, "function") && Declares(scan, at, from) && FunctionName(scan, at).Name is var name && scan.IsName(name))
            {
                locals.LocalFunction(scan.Text(name));
            }
        }
    }

    /// <summary>
    /// Whether the <c>function</c> or <c>class</c> at <paramref name="at"/>, past a modifier before it, stands where a
    /// statement begins - first of the code from <paramref name="from"/>, or after a block, a statement's end or a
    /// condition's parenthesis - and so declares its name in the scope it stands in, where one an expression writes names
    /// its own body alone.
    /// </summary>
    private static bool Declares(ScannedText scan, int at, int from)
    {
        var before = scan.Previous(at);

        if (scan.Is(before, "async") || scan.Is(before, "abstract") || scan.Is(before, "declare"))
        {
            before = scan.Previous(before);
        }

        return before < from || scan.Is(before, "{") || scan.Is(before, "}") || scan.Is(before, ";") || scan.Is(before, ")");
    }

    /// <summary>
    /// A <c>function</c> expression or declaration at <paramref name="at"/> in a body: its parameters its body's locals
    /// and their types and its return type written types (<see cref="Signature"/>), its type parameters none the
    /// repository declares, its name a local function, whose calls are what the body around it calls - the scope's it is
    /// declared in, or an expression's own body's; answers the index of its parameters' parenthesis, from which the code
    /// read goes on - a default is code - or 0 where none follow.
    /// </summary>
    private int FunctionLocals(ScannedText scan, int at, Locals locals, Func<QualifiedName> from)
    {
        var next = FunctionName(scan, at).Name;
        string? own = null;

        if (scan.IsName(next))
        {
            if (Declares(scan, at, 0))
            {
                locals.LocalFunction(scan.Text(next));
            }
            else
            {
                own = scan.Text(next);
            }

            next = scan.Next(next);
        }

        if (_typescript && scan.Is(next, "<"))
        {
            var less = next;
            next = Angle(scan, less, scan.Count);
            Generic(scan, less, next, from, locals);
        }

        if (!scan.Is(next, "(") || scan.Match(next) is not (var close and > 0))
        {
            return 0;
        }

        Signature(scan, next, close, locals);

        // A function expression's own name is its body's to call itself by: const f = function g() { g(); }.
        if (own is not null)
        {
            locals.LocalFunction(own);
        }

        return next;
    }

    /// <summary>
    /// A class the code writes at <paramref name="at"/>, by a name: one a statement declares its scope's, made and called
    /// as a function the scope declares is; one an expression names, the name its own body's alone.
    /// </summary>
    private static void LocalClass(ScannedText scan, int at, Locals locals)
    {
        var name = scan.Next(at);

        if (!scan.IsName(name) || scan.Is(name, "extends") || scan.Is(name, "implements"))
        {
            return;
        }

        if (Declares(scan, at, 0))
        {
            locals.LocalFunction(scan.Text(name));
            return;
        }

        // Its body, past what it extends and implements - a call among them.
        for (var past = scan.Next(name); past < scan.Count && !scan.Is(past, ";"); past = scan.Opens(past) ? scan.Past(past) : scan.Next(past))
        {
            if (scan.Is(past, "{"))
            {
                if (scan.Match(past) is var close and > 0 && close > past)
                {
                    locals.Open(scan, close, function: false);
                    locals.LocalFunction(scan.Text(name));
                }

                return;
            }
        }
    }

    /// <summary>
    /// The parameters of a function the body writes - an arrow's, a function expression's, a method's an object defines -
    /// between the parentheses at <paramref name="open"/> and <paramref name="close"/>: the names they bind its locals, in
    /// a scope of its own that ends where its body does (<see cref="FunctionEnd"/>), and their types and the return type
    /// after them types the body writes (<see cref="Locals.Typed"/>), no values it reads.
    /// </summary>
    private void Signature(ScannedText scan, int open, int close, Locals locals)
    {
        var parameters = ParametersOf(scan, open, close);
        var called = !_here.Contains((scan, open));
        var past = FunctionEnd(scan, close);
        locals.Open(scan, past, function: true, called: called);
        locals.Bind(parameters);

        foreach (var (start, end) in parameters.TypeSpans)
        {
            locals.Type(scan, start, end);
        }

        if (_typescript && scan.Next(close) is var colon && scan.Is(colon, ":"))
        {
            var start = scan.Next(colon);
            locals.Type(scan, start, TypeEnd(scan, start, scan.Count));
        }
    }

    /// <summary>
    /// The type parameters of a generic function the body writes, from the <c>&lt;</c> at <paramref name="less"/> to
    /// <paramref name="past"/>: their names none the repository declares (<see cref="Locals.TypeParameters"/>), the types
    /// their constraints and defaults name referenced from <paramref name="from"/>'s node.
    /// </summary>
    private void Generic(ScannedText scan, int less, int past, Func<QualifiedName> from, Locals locals)
    {
        locals.TypeParameters.UnionWith(TypeParameters(scan, less, past));

        if (scan == _scan)
        {
            TypeReferences(from(), less, past, locals.TypeParameters);
        }
    }

    /// <summary>
    /// What the <c>&lt;</c> at <paramref name="less"/> opens in TypeScript code, where it is no comparison: a generic arrow's
    /// type parameters (<see cref="Generic"/>), a call's type arguments - <c>useState&lt;User | null&gt;(null)</c> - or an
    /// assertion's type, <c>&lt;Shape&gt;value</c>, which no operand stands before, each type it names referenced from
    /// <paramref name="from"/>'s node; answers the index past its <c>&gt;</c>, or 0 where it is a comparison's.
    /// </summary>
    private int TypeWritten(ScannedText scan, int less, int to, Func<QualifiedName> from, Locals locals)
    {
        if (ScanCalls.TypeArgumentsAt(scan, less, _types!) is var listed and > 0)
        {
            if (scan == _scan)
            {
                TypeReferences(from(), less + 1, Math.Min(listed, to) - 1, locals.TypeParameters, _component && Compiled.Contains(scan.Text(scan.Previous(less))) ? Written.Whole : Written.Erased);
            }

            return Math.Min(listed, to);
        }

        if (EndsOperand(scan, scan.Previous(less)))
        {
            return 0;
        }

        var past = Angle(scan, less, to);

        if (past >= to || !scan.Is(past - 1, ">"))
        {
            return 0;
        }

        if (scan.Is(past, "(") && scan.Match(past) is var close and > 0 && IsArrowParameters(scan, close))
        {
            Generic(scan, less, past, from, locals);
            return past;
        }

        if (scan == _scan)
        {
            TypeReferences(from(), less + 1, past - 1, locals.TypeParameters);
        }

        return past;
    }

    /// <summary>An optional call of the name at <paramref name="at"/> - <c>a?.(...)</c> - where one is written; <see langword="null"/> otherwise.</summary>
    private ScannedCall? Optional(ScannedText scan, int at)
    {
        var dot = scan.Next(at);
        var open = scan.Next(dot);

        if (!scan.Is(dot, "?.") || !scan.Is(open, "(") || NoCalls.Contains(scan.Text(at)))
        {
            return null;
        }

        var close = scan.CloseOf(open);
        return new ScannedCall(at, open, close, ScanCalls.CallArity(scan, open, close, _calls));
    }

    /// <summary>Whether <paramref name="call"/> is a method's definition: a body follows its parameters on their line, past a return type.</summary>
    private bool IsDefinition(ScannedText scan, ScannedCall call)
    {
        if (call.Close >= scan.Count)
        {
            return false;
        }

        var after = scan.Next(call.Close);

        if (_typescript && scan.Is(after, ":"))
        {
            after = TypeEnd(scan, scan.Next(after), scan.Count);
        }

        return scan.Is(after, "{") && scan[after].Line == scan[call.Close].EndLine;
    }

    /// <summary>Whether the parenthesis closed at <paramref name="close"/> holds an arrow function's parameters: its arrow follows, past a return type.</summary>
    private bool IsArrowParameters(ScannedText scan, int close)
    {
        var after = scan.Next(close);

        if (_typescript && scan.Is(after, ":"))
        {
            after = TypeEnd(scan, scan.Next(after), scan.Count);
        }

        return scan.Is(after, "=>");
    }

    /// <summary>
    /// The token the scope of the function whose parameters close at <paramref name="close"/> ends at: its body's, past a
    /// return type and an arrow (<see cref="BodyEnd"/>); the token past its parameters where it has no body.
    /// </summary>
    private int FunctionEnd(ScannedText scan, int close)
    {
        var after = scan.Next(close);

        if (_typescript && scan.Is(after, ":"))
        {
            after = TypeEnd(scan, scan.Next(after), scan.Count);
        }

        return scan.Is(after, "=>") ? BodyEnd(scan, scan.Next(after)) : scan.Is(after, "{") ? BodyEnd(scan, after) : close + 1;
    }

    /// <summary>
    /// The token a body that begins at <paramref name="at"/> ends at: the brace that closes a block; where an expression
    /// ends (<see cref="ExpressionEnd"/>) - a statement where <paramref name="statement"/>, which a comma goes on.
    /// </summary>
    private int BodyEnd(ScannedText scan, int at, bool statement = false)
    {
        if (scan.Is(at, "{") && scan.Match(at) is var close and > 0 && close > at)
        {
            return close;
        }

        return ExpressionEnd(scan, at, statement);
    }

    /// <summary>
    /// The token the expression <paramref name="at"/> stands in ends at: the first <c>,</c> or <c>;</c> after it among the
    /// tokens of its own group - no <c>,</c> where <paramref name="statement"/> - or the bracket that closes the group -
    /// <paramref name="at"/> itself where it is a closer; the text's end where neither stands. The ends of each text are
    /// found once, for all its tokens (<see cref="ExpressionEnds"/>).
    /// </summary>
    private int ExpressionEnd(ScannedText scan, int at, bool statement)
    {
        if (at < 0 || at >= scan.Count)
        {
            return scan.Count;
        }

        if (scan.Match(at) is var open and >= 0 && open < at)
        {
            return at;
        }

        if (!_ends.TryGetValue((scan, statement), out var ends))
        {
            _ends[(scan, statement)] = ends = ExpressionEnds(scan, statement);
        }

        return ends[at];
    }

    /// <summary>
    /// For each token of <paramref name="scan"/>, where the expression it stands in ends (<see cref="ExpressionEnd"/>):
    /// read from the text's end back, a closer the end of what its group holds, its opener where the group around goes on.
    /// </summary>
    private static int[] ExpressionEnds(ScannedText scan, bool statement)
    {
        var ends = new int[scan.Count];
        var around = new Stack<int>();
        var end = scan.Count;

        for (var at = scan.Count - 1; at >= 0; at--)
        {
            var match = scan.Match(at);

            if (match >= 0 && match < at)
            {
                ends[at] = end;
                around.Push(end);
                end = at;
                continue;
            }

            if (match > at)
            {
                end = around.Count > 0 ? around.Pop() : scan.Count;
            }

            ends[at] = end;

            if (scan.Is(at, ";") || (!statement && scan.Is(at, ",")))
            {
                end = at;
            }
        }

        return ends;
    }

    /// <summary>
    /// The member the brackets at <paramref name="open"/> and <paramref name="close"/> name by a string - <c>['btn-big']</c>,
    /// a template of no hole - where they hold that string alone (<see cref="NamedBy"/>); <see langword="null"/> where
    /// they hold anything else, or one that names nothing.
    /// </summary>
    private static string? StringMember(ScannedText scan, int open, int close)
    {
        var inside = scan.Next(open);

        return inside < close && scan.Next(inside) == close ? NamedBy(scan, inside) : null;
    }

    /// <summary>
    /// Whether the brackets at <paramref name="open"/> and <paramref name="close"/> hold a number - one written, a value the code
    /// types <c>number</c> or <c>bigint</c> (<paramref name="locals"/>), or a chain of names that ends in a <c>length</c>
    /// (<c>rows[rows.length]</c>) - and nothing more: an element's index, no member's name.
    /// </summary>
    private static bool Numbered(ScannedText scan, int open, int close, Locals locals)
    {
        var inside = scan.Next(open);
        var last = scan.Previous(close);

        if (inside >= close)
        {
            return false;
        }

        if (inside == last)
        {
            return scan[inside].Kind == ScanTokenKind.Number
                || (scan.IsName(inside) && locals.TryGetType(scan.Text(inside), out var type) && type is "number" or "bigint");
        }

        if (!scan.Is(last, "length") || !(scan.Is(scan.Previous(last), ".") || scan.Is(scan.Previous(last), "?.")))
        {
            return false;
        }

        for (var at = inside; at < last; at = scan.Next(at))
        {
            if (!scan.IsName(at) && !scan.Is(at, ".") && !scan.Is(at, "?."))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A member the brackets at <paramref name="open"/> and <paramref name="close"/> name by what they hold: one a string
    /// names alone, called or read as one a dot names is; one the code computes marked dynamic, which may be any member of
    /// what it is of, found by no name a string holds - called or read, a getter run or a method handed on - and, where it
    /// finds a declaration by that name (<see cref="Holding"/>), called or of a module, one that finds declarations as it
    /// runs; called on a value, a call through the value the member holds. A number reaches an element, which no
    /// declaration is (<see cref="Numbered"/>). A type so read is used whole.
    /// </summary>
    private void Element(ScannedText scan, int open, int close, Func<QualifiedName> from, Locals locals)
    {
        var line = scan[open].Line;
        var parenthesis = scan.Next(close);
        var called = scan.Is(parenthesis, "(");

        if (StringMember(scan, open, close) is { } named)
        {
            // styles['btn-big'] reads the member a string names as styles.btn reads its own: qualified by its receiver alike.
            _extract.Reference(
                from(),
                called ? CodeEdgeKinds.Calls : CodeEdgeKinds.Uses,
                named,
                line,
                called ? ScanCalls.CallArity(scan, parenthesis, scan.CloseOf(parenthesis), _calls) : null,
                Receiver(scan, open, locals, out _, out _));
            return;
        }

        if (Holding(scan, open, locals) is not var (name, module))
        {
            if (!Numbered(scan, open, close, locals))
            {
                _extract.Dynamic(
                    line,
                    called ? "a call through a computed member" : "a value's member read by a name the code computes",
                    called ? FunctionValue : ComputedRead);
            }

            return;
        }

        _extract.Dynamic(line, $"a member of {name} by a name the code computes", called || module ? ComputedMember : ComputedRead);

        if (!module && name is not ("this" or "super") && !Globals.Contains(name))
        {
            var (type, qualifier) = Callee(name);
            _extract.Reference(from(), CodeEdgeKinds.Uses, type, line, qualifier: qualifier);
        }
    }

    /// <summary>
    /// The name before the bracket at <paramref name="open"/> where its members are declarations, which a name finds as the
    /// code runs - <c>this</c> and <c>super</c>, whose are their type's; the global object, whose are every script's; a
    /// type; a module's namespace, which the answer says it is - and no value whose members only hold what they were given;
    /// <see langword="null"/> where it is such a value, or no name alone.
    /// </summary>
    private (string Name, bool Module)? Holding(ScannedText scan, int open, Locals locals)
    {
        var at = scan.Previous(open);
        at = Unasserted(scan, scan.Is(at, "?.") ? scan.Previous(at) : at);

        if (!scan.IsName(at) || IsMember(scan, scan.Previous(at)))
        {
            return null;
        }

        var name = scan.Text(at);

        if (name is "this" or "super")
        {
            return (name, false);
        }

        if (locals.Binds(name) || (Builtins.Contains(name) && !Globals.Contains(name)))
        {
            return null;
        }

        // A style sheet's names and data's are values to the code that reads them, as an object's are.
        if (_bindings.TryGetValue(name, out var binding) && binding is { Prefixed: true, Export: null })
        {
            return ExportsNothing(binding.Specifier) ? null : (name, true);
        }

        return !IsValue(name) || (Globals.Contains(name) && !_bindings.ContainsKey(name) && TopKeys(name).Count == 0) ? (name, false) : null;
    }

    /// <summary>
    /// Whether an operand ends at <paramref name="at"/>, so a <c>[</c> after it is a member's: a name but a keyword an expression
    /// or a pattern begins after (<c>const [a, b] = pair</c>, <c>export default [1]</c>), a literal, a group's closer.
    /// </summary>
    internal static bool EndsOperand(ScannedText scan, int at)
        => at >= 0 && at < scan.Count
            && ((scan[at].Kind == ScanTokenKind.Name && !(scan.Text(at) is "return" or "typeof" or "in" or "of" or "new" or "delete" or "void" or "throw" or "case" or "yield" or "await" or "else"
                    or "const" or "let" or "var" or "instanceof" or "export" or "default"))
                || scan[at].Kind == ScanTokenKind.Text
                || scan.Is(at, ")") || scan.Is(at, "]") || scan.Is(at, "?."));

    /// <summary>
    /// A local the body declares at <paramref name="at"/>, where it declares one after <c>const</c>, <c>let</c> or
    /// <c>var</c>, and each later declarator of its declaration - <c>const a = 1, b = 2</c>, a pattern among them.
    /// </summary>
    private void Local(ScannedText scan, int at, int to, Locals locals)
    {
        var previous = scan.Previous(at);

        if (!(scan.Is(previous, "const") || scan.Is(previous, "let") || scan.Is(previous, "var")) || IsMember(scan, scan.Previous(previous)))
        {
            return;
        }

        // A var is its function's, a let and a const their block's.
        var ofFunction = scan.Is(previous, "var");

        if (scan.IsName(at))
        {
            Declared(scan, at, to, locals, ofFunction);
        }
        else
        {
            foreach (var bound in PatternNames(scan, at))
            {
                locals.Value(bound, null, ofFunction);
            }
        }

        foreach (var later in ScanCalls.LaterDeclarators(scan, at, Math.Min(to, scan.Count), lineEnds: true, other => IsDeclaring(scan, other)))
        {
            var after = scan.Next(later);

            if (scan.Opens(later))
            {
                foreach (var bound in PatternNames(scan, later))
                {
                    locals.Value(bound, null, ofFunction);
                }
            }
            else if (scan.IsName(later) && !Reserved.Contains(scan.Text(later))
                && (scan.Is(after, "=") || scan.Is(after, ",") || scan.Is(after, ":") || scan.EndsStatement(after) || after >= Math.Min(to, scan.Count) || scan[after].Line > scan[later].EndLine
                    || scan.Is(after, ")") || scan.Is(after, "}")))
            {
                Declared(scan, later, to, locals, ofFunction);
            }
        }
    }

    /// <summary>
    /// The local a declarator declares at <paramref name="at"/> - its function's where <paramref name="ofFunction"/>, as a
    /// <c>var</c> is, its block's otherwise: of the type its annotation names - the annotation a type the body writes
    /// (<see cref="Locals.Typed"/>), which the code read skips - or its value makes; a local function where a function or
    /// an arrow is its value.
    /// </summary>
    private void Declared(ScannedText scan, int at, int to, Locals locals, bool ofFunction)
    {
        var word = scan.Text(at);
        var next = scan.Next(at);

        if (_typescript && scan.Is(next, ":"))
        {
            var typeEnd = TypeEnd(scan, scan.Next(next), to);
            locals.Value(word, TypeKey(scan, scan.Next(next), typeEnd), ofFunction);
            locals.Type(scan, scan.Next(next), typeEnd);

            if (IsFunctionType(scan, scan.Next(next), typeEnd))
            {
                locals.FunctionValue(word, ofFunction);
            }

            return;
        }

        if (scan.Is(next, "="))
        {
            var value = scan.Next(next);

            if (scan == _scan && FunctionAt(value, Math.Min(to, scan.Count)) is not null)
            {
                locals.LocalFunction(word, ofFunction);
                return;
            }

            locals.Value(word, Made(scan, value, Math.Min(to, scan.Count)), ofFunction);
            return;
        }

        locals.Value(word, null, ofFunction);
    }

    /// <summary>The words TypeScript writes as types of their own where they stand bare: not names a member reads.</summary>
    private static readonly HashSet<string> BareTypeWords = new(StringComparer.Ordinal)
    {
        "string", "number", "boolean", "any", "unknown", "never", "void", "object", "symbol", "bigint", "readonly", "keyof",
    };

    /// <summary>
    /// A member read or written without a call of it - <c>x.y</c>, <c>x?.y</c> - or a bare name the code reads, the first
    /// of a receiver's chain among them: a use of the member by its name, qualified by what its receiver is where the file
    /// says. A local, a parameter, a function value and a word of the language are its own or none, and no use, and so is
    /// a name a member or an element is reached through that is no value (<see cref="IsValue"/>), and a label a
    /// <c>break</c> or a <c>continue</c> names; a name an object literal, a label or an annotation writes before a colon
    /// is a key, not a read, where one a case or a conditional writes there is.
    /// </summary>
    private void Used(ScannedText scan, int at, bool member, Func<QualifiedName> key, Locals locals, string word, int line)
    {
        var previous = scan.Previous(at);
        var next = scan.Next(at);

        if (member)
        {
            // Kept for the member after it, whose chain goes on from this one's (Receiver).
            var qualifier = Receiver(scan, previous, locals, out _, out var anyLocal);
            _chains[(scan, at)] = new ChainLink(_extract.Reference(key(), CodeEdgeKinds.Uses, word, line, qualifier: qualifier), qualifier, anyLocal);

            // this.x = ...: a member the body assigns, which its type may declare nowhere else (ThisFields).
            if (qualifier is { Kind: CodeQualifierKinds.This, Name: null } && scan.Is(next, "=") && scan == _scan)
            {
                _assigned.Add((key(), word, FirstOfChain(scan, at), next));
            }

            return;
        }

        if ((scan.Is(next, ":") && !scan.Is(previous, "case") && !ScanCalls.IsConditionalColon(scan, next))
            || ((IsMember(scan, next) || scan.Is(next, "[")) && !IsValue(word))
            || ScanCalls.NamesLabel(scan, at)
            || BareTypeWords.Contains(word)
            || locals.Binds(word) || NoCalls.Contains(word))
        {
            return;
        }

        var (name, qualified) = Callee(word);
        _extract.Reference(key(), CodeEdgeKinds.Uses, name, line, qualifier: qualified);
    }

    /// <summary>
    /// Whether the name <paramref name="name"/>, written where a member or an element is reached through it, is a value the
    /// code reads, by what the file says of it whatever its case: a variable or a constant its top declares, a function it
    /// declares, a name an import binds - but a namespace's, and one a type-only import binds; no type, enum or namespace
    /// the file declares, and none the language builds in. A name the file says nothing of is a value where it is not
    /// written as a type's name is, capitalized.
    /// </summary>
    private bool IsValue(string name)
    {
        if (_values.Contains(name))
        {
            return true;
        }

        if (_bindings.TryGetValue(name, out var binding))
        {
            return !binding.Type && binding is not { Prefixed: true, Export: null };
        }

        if (TopKeys(name) is { Count: > 0 } keys)
        {
            return keys.All(key => _extract.Node(key).Kind == CodeNodeKinds.Member);
        }

        return !Builtins.Contains(name) && !IsTypeName(name);
    }

    /// <summary>
    /// A call of <paramref name="word"/> on what stands before the <c>.</c> or <c>?.</c> at <paramref name="dot"/>: a
    /// reference qualified by that receiver - none of an arity where <paramref name="call"/> is a tagged template's; one
    /// through a function value's <c>call</c> or <c>apply</c>, <c>Reflect</c>'s, or a field of a function type marked
    /// dynamic, and not linked.
    /// </summary>
    private void MemberCall(ScannedText scan, int dot, ScannedCall? call, QualifiedName key, Locals locals, string word, int line, string? owner)
    {
        var before = scan.Previous(dot);

        if (word is "apply" or "construct" && scan.Is(before, "Reflect") && !IsMember(scan, scan.Previous(before)))
        {
            _extract.Dynamic(line, $"a call through Reflect.{word}", FunctionValue);
            return;
        }

        var receiver = Receiver(scan, dot, locals, out var anyValue, out _);

        // A function value's call or apply - f.call(this, x) - and not a method of that name a type the file says has.
        if (word is "call" or "apply" && IsValueReceiver(receiver) && anyValue is null)
        {
            _extract.Dynamic(line, $"a call through a function value's {word}", FunctionValue);
            return;
        }

        if (anyValue is not null)
        {
            _extract.Dynamic(line, $"a call on the any value {anyValue}", AnyValue);
        }

        if (receiver is { Kind: CodeQualifierKinds.This, Name: null } && owner is not null && _functionFields.TryGetValue(owner, out var fields) && fields.Contains(word))
        {
            _extract.Dynamic(line, $"a call through the function value {word}", FunctionValue);
            return;
        }

        _extract.Reference(key, CodeEdgeKinds.Calls, word, line, call?.Arity, receiver);
    }

    /// <summary>
    /// What a call on the receiver before the token at <paramref name="dot"/> is qualified by: <c>this</c>, <c>super</c>, the
    /// type a local is declared with or made of, an import's prefix, a type's name, a value by its name, or a type a
    /// <c>new</c> makes - <paramref name="anyValue"/> the local's name where it is typed <c>any</c>, and
    /// <paramref name="anyLocal"/> that name where the chain begins at that local, which every later member of the chain is
    /// on too. A chain of two names or more is written as links (<see cref="ExtractQualifier.Link"/>): where the name before
    /// the dot is a member whose use was made, the qualifier follows from that use's, the link to it - one step, whatever
    /// the chain's length - and its names are the chain's as <see cref="FileExtract.Written"/> reads them.
    /// </summary>
    private ExtractQualifier Receiver(ScannedText scan, int dot, Locals locals, out string? anyValue, out string? anyLocal)
    {
        var last = Unasserted(scan, scan.Previous(dot));

        if (scan.IsName(last) && IsMember(scan, scan.Previous(last)) && _chains.TryGetValue((scan, last), out var link))
        {
            anyValue = anyLocal = link.AnyLocal;
            return Continued(link, scan.Text(last));
        }

        anyLocal = null;
        var qualifier = Walked(scan, dot, locals, out anyValue);

        // A chain that begins at a local typed any is a call on that local, however far it goes on.
        if (anyValue is not null && qualifier.Kind == CodeQualifierKinds.Value && scan.IsName(last))
        {
            anyLocal = anyValue;
        }

        return qualifier;
    }

    /// <summary>
    /// What the member after the name <paramref name="name"/> - itself a member, read through <paramref name="link"/> - is
    /// qualified by: what <see cref="ChainQualifier"/> makes of the chain one name longer, from what qualified that name.
    /// A member of <c>this</c> is a value of this by its name, read on the type the code is in and never as a name written
    /// alone; a chain of names - this's, a value's, a type's, an import prefix's - goes on as a link to that name's use; one
    /// of no name the file says - <c>super</c>'s, a local's, a call's result's - stays one.
    /// </summary>
    private static ExtractQualifier Continued(ChainLink link, string name)
        => link.Qualifier switch
        {
            { Kind: CodeQualifierKinds.This, Name: null } => new ExtractQualifier(CodeQualifierKinds.This, name),
            { Kind: CodeQualifierKinds.This } => new ExtractQualifier(CodeQualifierKinds.Value) { Link = link.Reference },
            { Kind: CodeQualifierKinds.Prefix } => new ExtractQualifier(CodeQualifierKinds.Named) { Link = link.Reference },
            { Kind: CodeQualifierKinds.Named or CodeQualifierKinds.Value, WritesNames: true } named
                => new ExtractQualifier(named.Kind) { Link = link.Reference },
            _ => new ExtractQualifier(CodeQualifierKinds.Value),
        };

    /// <summary>Whether <paramref name="receiver"/> is a value's - one of no type the file says, or one <c>this</c> holds by its names - and not a type's, an import's or <c>this</c> itself.</summary>
    private static bool IsValueReceiver(ExtractQualifier receiver) => receiver is { Kind: CodeQualifierKinds.Value } or { Kind: CodeQualifierKinds.This, Name: not null };

    /// <summary>
    /// What the receiver before <paramref name="dot"/> is qualified by, read from its names back to its first: where no
    /// use of the name before the dot was made to follow (<see cref="Receiver"/>) - a receiver's first name, a member read
    /// in no run of code.
    /// </summary>
    private ExtractQualifier Walked(ScannedText scan, int dot, Locals locals, out string? anyValue)
    {
        anyValue = null;
        var names = new List<string>();
        var at = Unasserted(scan, scan.Previous(dot));
        var first = -1;

        while (scan.IsName(at))
        {
            names.Add(scan.Text(at));
            first = at;
            var before = scan.Previous(at);

            if (!IsMember(scan, before))
            {
                break;
            }

            at = Unasserted(scan, scan.Previous(before));
        }

        // Read from its end, last first.
        names.Reverse();

        if (names.Count == 0)
        {
            var close = Unasserted(scan, scan.Previous(dot));

            if (scan.Is(close, ")") && scan.Match(close) is var cast and >= 0 && CastToAny(scan, cast, close))
            {
                anyValue = scan.Spelled(scan.Next(cast), close);
                return new ExtractQualifier(CodeQualifierKinds.Value);
            }

            return scan.Is(close, ")") && scan.Match(close) is var open and >= 0 && Made(scan, open) is { } made
                ? new ExtractQualifier(CodeQualifierKinds.Type, made)
                : new ExtractQualifier(CodeQualifierKinds.Value);
        }

        // A chain that is a member of something more - a call's result, an element's - is a value of no type the file says.
        if (IsMember(scan, scan.Previous(first)))
        {
            return new ExtractQualifier(CodeQualifierKinds.Value);
        }

        return ChainQualifier(names, locals, out anyValue);
    }

    /// <summary>
    /// A member's use a body made, kept for the member after it (<see cref="Receiver"/>): the reference's place among the
    /// file's, its qualifier, and the local typed <c>any</c> the chain begins at, where one does.
    /// </summary>
    /// <param name="Reference">The use's place among the file's references, which the next member's qualifier links to.</param>
    /// <param name="Qualifier">What qualifies the use.</param>
    /// <param name="AnyLocal">The local typed <c>any</c> the chain begins at; none where it begins at no such local.</param>
    private readonly record struct ChainLink(int Reference, ExtractQualifier Qualifier, string? AnyLocal);

    /// <summary>Whether the parentheses at <paramref name="open"/> and <paramref name="close"/> cast what they hold to <c>any</c>: <c>(x as any)</c>, <c>(&lt;any&gt;x)</c>.</summary>
    private static bool CastToAny(ScannedText scan, int open, int close)
        => (scan.Is(scan.Previous(close), "any") && scan.Is(scan.Previous(scan.Previous(close)), "as"))
            || (scan.Is(scan.Next(open), "<") && scan.Is(scan.Next(scan.Next(open)), "any") && scan.Is(scan.Next(scan.Next(scan.Next(open))), ">"));

    /// <summary>What the chain of names <paramref name="names"/> a member is written after qualifies it by (<see cref="Receiver"/>).</summary>
    private ExtractQualifier ChainQualifier(List<string> names, Locals? locals, out string? anyValue)
    {
        anyValue = null;

        if (names[0] == "this")
        {
            return names.Count == 1 ? new ExtractQualifier(CodeQualifierKinds.This) : new ExtractQualifier(CodeQualifierKinds.This, string.Join('.', names.Skip(1)));
        }

        if (names[0] == "super")
        {
            return names.Count == 1 ? new ExtractQualifier(CodeQualifierKinds.Base) : new ExtractQualifier(CodeQualifierKinds.Value);
        }

        if (locals is not null && locals.TryGetType(names[0], out var declared))
        {
            if (declared == "any")
            {
                anyValue = names[0];
                return new ExtractQualifier(CodeQualifierKinds.Value);
            }

            return names.Count == 1 && declared is not null ? new ExtractQualifier(CodeQualifierKinds.Type, declared) : new ExtractQualifier(CodeQualifierKinds.Value);
        }

        var expanded = Expanded(names);

        if (_bindings.TryGetValue(names[0], out var binding) && binding.Prefixed)
        {
            return expanded.Count == 1 ? new ExtractQualifier(CodeQualifierKinds.Prefix, names[0]) : new ExtractQualifier(CodeQualifierKinds.Named, string.Join('.', expanded));
        }

        return IsTypeName(names[0]) ? new ExtractQualifier(CodeQualifierKinds.Named, string.Join('.', expanded)) : new ExtractQualifier(CodeQualifierKinds.Value, string.Join('.', expanded));
    }

    /// <summary>
    /// <paramref name="names"/>, a chain written in the file, as the linker reads it: one that begins with a name a default
    /// or a renamed import binds has the name the imported file exports it by after that name, the import's prefix.
    /// </summary>
    private List<string> Expanded(IReadOnlyList<string> names)
        => _bindings.TryGetValue(names[0], out var binding) && binding is { Prefixed: true, Export: { } export } ? [names[0], export, .. names.Skip(1)] : [.. names];

    /// <summary>
    /// <paramref name="names"/>, a chain the file calls, makes with <c>new</c>, builds on or writes the prototype of, as the linker
    /// reads what it stands for: as <see cref="Expanded"/> reads it, and a name alone that a namespace's binding binds - a
    /// <c>require</c>'s, <c>var Cart = require('./cart')</c> - with that module's <c>default</c> after it, its whole export, which a
    /// call of it calls. The one reading of what a chain called or made is, which a call (<see cref="Callee"/>), a <c>new</c>, a base
    /// (<see cref="Mention"/>, <see cref="Made(ScannedText, int)"/>) and a prototype's type (<see cref="Prototyped"/>) share.
    /// </summary>
    private List<string> Called(IReadOnlyList<string> names)
        => names.Count == 1 && _bindings.TryGetValue(names[0], out var binding) && binding is { Prefixed: true, Export: null } ? [names[0], "default"] : Expanded(names);

    /// <summary>What a call of <paramref name="word"/> written alone names, and what qualifies it: the export a default, renamed or namespace import binds, by its prefix (<see cref="Called"/>); itself otherwise.</summary>
    private (string Name, ExtractQualifier? Qualifier) Callee(string word)
        => Called([word]) is [var prefix, var export] ? (export, new ExtractQualifier(CodeQualifierKinds.Prefix, prefix)) : (word, null);

    /// <summary>
    /// The rules each JSX attribute's string of the markup <paramref name="token"/> names, by the one rule of markup's class and id
    /// (<see cref="MarkupDialect.Selected"/>, JSX's: a <c>className</c> or <c>class</c> a use of each class of its list, an
    /// <c>id</c> a use of the id), each looked for among rules alone; the attribute's name the whole one its lexer read before the
    /// string (<see cref="ScannedText.MarkupStrings"/>), so <c>data-id</c> is no <c>id</c>. A value a hole writes, or an attribute of
    /// another name, none.
    /// </summary>
    private void Selects(ScannedText scan, ScanToken token, Func<QualifiedName> from)
    {
        foreach (var (name, value, _, _, line) in scan.MarkupStrings(token))
        {
            foreach (var selector in MarkupDialect.Jsx.Selected(name, value))
            {
                _extract.Reference(from(), CodeEdgeKinds.Uses, selector, line, qualifier: MarkupDialect.Selector);
            }
        }
    }

    /// <summary>
    /// A JSX element's tag named <paramref name="tag"/>, on <paramref name="line"/>: a component - a capitalized name, or a
    /// member's chain - a call of it from <paramref name="from"/>'s node; one a local holds marked dynamic; an element of
    /// markup's own, none.
    /// </summary>
    private void Component(string tag, int line, Func<QualifiedName> from, Locals locals)
    {
        var names = tag.Split('.');

        if (names.Any(name => name.Length == 0 || !name.All(ScanLexing.IsNamePart)) || (names.Length == 1 && !char.IsUpper(names[0][0])))
        {
            return;
        }

        if (names.Length == 1 && locals.IsLocalFunction(names[0]))
        {
            return;
        }

        if (locals.HoldsValue(names[0]) || locals.IsFunctionValue(names[0]))
        {
            _extract.Dynamic(line, $"a component held by the value {names[0]}", FunctionValue);
            return;
        }

        if (names.Length == 1)
        {
            var (name, qualifier) = Callee(names[0]);
            _extract.Reference(from(), CodeEdgeKinds.Calls, name, line, qualifier: qualifier);
            return;
        }

        _extract.Reference(from(), CodeEdgeKinds.Calls, names[^1], line, qualifier: ChainQualifier([.. names[..^1]], locals, out _));
    }

    /// <summary>
    /// A <c>new</c> at <paramref name="at"/> before a type's name: an <c>instantiates</c> reference to it - <c>new Function</c>
    /// marked dynamic; answers where the reading goes on - at its arguments - or 0 where what follows is no name.
    /// </summary>
    private int Instantiated(ScannedText scan, int at, Func<QualifiedName> from, Locals locals)
    {
        var (names, past) = ChainAt(scan, scan.Next(at), scan.Count);

        if (names.Count == 0 || (NoCalls.Contains(scan.Text(names[0])) && !scan.Is(names[0], "this")))
        {
            return 0;
        }

        var written = names.Select(index => scan.Text(index)).ToList();

        // new this.X(), and a function the body declares: none of the repository's.
        if (written[0] == "this" || (written.Count == 1 && locals.IsLocalFunction(written[0])))
        {
            return past;
        }

        if (written is ["Function"])
        {
            _extract.Dynamic(scan[at].Line, "a function made by new Function", ComputedCode);
            return past;
        }

        // Map, Date, Error and the rest of the language's own: no type the repository declares.
        if (written.Count > 1 || !Builtins.Contains(written[0]))
        {
            Mention(from(), CodeEdgeKinds.Instantiates, string.Join('.', written), scan[names[0]].Line);
        }

        if (_types is not null && scan.Is(past, "<") && ScanCalls.TypeArgumentsEnd(scan, past, _types) is var arguments and > 0)
        {
            if (scan == _scan)
            {
                TypeReferences(from(), past + 1, arguments - 1);
            }

            past = arguments;
        }

        return Math.Max(past, at + 1);
    }

    /// <summary>
    /// The type a <c>new</c> makes whose arguments the parenthesis at <paramref name="open"/> opens, where one does - its
    /// name, an import's prefix before it - as the linker reads it; <see langword="null"/> where no <c>new</c> stands before.
    /// </summary>
    private string? Made(ScannedText scan, int open)
    {
        var at = scan.Previous(open);

        if (_types is not null && scan.Is(at, ">") && ScanCalls.TypeArgumentsStart(scan, at, _types) is var less and >= 0)
        {
            at = scan.Previous(less);
        }

        if (!scan.IsName(at))
        {
            return null;
        }

        var first = FirstOfChain(scan, at);

        if (!scan.Is(scan.Previous(first), "new"))
        {
            return null;
        }

        var written = ChainAt(scan, first, scan.Next(at)).Names.Select(index => scan.Text(index)).ToList();
        return written[0] is "this" or "Function" ? null : string.Join('.', Called(written));
    }

    /// <summary>The type the value from <paramref name="at"/> to <paramref name="end"/> makes, where it is a <c>new</c> of one and nothing more; <see langword="null"/> otherwise.</summary>
    private string? Made(ScannedText scan, int at, int end)
    {
        if (!scan.Is(at, "new"))
        {
            return null;
        }

        var (names, past) = ChainAt(scan, scan.Next(at), end);

        if (names.Count == 0)
        {
            return null;
        }

        if (_types is not null && scan.Is(past, "<") && ScanCalls.TypeArgumentsEnd(scan, past, _types) is var arguments and > 0)
        {
            past = arguments;
        }

        if (scan.Is(past, "("))
        {
            past = scan.Past(past);
        }

        if (!(past >= end || past >= scan.Count || scan.Is(past, ";") || scan.Is(past, ",") || scan[past].Line > scan[scan.Previous(past)].EndLine))
        {
            return null;
        }

        var written = names.Select(index => scan.Text(index)).ToList();
        return written[0] is "this" or "Function" ? null : string.Join('.', Called(written));
    }

    // ---- Modules a call names ----

    /// <summary>The module <paramref name="name"/> is bound to, by an import of the file or by what one of its functions loads (<see cref="_inner"/>); none where it is bound to none.</summary>
    private JsBound? ModuleOf(string name)
        => _bindings.TryGetValue(name, out var binding) ? JsBound.Of(binding.Specifier, binding.Export) : InnerOf(name);

    /// <summary>The module a local named <paramref name="name"/> is bound to by what a function loads (<see cref="_inner"/>); none where it is bound to none.</summary>
    private JsBound? InnerOf(string name) => _inner.TryGetValue(name, out var inner) ? inner : null;

    /// <summary>
    /// What the file's names say before its code is read, in one pass over its tokens: each local a function binds to a
    /// module it loads (<see cref="_inner"/>); whether <c>__dirname</c> and <c>__filename</c> are the file's own
    /// (<see cref="_elsewhere"/>) - one the file declares is, only where the value it is given comes to exactly the file's
    /// directory, or the file, as its paths are worked out (<see cref="ScanPaths.ValueOf"/>), each declaration in turn, so
    /// one may be made of another declared before it; and the test frameworks whose names it reads members of
    /// (<see cref="_signs"/>), where all it does with a name is that, for one it declares, is given or hands on may be
    /// anything.
    /// </summary>
    private void Names()
    {
        // Each declared, with the first and the last token of the value it is given; -1 where it is given none the file says.
        var declared = new List<(string Name, int First, int Last)>();
        var read = new HashSet<string>(StringComparer.Ordinal);
        var other = new HashSet<string>(StringComparer.Ordinal);

        for (var at = 0; at < _scan.Count; at++)
        {
            if (!_scan.IsName(at) || IsMember(_scan, _scan.Previous(at)))
            {
                continue;
            }

            var word = _scan.Text(at);
            var next = _scan.Next(at);
            var member = IsMember(_scan, next) && _scan.IsName(_scan.Next(next)) ? _scan.Next(next) : -1;

            switch (word)
            {
                case "require" or "import" when _scan.Is(next, "("):
                    if (WholeSpecifier(_scan, next) is { } specifier)
                    {
                        Keep(at, _scan.CloseOf(next), specifier);
                    }

                    break;

                // if (import.meta.vitest) { const { it, expect } = import.meta.vitest; ... }: tests written beside what they test.
                case "import" when _scan.Is(member, "meta"):
                    if (_scan.Is(_scan.Next(member), ".") && _scan.Next(_scan.Next(member)) is var vitest && _scan.Is(vitest, "vitest"))
                    {
                        Keep(at, vitest, "vitest");
                    }

                    break;

                // const __dirname = ..., or with a type of one name written before its '=': the value is from past that to
                // the statement's end, its ';' left out.
                case "__dirname" or "__filename" when IsDeclaring(_scan, _scan.Previous(at)):
                {
                    var equals = _scan.Is(next, ":") && _scan.IsName(_scan.Next(next)) ? _scan.Next(_scan.Next(next)) : next;
                    var last = _scan.Previous(StatementEnd(at, _scan.Count));

                    last = _scan.Is(last, ";") ? _scan.Previous(last) : last;
                    declared.Add(_scan.Is(equals, "=") && last > equals ? (word, _scan.Next(equals), last) : (word, -1, -1));
                    break;
                }

                case "test" when member >= 0 && JsTests.IsPlaywrights(_scan.Text(member)) && (ModuleOf(word) is not { } bound || JsTests.Framework(bound.Module) is null):
                    _signs.Add(CodeTestFrameworks.Playwright);
                    break;

                default:
                    if (JsTests.Giving(word) is not null && !_bindings.ContainsKey(word))
                    {
                        (member >= 0 ? read : other).Add(word);
                    }

                    break;
            }
        }

        foreach (var (name, first, last) in declared)
        {
            var value = first < 0 ? null : _paths.ValueOf(_scan, first, last, _text.Interpolations);
            var names = value is not null && value.StartsWith(PathText.Here, StringComparison.Ordinal) ? CodeGraphIds.Clean(value[PathText.Here.Length..]) : null;

            if (names != (name == "__dirname" ? "." : CodeGraphIds.FileName(_path)))
            {
                _elsewhere.Add(name);
            }
        }

        _signs.UnionWith(JsTests.SignsOf(_path));
        _signs.UnionWith(read.Except(other).SelectMany(name => JsTests.Giving(name) ?? []));

        void Keep(int first, int last, string module)
        {
            foreach (var (local, taken) in Takes(_scan, first, last))
            {
                if (local is not null && !_bindings.ContainsKey(local))
                {
                    _inner.TryAdd(local, JsBound.Of(module, taken));
                }
            }
        }
    }

    /// <summary>Whether the token at <paramref name="at"/> declares the variable after it: <c>const</c>, <c>let</c>, <c>var</c>.</summary>
    private static bool IsDeclaring(ScannedText scan, int at) => scan.IsName(at) && DeclaringWords.Contains(scan.Text(at));

    /// <summary>
    /// What the code takes of the module the tokens from <paramref name="first"/> to <paramref name="last"/> answer -
    /// <c>require('./x')</c>, <c>await import('./x')</c>, <c>jest.requireActual('./x')</c> - each by the name the module
    /// exports it by, none for the module itself, with the local it is bound to where it is bound to one: the member read
    /// of it; each name of the pattern it is declared by or given to, or that the function <c>then</c> is given takes; the
    /// module itself where it is bound to one name, called or handed on; nothing where it is a statement of its own, which
    /// loads the module for what that does.
    /// </summary>
    private static List<(string? Local, string? Taken)> Takes(ScannedText scan, int first, int last)
    {
        var past = scan.Next(last);

        // (await import('./x')).run()
        while (scan.Previous(first) is var around and >= 0)
        {
            if (scan.Is(around, "(") && scan.Match(around) == past && !EndsOperand(scan, scan.Previous(around)))
            {
                past = scan.Next(past);
            }
            else if (!scan.Is(around, "await"))
            {
                break;
            }

            first = around;
        }

        var before = scan.Previous(first);
        var target = scan.Is(before, "=") ? scan.Previous(before) : -1;

        // const { run }: Runner = await import('./run')
        if (scan.IsName(target) && scan.Previous(FirstOfChain(scan, target)) is var colon && scan.Is(colon, ":")
            && scan.Previous(colon) is var typed && IsDeclaring(scan, scan.Previous(scan.Is(typed, "}") ? scan.Match(typed) : typed)))
        {
            target = typed;
        }

        var local = scan.IsName(target) && !IsMember(scan, scan.Previous(target)) ? scan.Text(target) : null;

        if (IsMember(scan, past) && scan.Next(past) is var member && scan.IsName(member))
        {
            var name = scan.Text(member);

            if (name is not ("then" or "catch" or "finally"))
            {
                return [(local, name)];
            }

            var given = scan.Next(scan.Next(member));
            given = scan.Is(given, "async") ? scan.Next(given) : given;

            // import('./x').then(({ run }) => run())
            return name == "then" && scan.Is(given, "(") && scan.Is(scan.Next(given), "{") ? TakenBy(scan, scan.Next(given)) : [(null, null)];
        }

        if (!scan.Is(past, "(") && !scan.Is(past, "[") && !IsTemplate(scan, past))
        {
            if (scan.Is(target, "}") && scan.Match(target) is var open and >= 0)
            {
                return TakenBy(scan, open);
            }

            if (local is not null)
            {
                return [(local, null)];
            }

            var begins = before < 0 || scan.Is(before, ";") || scan.Is(before, "{") || scan.Is(before, "}") || scan.Is(before, ")")
                || (EndsOperand(scan, before) && scan[before].EndLine < scan[first].Line);

            if (begins && (past >= scan.Count || scan.Is(past, ";") || scan.Is(past, "}") || scan[past].Line > scan[scan.Previous(past)].EndLine))
            {
                return [];
            }
        }

        return [(null, null)];
    }

    /// <summary>
    /// What the pattern the brace at <paramref name="open"/> opens takes of a module (<see cref="Takes"/>): each of its
    /// keys, with the local it binds where it binds one name to it, and the module itself where it takes the rest of it.
    /// </summary>
    private static List<(string? Local, string? Taken)> TakenBy(ScannedText scan, int open)
    {
        var taken = new List<(string? Local, string? Taken)>();

        foreach (var (start, end) in ScanCalls.Split(scan, open + 1, scan.Bounds(open, scan.Count).Inner, null))
        {
            if (scan.Is(start, "..."))
            {
                taken.Add((null, null));
            }
            else if ((scan.IsName(start) ? scan.Text(start) : NamedBy(scan, start)) is { } key)
            {
                var colon = scan.Next(start);
                var value = scan.Next(colon);
                taken.Add((!scan.Is(colon, ":") ? key : value < end && scan.IsName(value) ? scan.Text(value) : null, key));
            }
        }

        return taken;
    }

    /// <summary>
    /// The module <paramref name="specifier"/> names, which the code from <paramref name="first"/> to
    /// <paramref name="last"/> loads: imported, with no name of the file bound to it, and what the code takes of it there
    /// (<see cref="Takes"/>) used by <paramref name="from"/>'s node - the whole of it what it exports by default, as a
    /// component loaded as it is needed is - through an import by a prefix no name of the code is: the specifier, quoted.
    /// </summary>
    private void Loaded(ScannedText scan, int first, int last, string specifier, int line, Func<QualifiedName> from)
    {
        if (_required.Add(specifier))
        {
            Run(specifier, line, null, [], export: false);
        }

        // What names no file of the tree, by a mapping or by its form, gives the code nothing of it.
        if (!Mapped(specifier) && SpecifierForm(specifier) is null)
        {
            return;
        }

        var prefix = $"'{specifier}'";

        foreach (var name in Takes(scan, first, last).Select(taken => taken.Taken ?? "default").Distinct(StringComparer.Ordinal))
        {
            if (_taken.Add(specifier))
            {
                Run(specifier, line, prefix, null, export: false);
            }

            _extract.Reference(from(), CodeEdgeKinds.Uses, name, line, qualifier: new ExtractQualifier(CodeQualifierKinds.Prefix, prefix));
        }
    }

    /// <summary>
    /// What the call <paramref name="call"/> of the name at <paramref name="at"/> loads or reads by what it is given,
    /// besides what it calls: the module a runner's mock, a resolve or a mock's own module names; the mock kept beside
    /// that module, which stands in its place; the snapshots a test's assertion compares with, where its framework keeps
    /// them by default (<see cref="JsTests.Snapshots"/>); and the directory it lists, where no string names that -
    /// <c>readdirSync(__dirname)</c> - for one a string names is read with the string (<see cref="ScanPaths"/>).
    /// </summary>
    private void Given(ScannedText scan, int at, ScannedCall call, bool member, QualifiedName? key, Func<QualifiedName> from, Locals locals)
    {
        var word = scan.Text(at);
        var line = scan[at].Line;
        var receiver = member ? scan.Previous(scan.Previous(at)) : -1;
        var on = scan.IsName(receiver) ? scan.Text(receiver) : null;

        if (member && JsTests.NamesModule(on, word) && WholeSpecifier(scan, call.Open) is { } specifier)
        {
            Loaded(scan, FirstOfChain(scan, at), call.Close, specifier, line, from);

            // jest.mock('./x') alone: the mock written beside the module, in __mocks__, where there is one.
            if (word is "mock" or "doMock" or "requireMock" or "importMock" && scan.Next(scan.Next(call.Open)) >= call.Close && SpecifierForm(specifier) == CodeImportForms.Relative)
            {
                var name = CodeGraphIds.FileName(specifier);
                var stem = name.LastIndexOf('.') is var dot and > 0 && NodePaths.ScriptExtensions.Contains(name[dot..]) ? name[..dot] : name;

                if (PathText.Of(PathText.Join(PathText.Here, $"{specifier[..^name.Length]}__mocks__"), line, key, $"{stem}.*") is { } mock)
                {
                    _extract.Path(mock);
                }
            }
        }
        else if (word == "resolve" && ((on == "require" && !locals.Binds(on)) || (on == "meta" && scan.Is(FirstOfChain(scan, receiver), "import")))
            && WholeSpecifier(scan, call.Open) is { } resolved && _required.Add(resolved))
        {
            Run(resolved, line, null, [], export: false);
        }

        if (_testFile && member)
        {
            var file = CodeGraphIds.FileName(_path);

            foreach (var (names, within) in JsTests.Snapshots(word, file))
            {
                if (_snapshots.Add((key, names)) && PathText.Of(PathText.Join(PathText.Here, names), line, key, within) is { } snapshot)
                {
                    _extract.Path(snapshot);
                }
            }
        }
    }

    // ---- Tests ----

    /// <summary>A name whose call makes tests: what a framework names it, the framework an import gives it by - none where no import says one - and whether the file binds or declares it.</summary>
    private readonly record struct TestWord(string Made, string? Framework, bool Own)
    {
        /// <summary>Whether what it makes is listed by the title it is given (<see cref="JsMade.Titled"/>).</summary>
        public bool Titled { get; init; } = true;
    }

    /// <summary>
    /// Notes what a compiler follows a test function of the project's own by: the framework's word <paramref name="made"/> at <paramref name="at"/>,
    /// where it is called to make a test or given on as a value, and a call of what is none that is given a title and a function.
    /// </summary>
    private void Followed(ScannedText scan, int at, string word, bool member, TestWord? made, QualifiedName? key, Locals locals)
    {
        var next = scan.Next(at);

        if (made is null && !member && JsTests.Makes(word) && !Binds())
        {
            if (Makes(new TestWord(word, null, Own: false)) is { } may)
            {
                _words[scan[at].Start] = may with { Sure = false };
            }
        }
        else if (made is { } known)
        {
            if (Makes(known) is { } makes)
            {
                _words[scan[at].Start] = makes;
            }
        }
        else if (_testFile && !scan.Is(scan.Previous(at), "new") && TestCall(scan, at, new TestWord("test", null, Own: true)) is { } call
            && ScanCalls.Split(scan, call.Open + 1, call.Close, _types) is { Count: > 1 } pieces && !IsFunction(scan, pieces[0].Start) && pieces.Skip(1).Any(piece => IsFunction(scan, piece.Start)))
        {
            var apart = key is null || _extract.Node(key).SubKind != "test";
            var first = member ? FirstOfChain(scan, at) : at;
            _candidates.Add(new JsCandidate(scan[at].Start, !member && Binds() && apart, member && apart && scan.IsName(first) && TestWordAt(scan, first, scan.Text(first), member: false, locals) is not null));
        }

        bool Binds() => locals.HoldsValue(word) || _bindings.ContainsKey(word) || TopKeys(word).Count > 0;

        // test.info() and test.step('part', ...) make none, and test.skip(isMac, 'why') marks the one it is written in.
        JsMade? Makes(TestWord of)
        {
            if (TestCall(scan, at, of) is { } shape)
            {
                return !shape.Marks || (ScanCalls.Split(scan, shape.Open + 1, shape.Close, _types) is { Count: > 1 } given && !IsText(scan, given[1].Start)) ? new JsMade(shape.Made, of.Framework) : null;
            }

            return (!scan.Is(next, ".") && !scan.Is(next, "(")) || (scan.Is(next, ".") && scan.Is(scan.Next(next), "extend")) ? new JsMade(of.Made, of.Framework) : null;
        }
    }

    /// <summary>
    /// A test call's shape: where its description's arguments open and close; what makes it, as a framework names it; its
    /// name and the members after it, as written; whether it is given a table; whether the last of those members may mark
    /// the test it is written in instead; and the spans of what it is given before its description - a table, a condition
    /// - and of its type's arguments.
    /// </summary>
    private sealed record TestShape(
        int Open,
        int Close,
        string Made,
        string Written,
        bool Cases,
        bool Marks,
        IReadOnlyList<(int From, int To)> Before,
        IReadOnlyList<(int From, int To)> Types);

    /// <summary>
    /// What a call of <paramref name="word"/> at <paramref name="at"/> makes, where it makes tests: a name a test
    /// framework's import binds, anywhere - by the name the framework gives it, the framework itself its <c>test</c>, as
    /// Node's is; a framework's word in a test file, but one the file itself binds or declares where other code uses it
    /// too (<see cref="JsTests.IsMarked"/>); and <c>test</c> of the context Node gives a test, for a test in it.
    /// <see langword="null"/> where it makes none.
    /// </summary>
    private TestWord? TestWordAt(ScannedText scan, int at, string word, bool member, Locals locals)
    {
        if (Making.TryGetValue(scan[at].Start, out var told))
        {
            return new TestWord(told.Made, told.Framework, Own: true) { Titled = told.Titled };
        }

        if (member)
        {
            var context = scan.Previous(scan.Previous(at));

            return word == "test" && _signs.Contains(CodeTestFrameworks.Node) && scan.IsName(context) && !IsMember(scan, scan.Previous(context)) && locals.HoldsValue(scan.Text(context))
                ? new TestWord(word, CodeTestFrameworks.Node, Own: false)
                : null;
        }

        var held = locals.HoldsValue(word);

        if ((held ? InnerOf(word) : ModuleOf(word)) is { } bound && JsTests.Framework(bound.Module) is { } framework)
        {
            var made = bound.Export is null or "default" ? "test" : bound.Export;
            return JsTests.Makes(made) ? new TestWord(made, framework, Own: true) : null;
        }

        if (held || !_testFile || !JsTests.Makes(word))
        {
            return null;
        }

        var own = _bindings.ContainsKey(word) || TopKeys(word).Count > 0;
        return own && JsTests.IsMarked(word) ? null : new TestWord(word, null, own);
    }

    /// <summary>
    /// The test call whose first name is at <paramref name="at"/> - <c>describe</c>, <c>it</c>, <c>test</c> and the rest,
    /// with <c>.only</c>, <c>.skip</c>, <c>.each(table)</c>, <c>.skipIf(condition)</c> and the rest, and its type's
    /// arguments after any of them - where it gives its description in parentheses; <see langword="null"/> where it does
    /// not, or is the definition of a method so named.
    /// </summary>
    private TestShape? TestCall(ScannedText scan, int at, TestWord word)
    {
        var made = word.Made;
        var written = new List<string> { scan.Text(at) };
        var cases = false;
        var before = new List<(int From, int To)>();
        var types = new List<(int From, int To)>();
        var next = PastTypes(scan, scan.Next(at), types);

        while (scan.Is(next, ".") && scan.IsName(scan.Next(next)) && JsTests.IsVariant(scan.Text(scan.Next(next))))
        {
            var variant = scan.Text(scan.Next(next));
            made = JsTests.Makes(variant) ? variant : made;
            written.Add(variant);
            next = PastTypes(scan, scan.Next(scan.Next(next)), types);

            if (variant is not ("each" or "for" or "skipIf" or "runIf"))
            {
                continue;
            }

            cases |= variant is "each" or "for";

            // Its table, a tagged template's among them, or its condition: code of the test's.
            if (scan.Is(next, "(") && scan.Match(next) is var shut and > 0)
            {
                before.Add((next + 1, shut));
                next = scan.Next(shut);
            }
            else if (IsTemplate(scan, next))
            {
                before.Add((next, next + 1));
                next = scan.Next(next);
            }
        }

        return scan.Is(next, "(") && scan.Match(next) is var close and > 0 && !IsDefinition(scan, new ScannedCall(at, next, close, null))
            ? new TestShape(next, close, made, string.Join('.', written), cases, written[^1] is "skip" or "fixme" or "fail", before, types)
            : null;
    }

    /// <summary>The index past the type's arguments at <paramref name="at"/>, their span among <paramref name="types"/>; <paramref name="at"/> where none are written there.</summary>
    private int PastTypes(ScannedText scan, int at, List<(int From, int To)> types)
    {
        if (_types is null || ScanCalls.TypeArgumentsEnd(scan, at, _types) is not (var past and > 0))
        {
            return at;
        }

        types.Add((at + 1, past - 1));
        return past;
    }

    /// <summary>
    /// A test framework's call at <paramref name="at"/> as a node of its own, named by its description and held by the node
    /// of <paramref name="parent"/> - none at a module's top - what its arguments call its own, and the types its type's
    /// arguments name and the name it is made by, where the file or its project gives that, used by it: answers its key,
    /// where the code its arguments hold begins, read as that node's (<see cref="Calls"/>), and where its description, the
    /// first of that code, ends: where it begins, for one given none. <see langword="null"/> where it makes none: it is given no description - which a group may do without, what it holds
    /// then what is around it, as its runner lists it - or is another call - one that marks the test it is written in,
    /// <c>test.skip(isMac, 'why')</c>, or a pattern's <c>test</c>.
    /// </summary>
    private (QualifiedName Key, int From, int Described)? Test(ScannedText scan, int at, TestShape test, TestWord word, QualifiedName? parent, Locals locals, bool looped)
    {
        var pieces = ScanCalls.Split(scan, test.Open + 1, test.Close, _types);

        if (pieces.Count == 0 || test.Close >= scan.Count)
        {
            return null;
        }

        var (first, end) = pieces[0];
        var group = JsTests.IsGroup(test.Made);
        var untitled = IsFunction(scan, first);
        var marks = (test.Marks && !IsText(scan, first)) || (IsMember(scan, scan.Previous(at)) && !untitled);

        // A group given no title - Playwright's test.describe(() => { ... }) - is none, and runs its function where it is
        // written: what that function makes stands there, in no caller's groups.
        if (untitled && group)
        {
            RunHere(scan, pieces);
            return null;
        }

        // What may be no test is one by the function it is given: t.test('part', () => {}) is, and pattern.test(text) is not.
        if (marks && !pieces.Skip(1).Any(piece => IsFunction(scan, piece.Start)))
        {
            return null;
        }

        // A test that is only a function is listed by the function's own name, where it has one.
        var title = !untitled ? Title(scan, first, end, locals) : OwnName(scan, first);
        var name = untitled ? title ?? "(anonymous)" : ExtractText.Flat(scan.Spelled(first, end));

        if (name.Length == 0)
        {
            return null;
        }

        // Made in a function its caller calls - more of them are open than around the test or group it is in, or any where
        // it is in none - it is run in the groups the caller is in, which no text here says.
        int? calledThere = parent is { } held && _calledAround.TryGetValue(held, out var heldCalled) ? heldCalled : null;
        var inCaller = locals.Called > (calledThere ?? 0);
        var inFunction = parent is not null && calledThere is null;

        // A test is its file's, a script's as well as a module's: nothing names a test, and two files' tests of one
        // description are two, each run as its file is.
        var qualified = parent is null ? ExtractText.Qualify(_scope ?? QualifiedName.Of(_path), name) : _extract.Node(parent).Qualified.Under(name);
        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, scan[at].Line, scan[test.Close].EndLine, ExtractText.Signature($"{test.Written}({name})"))
        {
            SubKind = group ? "testGroup" : "test",
            Scope = _scope,
            Parent = parent,
            Summary = scan == _scan ? ScanComments.Summary(scan, at) : null,
            Test = true,
            Only = JsTests.IsOnly(test.Made, test.Written),
            Skips = ScanCalls.MaySkip(scan, at, test.Close, marks: group),
            SeenIn = _module ? QualifiedName.Of(_path) : null,

            // Declared by a function, it runs where that function is called: each test whose code calls shared() runs the
            // tests shared declares.
            WithHolder = inCaller && inFunction,
        });

        _extract.Place(key, scan[at].Start, scan[at].Start, scan[test.Close].End);
        _calledAround[key] = locals.Called;
        RunHere(scan, pieces);

        _extract.Registers(scan[at].Start, scan[test.Close].End, group);

        if (Making.ContainsKey(scan[at].Start) || word is { Own: true, Framework: null })
        {
            _makers.Add(scan[at].Start);
        }

        _tests.Add(new JsTest(key, parent, test.Made, word.Titled ? title : null)
        {
            Framework = word.Framework,
            Own = word.Own,
            Cases = test.Cases || looped,
            Tags = TagsOf(scan, pieces),
            InCaller = inCaller,
        });

        if (inCaller && inFunction)
        {
            // What declares it runs before it does, and gives it what it uses.
            _extract.Reference(key, CodeEdgeKinds.References, _extract.Node(parent!).Name, scan[at].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.Own, parent));
        }

        if (word is { Own: true, Framework: null })
        {
            _fixtures |= pieces.Skip(1).Any(piece => TakesNames(scan, piece.Start));

            // A test of the project's own - test built by extend, with its fixtures: each test made by it runs them.
            var (made, qualifier) = Callee(scan.Text(at));
            _extract.Reference(key, CodeEdgeKinds.Uses, made, scan[at].Line, qualifier: qualifier);
        }

        foreach (var (from, to) in test.Types)
        {
            if (scan == _scan)
            {
                TypeReferences(key, from, to, locals.TypeParameters);
            }
        }

        return (key, first, untitled ? first : end);
    }

    /// <summary>
    /// What each test of the file is listed by, once the whole of it is read, for a sign of its framework may stand
    /// anywhere: the frameworks it may be of (<see cref="JsTests.Frameworks"/>) and, by the one rule of tests in groups
    /// (<see cref="TitledGroup"/>), the titles around it - a test's, which a subtest is in, as a group's - whether it has
    /// several cases, and the tags it and those around it carry, those Playwright reads in a title where it may be
    /// Playwright's.
    /// </summary>
    private void Listed()
    {
        var groups = new Dictionary<QualifiedName, TitledGroup>();

        foreach (var test in _tests)
        {
            IReadOnlyList<string> frameworks = test.Framework is { } known ? [known] : JsTests.Frameworks(test.Made, test.Own, _signs, _fixtures);
            var titled = frameworks.Contains(CodeTestFrameworks.Playwright, StringComparer.Ordinal) && test.Title is { } title ? JsTests.TagsIn(title) : [];
            IReadOnlyList<string> tags = [.. titled, .. test.Tags];
            var written = test.Around is { } key ? groups.GetValueOrDefault(key) : null;

            // Made in a function its caller calls, it is in the groups written around it there, then in those its caller makes.
            var around = test.InCaller ? TitledGroup.InCaller(written) : written;

            if (!JsTests.IsGroup(test.Made))
            {
                // Every framework it may be of lists it by the same names.
                var listed = TitledGroup.Test(frameworks, around, test.Title, test.Cases, tags);
                _extract.Change(test.Key, node => node with { Listed = listed });
            }

            groups[test.Key] = new TitledGroup(around, test.Title, test.Cases, tags);
        }
    }

    /// <summary>
    /// The title the argument from <paramref name="start"/> to <paramref name="end"/> gives, as a runner prints it: one
    /// string, or strings joined by <c>+</c>; the name of the class or the function it names, or whose <c>name</c> it
    /// reads - one the file declares, or a class an import binds by its name, as a capital says it is;
    /// <see langword="null"/> where code makes it, a hole of a template among that.
    /// </summary>
    private string? Title(ScannedText scan, int start, int end, Locals locals)
    {
        if (scan.IsName(start))
        {
            var name = scan.Text(start);
            var past = scan.Next(start);
            past = scan.Is(past, ".") && scan.Is(scan.Next(past), "name") ? scan.Next(scan.Next(past)) : past;

            if (past < end || locals.Binds(name))
            {
                return null;
            }

            return !_bindings.TryGetValue(name, out var binding) ? !_values.Contains(name) && TopKeys(name).Count > 0 ? name : null
                : binding.Export is { } export and not "default" && IsTypeName(export) && export.Any(char.IsLower) ? export
                : null;
        }

        var parts = new List<string>();

        for (var at = start; at < end && scan.IsString(scan[at]) && scan.Value(at) is { } part; at = scan.Next(scan.Next(at)))
        {
            parts.Add(part);

            if (scan.Next(at) >= end)
            {
                return Printed(string.Concat(parts));
            }

            if (!scan.Is(scan.Next(at), "+"))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary><paramref name="text"/>, a string's value, as an extract keeps it (<see cref="WrittenStrings.Kept"/>); <see langword="null"/> where it is empty.</summary>
    private static string? Printed(string text) => WrittenStrings.Kept(text) is { Length: > 0 } kept ? kept : null;

    /// <summary>The name the function expression at <paramref name="at"/> is written with; none where it is written with none.</summary>
    private static string? OwnName(ScannedText scan, int at)
    {
        at = scan.Is(at, "async") ? scan.Next(at) : at;
        return scan.Is(at, "function") && FunctionName(scan, at).Name is var name && scan.IsName(name) ? scan.Text(name) : null;
    }

    /// <summary>Whether a function expression or an arrow begins at <paramref name="at"/>, of any text's code.</summary>
    private bool IsFunction(ScannedText scan, int at)
    {
        at = scan.Is(at, "async") && !scan.Is(scan.Next(at), "=>") ? scan.Next(at) : at;

        return scan.Is(at, "function") || (scan.IsName(at) && scan.Is(scan.Next(at), "=>"))
            || (scan.Is(at, "(") && scan.Match(at) is var close and > 0 && IsArrowParameters(scan, close));
    }

    /// <summary>
    /// Notes each function among <paramref name="pieces"/>, the arguments of a call that runs it where it is written - a
    /// test's or a group's, a repeat's over a list - as one no caller calls (<see cref="_here"/>): by the token its scope
    /// opens at, an arrow's or a function's parenthesis, or an arrow's one parameter.
    /// </summary>
    private void RunHere(ScannedText scan, List<(int Start, int End)> pieces)
    {
        foreach (var (start, _) in pieces)
        {
            var at = scan.Is(start, "async") && !scan.Is(scan.Next(start), "=>") ? scan.Next(start) : start;

            if (scan.Is(at, "function"))
            {
                at = FunctionName(scan, at).Name;
                at = scan.IsName(at) ? scan.Next(at) : at;
            }

            if (_typescript && scan.Is(at, "<"))
            {
                at = Angle(scan, at, scan.Count);
            }

            if (at > 0 && (scan.Is(at, "(") || (scan.IsName(at) && scan.Is(scan.Next(at), "=>"))))
            {
                _here.Add((scan, at));
            }
        }
    }

    /// <summary>Whether the function at <paramref name="at"/> takes an object's names first, as a test takes its fixtures: <c>({ page }) =&gt; ...</c>.</summary>
    private static bool TakesNames(ScannedText scan, int at)
    {
        at = scan.Is(at, "async") ? scan.Next(at) : at;

        if (scan.Is(at, "function"))
        {
            at = FunctionName(scan, at).Name;
            at = scan.IsName(at) ? scan.Next(at) : at;
        }

        return scan.Is(at, "(") && scan.Is(scan.Next(at), "{");
    }

    /// <summary>The tags the options among the arguments <paramref name="pieces"/> give: <c>{ tag: '@slow' }</c>, <c>{ tags: ['@a', '@b'] }</c>, each a string the code writes.</summary>
    private static List<string> TagsOf(ScannedText scan, List<(int Start, int End)> pieces)
    {
        var tags = new List<string>();

        foreach (var (start, end) in pieces.Where(piece => scan.Is(piece.Start, "{")))
        {
            foreach (var (option, past) in ScanCalls.Split(scan, start + 1, Math.Min(scan.Bounds(start, end).Inner, end), null))
            {
                var value = scan.Next(scan.Next(option));

                if (!(scan.Is(option, "tag") || scan.Is(option, "tags")) || !scan.Is(scan.Next(option), ":"))
                {
                    continue;
                }

                var values = scan.Is(value, "[") ? ScanCalls.Split(scan, value + 1, Math.Min(scan.Bounds(value, past).Inner, past), null) : [(value, past)];
                tags.AddRange(values.Where(one => scan.Next(one.Start) >= one.End).Select(one => scan.Value(one.Start) is { } tag ? Printed(tag) : null).OfType<string>());
            }
        }

        return tags;
    }

    /// <summary>
    /// The key of the node what the file's top does outside its declarations is the calls of: made the first time it is
    /// needed, over the file's lines - but for code a markup file embeds, whose other lines are the markup's: there it is
    /// over the lines that code is written on, from the first to the last (<see cref="TopCode"/>), once the file is read.
    /// </summary>
    private QualifiedName ModuleKey()
    {
        if (_moduleKey is not null)
        {
            return _moduleKey;
        }

        var qualified = QualifiedName.Of(_path).Under("(module)");

        _moduleKey = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, "(module)", qualified, 1, Math.Max(1, _text.Lines.Starts.Count), "(module)")
        {
            SubKind = "module",
            Scope = _scope,
            SeenIn = _module ? QualifiedName.Of(_path) : null,
        });

        _extract.Top(_moduleKey);
        return _moduleKey;
    }

    // ---- Exports a list or an assignment names ----

    /// <summary>
    /// What the file exports by a list, an assignment or a default, once it is read: each declaration at its top - or a
    /// wrapper's, where the export is written in one (<see cref="TopKeys(string, QualifiedName?)"/>) - so named exported, and each
    /// one an export declares in place (<see cref="Export(QualifiedName, string, int)"/>): one at the file's top by its own name,
    /// seen from everywhere; one by another name, or one a wrapper's body declares by any, that name its importers'
    /// (<see cref="ExtractNode.Exports"/>) and its own still where it was seen - the module's, the wrapper's code alone - and each
    /// name an import binds, a namespace's among them, made visible to the file's importers by the name it is exported by (<see cref="Reexport"/>).
    /// </summary>
    private void Exported()
    {
        foreach (var (local, exported, line, region, declared) in _exported)
        {
            IReadOnlyList<QualifiedName> keys = declared is { } own ? [own] : TopKeys(local, region);

            if (keys.Count > 0)
            {
                foreach (var key in keys)
                {
                    _extract.Change(key, node => exported == local && node.Scope == _scope
                        ? node with { SeenIn = null }
                        : node with { Exports = [.. (node.Exports ?? []).Append(exported).Distinct(StringComparer.Ordinal)] });
                }
            }
            else if (_bindings.TryGetValue(local, out var binding))
            {
                Reexport(binding.Specifier, line, binding.Export, exported);
            }
        }
    }

    /// <summary>
    /// The fields the file's types hold by what their members' bodies assign through <c>this</c>, once the file is read
    /// (<see cref="_assigned"/>): each name a constructor, a method or an accessor of a type the file declares assigns -
    /// <c>this.lines = []</c> - that the type declares nothing of by that name, a field of the type from its first such
    /// assignment, over that statement's lines and held by the type, as one its body declares is, and of the type that
    /// assignment's value makes where it is a <c>new</c> of one, as a field its body declares is (<see cref="ValueTypeOf"/>); so a
    /// chain through it, <c>this.lines.sum()</c>, is read on that field - on the type it is made of, else by its name alone. A
    /// member a body assigns on a type another file declares - a member extending it - is no field of it: what that type declares
    /// is the other file's to say.
    /// </summary>
    private void ThisFields()
    {
        foreach (var (from, name, thisAt, assign) in _assigned)
        {
            if (_extract.Node(from).Parent is not { } holder || _extract.Node(holder) is not { Kind: CodeNodeKinds.Type } type
                || _extract.Holds(holder, name) || _extract.Holds(holder, name + "="))
            {
                continue;
            }

            var stop = StatementEnd(assign, _scan.Count);
            var boundary = _scan.Is(_scan.LastOf(stop), ";") ? _scan.LastOf(stop) : stop;
            var qualified = ExtractText.Qualify(type.Qualified, name);
            var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[thisAt].Line, _scan[_scan.LastOf(stop)].EndLine, _scan.Signature(thisAt, assign))
            {
                SubKind = "field",
                Scope = type.Qualified,
                Parent = holder,
                Summary = ScanComments.Summary(_scan, thisAt),
                ValueType = ValueTypeOf(-1, -1, assign, boundary),
            });

            // The code that gives it is the member's that writes it.
            Placed(key, _scan.Previous(assign), thisAt, thisAt - 1);
        }
    }

    // ---- Names and types ----

    /// <summary>The names joined by dots from <paramref name="at"/>, by index, and the index past the last.</summary>
    private static (List<int> Names, int Past) ChainAt(ScannedText scan, int at, int end)
    {
        var names = new List<int>();

        while (at < end && scan.IsName(at))
        {
            names.Add(at);
            var next = scan.Next(at);

            if (!scan.Is(next, ".") || !scan.IsName(scan.Next(next)))
            {
                return (names, next);
            }

            at = scan.Next(next);
        }

        return (names, at);
    }

    /// <summary>The names joined by dots at <paramref name="at"/>, joined by dots, and the index past the last; no chain where no name is there.</summary>
    private static (string? Chain, int Past) Chain(ScannedText scan, int at, int end)
    {
        var (names, past) = ChainAt(scan, at, end);
        return (names.Count > 0 ? string.Join('.', names.Select(index => scan.Text(index))) : null, past);
    }

    /// <summary>The first name of the chain the name at <paramref name="last"/> ends.</summary>
    private static int FirstOfChain(ScannedText scan, int last)
    {
        var at = last;

        while (scan.Is(scan.Previous(at), ".") && scan.IsName(scan.Previous(scan.Previous(at))))
        {
            at = scan.Previous(scan.Previous(at));
        }

        return at;
    }

    /// <summary>
    /// A reference of <paramref name="kind"/> to the type <paramref name="chain"/> names: its last name, qualified by the
    /// names before it - an import's prefix where one is them, a type's otherwise - a name an import binds written as the
    /// export it binds (<see cref="Called"/>).
    /// </summary>
    private void Mention(QualifiedName key, string kind, string chain, int line)
    {
        var names = Called(chain.Split('.'));

        if (names.Count == 1)
        {
            _extract.Reference(key, kind, names[0], line);
            return;
        }

        var qualifier = names.Count == 2 && _bindings.TryGetValue(names[0], out var binding) && binding.Prefixed
            ? new ExtractQualifier(CodeQualifierKinds.Prefix, names[0])
            : new ExtractQualifier(CodeQualifierKinds.Type, string.Join('.', names[..^1]));

        _extract.Reference(key, kind, names[^1], line, qualifier: qualifier);
    }

    /// <summary>
    /// A <c>references</c> edge from the node of <paramref name="key"/> to each type the tokens from <paramref name="start"/>
    /// to <paramref name="end"/> name that the language does not declare, that no type parameter in force is - a generic
    /// function type's own (<c>&lt;T&gt;(item: T) =&gt; T</c>) and a body's generic function's (<paramref name="scoped"/>)
    /// among them - and that is no member's or parameter's name of an object or a function type, nor a value <c>typeof</c>
    /// takes.
    /// </summary>
    /// <param name="key">The node whose code writes them.</param>
    /// <param name="start">The first token.</param>
    /// <param name="end">Past the last.</param>
    /// <param name="scoped">The type parameters a body has in force.</param>
    /// <param name="runs">What of them the code still says as it runs: each such is a <c>uses</c> of the type too.</param>
    private void TypeReferences(QualifiedName key, int start, int end, IReadOnlySet<string>? scoped = null, Written runs = Written.Erased)
    {
        if (runs is Written.Erased or Written.Whole && start < Math.Min(end, _scan.Count))
        {
            (runs == Written.Erased ? _erased : _compiled).Add((_scan[start].Start, _scan[Math.Min(end, _scan.Count) - 1].End));
        }

        // Past the type arguments last met, which no decorator is given.
        var arguments = start;
        var own = new HashSet<string>(scoped ?? new HashSet<string>(), StringComparer.Ordinal);

        for (var at = start; at < end && at < _scan.Count; at = _scan.Next(at))
        {
            // A list parameters follow, in a type: a signature's own type parameters - <T>(x: T) => T, new <T>(), map<U>(f): U.
            if (_scan.Is(at, "<") && _scan.Is(Angle(_scan, at, end), "("))
            {
                own.UnionWith(TypeParameters(at, end));
            }

            // A type a conditional type infers - T extends Promise<infer U> ? U : T - is its own, as a parameter is.
            if (_scan.Is(at, "infer") && _scan.IsName(_scan.Next(at)))
            {
                own.Add(_scan.Text(_scan.Next(at)));
            }
        }

        for (var at = start; at < end && at < _scan.Count; at = _scan.Next(at))
        {
            if (runs == Written.Alone && at >= arguments && _scan.Is(at, "<"))
            {
                arguments = Angle(_scan, at, end);
            }

            if (!_scan.IsName(at) || TypeWords.Contains(_scan.Text(at)) || Builtins.Contains(_scan.Text(at)) || _typeParameters.Contains(_scan.Text(at))
                || own.Contains(_scan.Text(at)) || IsMember(_scan, _scan.Previous(at)) || Reserved.Contains(_scan.Text(at)))
            {
                continue;
            }

            var next = _scan.Next(at);
            var previous = _scan.Previous(at);

            // { a: T }, { a?: T }, (x: T) => U, [K in keyof T], x is T, infer U, typeof x: no type's name - but a conditional
            // type's first branch, T extends E ? Failure : Success, is one.
            if ((_scan.Is(next, ":") && !ScanCalls.IsConditionalColon(_scan, next)) || (_scan.Is(next, "?") && _scan.Is(_scan.Next(next), ":")) || _scan.Is(next, "in") || _scan.Is(next, "is")
                || _scan.Is(previous, "infer") || _scan.Is(previous, "typeof") || _scan.Is(previous, "..."))
            {
                at = _scan.Is(previous, "typeof") ? Math.Max(at, _scan.Previous(ChainAt(_scan, at, end).Past)) : at;
                continue;
            }

            var (chain, past) = Chain(_scan, at, end);

            if (chain is not null)
            {
                Mention(key, CodeEdgeKinds.References, chain, _scan[at].Line);

                if (runs == Written.Whole || (runs == Written.Alone && at >= arguments))
                {
                    Mention(key, CodeEdgeKinds.Uses, chain, _scan[at].Line);
                }
            }

            at = Math.Max(at, _scan.Previous(past));
        }
    }

    /// <summary>
    /// What a declaration's type from <paramref name="start"/> to <paramref name="end"/> is, as a type qualifier names it:
    /// the chain of its name, its arguments and a union with <c>null</c> or <c>undefined</c> left out - <c>any</c> as it is;
    /// <see langword="null"/> where it is no name's - a union of more, an object, a function, an array.
    /// </summary>
    private string? TypeKey(ScannedText scan, int start, int end)
    {
        if (start < 0 || start >= end || !scan.IsName(start) || TypeWords.Contains(scan.Text(start)))
        {
            return null;
        }

        var (names, past) = ChainAt(scan, start, end);

        if (scan.Is(past, "<"))
        {
            past = Angle(scan, past, end);
        }

        while (scan.Is(past, "|") && (scan.Is(scan.Next(past), "null") || scan.Is(scan.Next(past), "undefined")))
        {
            past = scan.Next(scan.Next(past));
        }

        return past < end ? null : string.Join('.', Expanded([.. names.Select(index => scan.Text(index))]));
    }

    /// <summary>Whether the type from <paramref name="start"/> to <paramref name="end"/> is a function's: a function type's arrow at its top, or <c>Function</c>.</summary>
    private bool IsFunctionType(int start, int end) => IsFunctionType(_scan, start, end);

    private static bool IsFunctionType(ScannedText scan, int start, int end)
    {
        if (start < 0 || start >= end)
        {
            return false;
        }

        if (scan.Is(start, "Function") && scan.Next(start) >= end)
        {
            return true;
        }

        var at = scan.Is(start, "<") ? Angle(scan, start, end) : start;
        return scan.Is(at, "(") && scan.Is(Math.Min(scan.Past(at), end), "=>");
    }

    /// <summary>Whether the token at <paramref name="at"/> makes what follows it a member of what precedes it: <c>.</c> or <c>?.</c>.</summary>
    internal static bool IsMember(ScannedText scan, int at) => at >= 0 && at < scan.Count && Accessors.Contains(scan.Text(at));

    /// <summary><paramref name="at"/>, or the token before it where it is TypeScript's non-null assertion <c>!</c>.</summary>
    internal static int Unasserted(ScannedText scan, int at) => scan.Is(at, "!") ? scan.Previous(at) : at;

    /// <summary>Whether the token at <paramref name="at"/> is a template literal: a text that begins with a backquote.</summary>
    private static bool IsTemplate(ScannedText scan, int at) => IsText(scan, at) && scan.Source[scan[at].Start] == '`';

    private static bool IsText(ScannedText scan, int at) => at >= 0 && at < scan.Count && scan[at].Kind == ScanTokenKind.Text;

    private bool IsText(int at) => IsText(_scan, at);

    /// <summary>
    /// What the string at <paramref name="at"/> of <paramref name="scan"/> names - a module, a member - as an extract holds
    /// a name, whole; <see langword="null"/> where it is no string alone - it holds code, or was left open - or is blank,
    /// which names nothing.
    /// </summary>
    private static string? NamedBy(ScannedText scan, int at)
        => scan.Value(at) is { } value && !string.IsNullOrWhiteSpace(value) ? ExtractText.Whole(value) : null;

    /// <summary>
    /// The name the token at <paramref name="at"/> gives a member it declares: a name, or what a string names it by
    /// (<see cref="NamedBy"/>) on one line, as a declaration's name is; <see langword="null"/> where it gives none.
    /// </summary>
    private string? DeclaredName(int at)
        => _scan.IsName(at) ? _scan.Text(at)
            : NamedBy(_scan, at) is { } named && named.AsSpan().IndexOfAny('\r', '\n') < 0 ? named
            : null;

    /// <summary>
    /// The specifier the call whose parenthesis is at <paramref name="open"/> is given as its whole first argument - one
    /// text, what follows it the call's end or its next argument; <see langword="null"/> where the code computes it:
    /// <c>require('./' + name)</c>, a template with an interpolation.
    /// </summary>
    private static string? WholeSpecifier(ScannedText scan, int open)
    {
        var argument = scan.Next(open);
        var after = scan.Next(argument);
        return after == scan.CloseOf(open) || scan.Is(after, ",") ? NamedBy(scan, argument) : null;
    }

    /// <summary>Whether <paramref name="name"/> is written as a type's is: its first letter, past any <c>_</c> or <c>$</c>, a capital.</summary>
    private static bool IsTypeName(string name) => name.TrimStart('_', '$') is { Length: > 0 } trimmed && char.IsUpper(trimmed[0]);

    /// <summary>The id of a declaration of the qualified name <paramref name="qualified"/>.</summary>
    private QualifiedName Id(QualifiedName qualified) => qualified.Prepend(_prefix);

}

/// <summary>A file as it is read for a compiler to be asked of (<see cref="JsReading.ReadAsked"/>).</summary>
/// <param name="Extract">Its extract.</param>
/// <param name="Sites">Each name to ask, in the order the file writes them, with the node whose code it is in; null of a module's name alone.</param>
/// <param name="Places">Where each node stands.</param>
/// <param name="Shapes">What the grammar tells beside the names.</param>
internal sealed record JsAsked(FileExtract Extract, IReadOnlyList<(JsSite Site, QualifiedName? From)> Sites, IReadOnlyList<ScanPlace> Places, JsShapes Shapes)
{
    /// <summary>Each name that is a framework's word for what makes tests, by where it stands, where it is called to make one or given on as a value.</summary>
    public IReadOnlyDictionary<long, JsMade> Words { get; init; } = new Dictionary<long, JsMade>();

    /// <summary>The calls that make a test where what they call makes one, which only the compiler's links say: read again with what it said (<see cref="JsReading.Making"/>).</summary>
    public IReadOnlyList<JsCandidate> Candidates { get; init; } = [];

    /// <summary>The way each name that has a say in the value of a variable of the file as it is loaded has it by, by where that name stands (<see cref="ScanExtract.WayAt"/>).</summary>
    public IReadOnlyDictionary<long, int> Ways { get; init; } = new Dictionary<long, int>();

    /// <summary>Where the names stand that are given a value there, whatever they had (<see cref="ExtractReference.Gives"/>).</summary>
    public IReadOnlySet<long> Given { get; init; } = new HashSet<long>();
}
