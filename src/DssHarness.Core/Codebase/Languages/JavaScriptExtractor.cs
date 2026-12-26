namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// JavaScript, through the structural scanner C, C++ and Dart are read by, with one reader TypeScript shares: every
/// class, function, variable - a function, an arrow or a class bound to one read as one - method, accessor and field with
/// its lines, signature and summary; ECMAScript's and CommonJS's imports and exports, a module one scope whose own names
/// no importer sees; base lists; each call with what its receiver is where the file says, a JSX element's component
/// among them; the paths its code makes; and its test frameworks' groups and tests, each test with what its runner lists
/// it by.
/// </summary>
public sealed class JavaScriptExtractor : ICodeGraphExtractor
{
    /// <summary>The language's name, which its files' entries and ids say.</summary>
    internal const string Name = "javascript";

    /// <inheritdoc/>
    public string Language => Name;

    /// <inheritdoc/>
    public int Version => Current;

    /// <summary>
    /// Its version (<see cref="Version"/>), which each implementation that reads JavaScript by the reading it shares with
    /// TypeScript (<see cref="JsReading"/>, typescript off) and carries what it reads in its extracts holds in its own - HTML's
    /// (<see cref="HtmlExtractor.Version"/>) and Vue's (<see cref="VueExtractor.Version"/>), as <see cref="ReadingVersions"/>
    /// holds it - so a raise of it reaches theirs.
    /// </summary>
    internal const int Current = 11;

    /// <inheritdoc/>
    public IReadOnlyList<string> SharesNamesWith { get; } = ["typescript", "vue", "html"];

    /// <inheritdoc/>
    public IReadOnlyList<string> RootTypes { get; } = ["Object"];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".js", ".mjs", ".cjs", ".jsx");

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["npm", "tsconfig"];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "JavaScript (.js, .mjs, .cjs, .jsx), through the structural scanner C, C++ and Dart are read by: every class, function, variable - a function, an arrow or a class bound to one read as one - method, accessor and field with its signature, summary and body; ECMAScript's and CommonJS's imports and exports, each tried as Node tries it - a directory by what its package.json names, then by its index; a name that begins with a # by what a page's import map or a tsconfig's paths map it to, then by what the imports of the nearest package.json over the file give it, and by nothing where none of them gives it a file - a module one scope whose own names no importer sees; extends; each call with what its receiver is where the file says, a JSX element's component among them, and a JSX attribute's className, class and id a use of each rule it names, as markup's are; " + JsHelp.Frameworks + "; each member a member reads or writes without calling it, and each string literal the file holds - a template's constant parts each one of its own, a JSX attribute's text, a regular expression none - by its value as JavaScript reads its escapes, a String.raw template's as written, its line and the node it is written in; " + JsHelp.Seen,
        JsHelp.Unbound);

    /// <inheritdoc/>
    public bool NamesByPath => true;

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return JsTokens.Of(input.Text, markup: true);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new JsReading(Language, input.Path, input.Text, typescript: false).Read();
    }
}

/// <summary>What the reader JavaScript and TypeScript share sees and does not see, as help says it for each.</summary>
internal static class JsHelp
{
    /// <summary>What both languages' reading sees of the frameworks and the module wrappers they are written in.</summary>
    public const string Frameworks =
        "each decorator a call of what it names, its arguments' code read, and one an import of a package binds asked of the repository; "
        + "a type Backbone builds by a call of extend on a chain naming a type - var View = Backbone.View.extend({...}, {...}) - a type inheriting what it extends, the first object it is given its members and the second its static ones, its events hash's selectors uses of their rules and its handlers and routes calls of the methods they name, and a merge of objects - _.extend({}, a), $.extend({...}, b) - no type; "
        + "a member a prototype assignment adds - X.prototype.y = function () {}, X.prototype = { y() {} } - a member of X, in X's own scope where the file declares X and else one extending it, a function whose prototype the file writes a type, a constructor function, whose constructor is its body - a chain the file assigns one, App.Cart = function () {}, among them - and a function another file declares, whose prototype's members extend it, found as a call of it is - its module's default where a require or a default import binds it - the type their this and its own are read on and its new makes, App.Cart's in a scope App nothing declares found by its whole chain; such a member the type's own wherever the type is, whatever loaded its file - an import for its side effect alone, require('./x') or import './x', among them - reached by a call on a value of the type or of one built on it, and one of a type the repository does not declare, a library's - Backbone.View.prototype.close = function () {} - by a call on a value of a type written alike and through this in a class built on one, by extends or by extend, as its base is written; a jQuery plugin - $.fn.y = function () {}, fn after $ or jQuery jQuery's name for its prototype - such a member of $, reached by its name from what a call of $ gives; "
        + "an AMD module's define factory and a function called where it is written (an IIFE, at the file's top) read as the file's top is, each in a closed scope of its own whose declarations its own code alone sees and its other code the calls of a node of its own, (wrapper 3:2) by where its function begins, a factory's dependencies imports by its parameters - require, exports and module the loader's own, none - its return the module's export, read as module.exports = ...'s is, and what its code exports in any CommonJS form - module.exports = { helper }, exports.total = function () {}, module.exports = class {} - its importers' by the name it is exported by; "
        + "an Angular @Component's, @Directive's or @Pipe's object, the decorator @angular/core's - its selector's elements, each with a dash, the names its component is reached by from markup, a pipe's name the pipe markup writes after a bar, its templateUrl the file that is its template and its styleUrl and styleUrls imports";

    /// <summary>What both languages' reading sees of the modules a call names, the paths code makes and the tests it holds.</summary>
    public const string Seen =
        "each module an import() or a require loads in code, or a runner's mock or a resolve names - jest.mock, vi.importActual, mock.module, require.resolve - imported, with what the code takes of it there used, the whole of it what it exports by default, and a mock kept beside it in __mocks__ read where one stands in its place; "
        + "what a runner's configuration (jest.config, vitest.config, vitest.workspace, vite.config, playwright.config, .mocharc, cypress.config) has the runner load before or around the tests - each string the setupFiles, setupFilesAfterEnv, globalSetup, globalTeardown, require, file, supportFile, testEnvironment, environment, transform, moduleNameMapper, resolver, runner, testRunner, testSequencer or snapshotResolver of any of its objects gives, alone, however deep in its lists and objects, or joined to __dirname by path's join or resolve, from the root the object holding it gives as its runner reads one - Jest's rootDir, of that configuration or project alone, a <rootDir> it begins with the configuration's directory; Vitest's and Vite's root, the nearest of that object and those around it, test.root before root - a string or a path joined to __dirname, or from the file's directory where none is given, and from every root the file gives and its directory where an object on the way spreads another in (...base), or is held by no other and gives no root in a file that gives one, which may place it under a root by a name, as package.json's sections' are read, an absolute path the machine's, the tree's file there - each key of those inside what another loads that one's alone - imported for what loading it does; "
        + "each path the code makes, whole - the join, resolve, normalize and dirname of Node's path, by whatever name the file takes them, +, a template, and __dirname, __filename, import.meta's dirname, filename, dir, path and url and new URL(..., import.meta.url), which begin it at the file's own directory - a __dirname or a __filename the file declares only where the value it gives it comes to exactly that directory or the file, and else a value not seen - with fileURLToPath and a URL's pathname, href and toString() - everything in each directory that the readdir, readdirSync, opendir or opendirSync of fs, fs-extra or graceful-fs reads, or require.context takes, and what each pattern given to the glob or globSync of fs, to glob, fast-glob, globby or tinyglobby, or to import.meta.glob matches, but one a ! begins, which leaves files out; "
        + "each group and each test - describe, context, suite, it, test and specify, and those an x or an f marks, with .only, .skip, .each(table), .skipIf(condition) and the rest - in a test file (named *.test.*, *.spec.*, *.cy.*, test, test-*, *-test, *_test or *spec, or under test, tests, __tests__, spec, specs, e2e or cypress), and in any file by a name an import of a test framework, or import.meta.vitest, gives; and each test with what its runner lists it by: the frameworks it may be of - the one that gives its name, else those the file shows signs of (an import of one, jest., vi., jasmine. or cy., what only Playwright's test has, a .cy. name, a cypress directory), else each that gives the name to a file that imports none, and for a test the project builds (test.extend) with fixtures Vitest and Playwright - the titles around it, a Node test's around its subtests among them - of one made in a function its caller calls, those written around it there, then one code makes, its caller's, a change of it reaches that function's callers and it runs in their files - and its own - a string, strings joined by +, the name of a class or a function - whether a table or a loop makes several of it, and its tags; "
        + "the snapshots an assertion of a test file compares with, where its framework keeps them by default: __snapshots__/<file>.snap, <file>-snapshots, __screenshots__/<file>, __image_snapshots__ and <file>.snapshot";

    /// <summary>What the reading sees of neither language, whatever then binds its names.</summary>
    private static IReadOnlyList<CodeGraphLimit> Unread { get; } =
    [
        ("wrapper-scope", "a declaration in a function other than a wrapper - one a wrapper's code calls among them - is that function's code, and a wrapper's parameters and the imports its dependencies make are its file's; an AMD dependency is tried as an import's specifier is, by a path where it begins ./ or ../ and as a package's otherwise, the baseUrl and paths require.config sets not read"),
        ("inline-angular", "an Angular component's inline template and styles (template: ..., styles: [...]): read as no markup and no style sheet; a selector naming a class, an attribute or a pseudo-class, or an element with no dash - .cart, div[appCart], app-cart:hover, cart: no element reaches the component by it; a decorator named Component, Directive or Pipe that no import of @angular/core binds is a call of what it names, and no metadata"),
        ("framework-calls", "a method only its framework calls, by its name - the render of a class built on React's Component, a custom element's connectedCallback, an Angular ngOnInit: nothing names it but what it overrides, though a Vue component's own functions, a Backbone object's initialize and what a decorator is written on are known to be run"),
        new CodeGraphLimit("function-values", "a call through a function value - a parameter, a local, a variable no function is bound to, a field of a function type, what a value's computed member holds (handlers[name]()), a value's call or apply, Reflect.apply and Reflect.construct - and a component a value holds (<Icon /> of const Icon = ...): marked dynamic, and not linked; a computed member called names none") { Signs = [JsReading.FunctionValue] },
        new CodeGraphLimit("computed-members", "a member that a name the code computes finds among declarations - one of this, of super, of a type or of the global object where it is called (this[name](), window[name]()), and one of a module's namespace (icons[name] of import * as icons): marked dynamic, which it finds not known") { Signs = [JsReading.ComputedMember] },
        new CodeGraphLimit("computed-reads", "a member a computed name reads (data[name], this[name]): no link to any; a number (rows[0], rows[at] of at: number, rows[rows.length]) reads an element") { Signs = [JsReading.ComputedRead] },
        new CodeGraphLimit("computed-imports", "an import() or a require of a module the code computes - import(`./locale/${name}.js`), require(path): marked dynamic, and no file imported; and an import by an absolute path (import '/src/a.js'), which Node reads from the machine's root - the tree's file there imported - and a bundler or a dev server from the root it serves, which no file says: marked dynamic") { Signs = [JsReading.ComputedImport, JsReading.RootedImport] },
        new CodeGraphLimit("eval", "code a string holds - eval's, and a function new Function makes: marked dynamic, and not read") { Signs = [JsReading.ComputedCode] },
        new CodeGraphLimit("runner-loads", "a file a runner's configuration has the runner load, given by any other value - a variable, a call, a template with a hole - or named from a root given one, a property of the root's name written alone ({ root }) among them, or a path from the root of a disk; a root given such a value even where the file loads nothing, as a Vitest configuration that merges a Vite one in names what it loads from that one's root; a configuration merged in - by mergeConfig, or spread into an object - the reader cannot place or whose root it cannot tell: a package's, a call's, a file's no runner reads as a configuration, a name the file binds to anything but an object it writes (const base = viteConfig(env)); and one of another file that is none of the tree - tried as a runner tries a configuration, .mts and .cts among the extensions - or that does not tell its roots: one it gives a value the reader does not read, one it merges in from elsewhere under no root of its own or after one, or a file no reader of roots reads, as its JSON: marked dynamic, and no test is chosen by it") { Signs = [NpmTools.RunnerLoad] },
        ("script-paths", "a path made of a value the file does not write there - a constant, a parameter, an option, an environment variable, process.cwd(), what arithmetic comes to (page + 1): the names after it are looked for anywhere, and where it names no file by itself nothing is; one made by another module's calls, or by a module loaded in place (require('path').join(...)); a path code goes on to change (slice, replace); and which files of a directory it reads code goes on to open: each is one it reads"),
        ("script-globs", "a pattern given to any other call or option - a bundler's, a test runner's or a linter's configuration, a watcher - and a glob call's cwd and ignore: its pattern is looked for wherever the code may run, the file's own directory among those"),
        ("snapshot-files", "a snapshot kept anywhere else: by Jest's snapshotResolver, Vitest's resolveSnapshotPath, Playwright's snapshotPathTemplate or snapshotDir, or a plugin's own directory (a Cypress image snapshot's); and one an assertion in another file's function compares with"),
        ("automatic-mocks", "a mock in __mocks__ that a runner takes with no call that names its module: a package's, kept beside node_modules, and every module's where Jest's automock is set"),
        ("line-breaks", "a statement that relies on a line break ending it where JavaScript would not - a line beginning with ( or [ goes on with the line before, as JavaScript reads it"),
    ];

    /// <summary>What is not seen where the names it reads are looked for by what they are - an HTML page's scripts, a Vue component's.</summary>
    public static IReadOnlyList<CodeGraphLimit> Unseen { get; } =
    [
        new CodeGraphLimit("inferred-types", "types inferred: a call on a value whose type the file does not write or make with new - a local given a call's result, a parameter with no type, a property another module declares, a chain on this through a member its type declares nowhere - is bound by its name alone") { Signs = [CodeGraphLimit.Candidates] },
        ("runtime-members", "members added at run time - Object.assign, this.x = ... in a function no type the file declares holds, a prototype member given a value and not a function (X.prototype.y = value): not nodes, so no call reaches them, but X.prototype.y = function () {} is a member of X, and this.x = ... in a constructor, a method or an accessor of a type the file declares a field of it where the type declares nothing of that name, of the type its new makes where it is one"),
        ("backbone-values", "a type Backbone builds by a call of extend, given to an assignment, an export default or a return rather than a declaration - window.V = Backbone.View.extend({...}), return Backbone.View.extend({...}): the call it is, and its objects' functions no members; an events hash's handler a function writes is the type's code, and a selector its key writes past a class's and an id's names no rule"),
        ("bundler-aliases", "a module a bundler's own configuration aliases (resolve.alias)"),
        new CodeGraphLimit("package-conditions", "which condition of a package's exports or imports (import, require, node, browser and the rest) a run takes: each file they may give a name that the repository holds is a candidate") { Signs = [CodeGraphLimit.CandidateImports] },
        ("namespace-reexports", "a module re-exported by a name - export * as ns from './x', import * as ns from './x' with export { ns }: the file is imported, and what is reached through the name is bound by its name alone"),
        ("inner-requires", "a local bound to a module a function loads - const cart = await import('./cart'), cart = require('./cart'): a member read of it is bound by its name alone, and a type made of it (new cart.Line()) not at all, though what it takes of the module where it loads it is used; which of its exports code uses of a module it hands on, or of a namespace it reads whole (Object.values(handlers)); module.exports = { a: require('./a') } and exports.a = require('./a'): the file imported, and no name of it bound; what a call's result exports - module.exports = factory(), a UMD wrapper's: nothing the reader names, though a change of it is one of its file"),
        ("local-functions", "local functions, closures and the functions an object literal holds: not nodes - what they call is the calls of the declaration they are written in - but module.exports = { f() {} }, whose functions are, and the object a call of extend is given, whose functions are members of the type it builds"),
        ("jsx-expressions", "a JSX attribute's class or id written by an expression - className={classes} - a use of no rule: className=\"a b\" is a use of .a and of .b, id=\"main\" of #main"),
        ("test-helpers", "a test or a group that something else makes - a helper of the project's or of a library (cases(...).it(...)), Gherkin's steps, a framework's word given to a file of another name with no import of it: not seen as a test; a test made in a function is listed by the titles written around it there and one code makes, and by none of those around where the function is called; a title code makes - a template's hole, a variable - is none; and a test of a framework not told here (Bun's, AVA's, TAP's) by no framework, where nothing else says one"),
        .. Unread,
    ];

    /// <summary>What is not linked where the project's own compiler binds the names (<see cref="TypeScriptResolver"/>).</summary>
    public static IReadOnlyList<CodeGraphLimit> Unbound { get; } =
    [
        new CodeGraphLimit("untyped-members", "a member read of or called on a value the compiler knows no type of - one of any, a parameter of JavaScript nothing types, what a computed import or an untyped package gives: marked, and linked to nothing, though a declaration of that name stands somewhere") { Signs = [JsReading.AnyValue] },
        new CodeGraphLimit("unfound-modules", "a module the compiler finds nothing of - one only a bundler's configuration aliases, a package not installed, an untyped one: marked, and what the file takes of it linked to nothing - but a package of the repository itself that finds no file, as one not built, leaves lacking the project of the file that imports it, so a change that comes to that project runs all its tests and those of each project built on it until the package is built; a file of another kind imported by its whole relative path, a style sheet or an image, is imported all the same") { Signs = [TypeScriptImports.Unfound] },
        new CodeGraphLimit("undeclared-names", "a name written alone the compiler finds no declaration of - a test runner's describe or expect where the project installs none of its types, Node's require with none of Node's: marked, and linked to nothing") { Signs = [TypeScriptBinder.Undeclared] },
        new CodeGraphLimit("mocked-modules", "the module a test runner's mock names - jest.mock('./cart'), vi.mock('./cart') - which is a string to the compiler: marked, and no file imported by it") { Signs = [TypeScriptBinder.Mocked] },
        ("structural-fits", "a class that implements no interface, or an object literal written with no type expected of it, that only happens to fit one: a call through the interface is not linked to its members"),
        ("style-classes", "the style rules a JSX attribute's className, class or id names: no compiler binds them, and none is linked; the style sheet a file imports is"),
        ("literal-members", "a function an object literal holds is no node: it is the code of the declaration the literal is written in, to which a call of it is linked, and a member of an interface it is given for"),
        ("added-members", "a member added at run time - Object.assign, X.prototype.y = value - that the compiler sees no declaration of"),
        new CodeGraphLimit("unread-outputs", "what a package of the repository gives through a file the graph does not read - what its build made (dist/index.d.ts), generated code kept out -, where neither a source map of one source, nor the outDir of the project that makes it, nor a reference or paths says which source it is of: marked, for the import and for each use, and linked to nothing. One of another checkout's, which a worktree with no node_modules of its own finds there, is linked to the tree's own file at that path") { Signs = [CodeGraphResolverMarks.Unplaced] },
        new CodeGraphLimit("library-tests", "a call in a test file of what a library gives - a member it adds to a framework's word (@effect/vitest's it.effect('adds', ...)), a function of its own - given a title and a function, in no test: nothing leads from it to a framework, so it is read as a test whose title is not told, and marked: all of its group or its file is run") { Signs = [TypeScriptBinder.LibraryTest] },
        ("test-helpers", "a test or a group made by what leads to no framework's and is not called so - a chain of calls (cases(...).it(...)), Gherkin's steps, a framework's word given to a file of another name with no import of it: not seen as a test. A call of the project's own that is given a title and a function, in a test file, is one where the compiler leads from it to a framework's, however many files up - a value made of it by extend keeps its title; what a function makes may be titled otherwise, so its group or its file is run - and so is one in no test the compiler tells nothing of; a test made in a function is listed by the titles written around it there and one code makes, and by none of those around where the function is called; a title code makes - a template's hole, a variable - is none; and a test of a framework not told here (Bun's, AVA's, TAP's) by no framework, where nothing else says one"),
        .. Unread,
    ];
}
