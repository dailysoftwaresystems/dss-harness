using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What JavaScript's implementation says for a change to be followed to the tests it affects: the paths its code makes,
/// the modules its calls name, what a runner lists each test by, what runs with the type or the file it is in, and where
/// code is found by no name a reference writes.
/// </summary>
public sealed class JavaScriptAffectedTests
{
    /// <summary>
    /// A path is what the code joins - by the calls of Node's <c>path</c> and <c>url</c>, by whatever name the file takes
    /// each, by <c>+</c>, by a template, and from the file's own directory as CommonJS, ECMAScript's modules and Bun name
    /// it - and each text of it is part of it and no name of its own.
    /// </summary>
    [Fact]
    public void APath_IsWhatTheCodeJoins_AndItsTextsAreNoNamesOfTheirOwn()
    {
        var extract = Read("src/io/load.mjs", """
            import * as path from 'path';
            import posix from 'path/posix';
            import { join, resolve as absolute, dirname } from 'node:path';
            import { fileURLToPath } from 'node:url';

            export function joined() {
              const a = path.join(__dirname, 'data', 'a.json');
              const b = absolute(__dirname, '../b.json');
              const c = join(dirname(fileURLToPath(import.meta.url)), 'c.json');
              const d = new URL('./d/d.json', import.meta.url);
              const e = fileURLToPath(new URL('../e.json', import.meta.url));
              const f = __dirname + '/f/' + 'f.json';
              const g = `${__dirname}/g/g.json`;
              const h = path.posix.normalize('h/../i/i.json');
              const j = posix.join('j', 'j.json');
              const k = new URL('k.json', import.meta.url).pathname;
              const l = import.meta.dirname + path.sep + 'l.json';
              const m = path.join(path.dirname(__filename), 'm.json');
              return `${import.meta.dir}/n/n.json`;
            }
            """);

        Assert.Equal(
            [
                Path("data/a.json", 7), Path("../b.json", 8), Path("c.json", 9), Path("d/d.json", 10), Path("../e.json", 11), Path("f/f.json", 12), Path("g/g.json", 13),
                Path("i/i.json", 14, beside: false), Path("j/j.json", 15, beside: false), Path("k.json", 16), Path("l.json", 17), Path("m.json", 18), Path("n/n.json", 19),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("data", true), ("a.json", true), ("../b.json", true), ("c.json", true), ("./d/d.json", true), ("../e.json", true), ("/f/", true), ("f.json", true),
                ("/g/g.json", true), ("h/../i/i.json", true), ("j", true), ("j.json", true), ("k.json", true), ("l.json", true), ("m.json", true), ("/n/n.json", true),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, bool beside = true) => new(names, line) { Node = "javascript:src/io/load.mjs.joined", Beside = beside };
    }

    /// <summary>
    /// An address is relative to another that names a directory - it ends with a separator, or with <c>.</c> or
    /// <c>..</c> - and else to the folder that is in.
    /// </summary>
    [Theory]
    [InlineData("new URL('b.json', new URL('a/', import.meta.url))", "a/b.json")]
    [InlineData("new URL('b.json', new URL('a/c', import.meta.url))", "a/b.json")]
    [InlineData("new URL('b.json', new URL('a/c/', import.meta.url)).href", "a/c/b.json")]
    [InlineData("new URL('../b.json', new URL('a/c/', import.meta.url))", "a/b.json")]
    [InlineData("new URL('b.json', new URL('.', import.meta.url))", "b.json")]
    [InlineData("new URL('b.json', new URL('..', import.meta.url))", "../b.json")]
    [InlineData("new URL('b.json', new URL('a/..', import.meta.url))", "b.json")]
    [InlineData("new URL('b.json', new URL('a..', import.meta.url))", "b.json")]
    public void AnAddress_IsRelativeToTheFolderOfAnother(string code, string names)
        => Assert.Equal([new ExtractPath(names, 1) { Beside = true }], Read("src/load.mjs", $"use({code});").Paths!.Select(path => path with { Node = null }));

    /// <summary>
    /// A value the reader does not see - a parameter, <c>process.cwd()</c> - is any folder before the first name, any names
    /// between two, and the rest of a name or every file after the last, in a template's hole as between two texts; and a
    /// path none of whose names is seen is none.
    /// </summary>
    [Fact]
    public void AValueNotSeen_BeforeBetweenAndAfterAPathsNames_IsAnyOfThem()
    {
        var extract = Read("lib/load.cjs", """
            const path = require('path');

            function computed(name, dir) {
              const a = path.join(dir, 'schemas', 'a.json');
              const b = `${process.cwd()}/b/b.json`;
              const c = 'data/' + name + '/c.json';
              const d = path.resolve(__dirname, 'd', `${name}.json`);
              const e = `logs/${name}`;
              const f = __dirname + `/${name}Test.js`;
              const g = path.join(__dirname, '..', 'g', name, 'g.json');
              const h = `${name}-${dir}`;
              return path.join(dir, name);
            }
            """);

        Assert.Equal(
            [
                Path("schemas/a.json", 4, open: true), Path("b/b.json", 5, open: true), Path("data", 6, within: "**/c.json"), Path("d", 7, beside: true, within: "**/*.json"),
                Path("logs", 8, within: "**"),
                Path(".", 9, beside: true, within: "**/*Test.js"), Path("../g", 10, beside: true, within: "**/g.json"),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("schemas", true), ("a.json", true), ("/b/b.json", true), ("data/", true), ("/c.json", true), ("d", true), (".json", true), ("logs/", true),
                ("/", true), ("Test.js", true), ("..", true), ("g", true), ("g.json", true), ("-", false),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, bool beside = false, string? within = null, bool open = false) => new(names, line) { Node = "javascript:lib/load.cjs.computed", Beside = beside, Within = within, Open = open };
    }

    /// <summary>
    /// A directory the code reads is everything in it - one no string names, its file's own, among them - and a pattern
    /// it looks for is what it matches, alone or in a list, by Node's calls, a glob library's and a bundler's; one a
    /// <c>!</c> begins leaves files out and names none, but for one whose <c>!</c> marks a group.
    /// </summary>
    [Fact]
    public void ADirectoryRead_AndAPatternLookedFor_AreWhatTheyHoldAndMatch()
    {
        var extract = Read("src/cases.mjs", """
            import fs from 'node:fs';
            import { readdir, glob as find } from 'node:fs/promises';
            import path from 'node:path';
            import fg from 'fast-glob';
            import { glob, globSync } from 'glob';
            import { globby } from 'globby';

            export async function listed(dir) {
              const a = fs.readdirSync(path.join(__dirname, 'cases'));
              const b = await readdir('b', { recursive: true });
              const c = await fs.promises.opendir('c/c');
              const d = find('d/*.sql');
              const e = fg.sync(['e/**/*.js', '!e/skip/*.js', '!(e).md']);
              const f = globSync('f/[ab].{png,jpg}');
              const g = await globby(`${dir}/g/*.yaml`);
              const h = await glob(path.join('h', '*.md'));
              const i = import.meta.glob('./i/*.vue');
              const j = require.context('./j', true);
              const k = fs.readdirSync(__dirname);
              return fs.opendirSync(import.meta.dirname, { recursive: true });
            }
            """);

        Assert.Equal(
            [
                Path("cases", 9, "**", beside: true), Path("b", 10, "**"), Path("c/c", 11, "**"), Path("d", 12, "*.sql"), Path("e", 13, "**/*.js"), Path(".", 13, "*.md"),
                Path("f", 14, "*.*"), Path("g", 15, "*.yaml", open: true), Path("h", 16, "*.md"), Path("i", 17, "*.vue"), Path("j", 18, "**"),
                Path(".", 19, "**", beside: true), Path(".", 20, "**", beside: true),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("cases", true), ("b", true), ("c/c", true), ("d/*.sql", true), ("e/**/*.js", true), ("!e/skip/*.js", false), ("!(e).md", true),
                ("f/[ab].{png,jpg}", true), ("/g/*.yaml", true), ("h", true), ("*.md", true), ("./i/*.vue", true), ("./j", true),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, string within, bool beside = false, bool open = false) => new(names, line) { Node = "javascript:src/cases.mjs.listed", Beside = beside, Within = within, Open = open };
    }

    /// <summary>
    /// What joins no path makes none, and leaves each text its own: an array's <c>join</c>, a value's <c>resolve</c>, a
    /// name no module binds, one another module binds, a pattern another library is given, text put together for a reader,
    /// an address, an element's attribute, and one text alone.
    /// </summary>
    [Fact]
    public void WhatMakesNoPath_LeavesEachTextItsOwn()
    {
        var extract = Read("src/other.mjs", """
            import { format } from './format.js';
            import { watch } from 'chokidar';

            export function other(names, queue) {
              const a = names.join(', ');
              const b = queue.resolve('b/b', 'b.json');
              const c = join('c', 'c.json');
              const d = format('d', 'd.json');
              const e = 'Hello ' + names + ', welcome';
              const f = 'http://example.com/' + names;
              const g = glob('g/*.js');
              const h = path.join('h', 'h.json');
              const i = watch('i/*.js');
              const j = <img src="./j/j.png" />;
              return readFileSync('k/k.json');
            }
            """);

        Assert.Null(extract.Paths);
        Assert.Equal(
            [
                (", ", false), ("b/b", false), ("b.json", false), ("c", false), ("c.json", false), ("d", false), ("d.json", false), ("Hello ", false), (", welcome", false),
                ("http://example.com/", false), ("g/*.js", false), ("h", false), ("h.json", false), ("i/*.js", false), ("./j/j.png", false), ("k/k.json", false),
            ],
            Joined(extract));
    }

    /// <summary>
    /// A file may make <c>__dirname</c> and <c>__filename</c> itself: where the value it gives one comes to exactly where it
    /// stands, as a module's does, they name it still; of anything else - the folder the code runs in, a directory above
    /// its own - they are values that are not seen, and a path they begin may begin anywhere, so the file it names is
    /// found by how the path ends and never only beside the file.
    /// </summary>
    [Theory]
    [InlineData("const __filename = fileURLToPath(import.meta.url);\nconst __dirname = path.dirname(__filename);", true)]
    [InlineData("const __dirname = fileURLToPath(new URL('.', import.meta.url));\n", true)]
    [InlineData("const __dirname: string = path.dirname(fileURLToPath(import.meta.url));\n", true)]
    [InlineData("const __dirname = path.resolve();\n", false)]
    [InlineData("const __dirname = '.';\n", false)]
    [InlineData("const __dirname = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');\n", false)]
    [InlineData("const __dirname = fileURLToPath(new URL('..', import.meta.url));\n", false)]
    [InlineData("const __dirname = path.dirname(path.dirname(fileURLToPath(import.meta.url)));\n", false)]
    [InlineData("const __filename = fileURLToPath(new URL('..', import.meta.url));\nconst __dirname = path.dirname(__filename);", false)]
    [InlineData("let __dirname;\n", false)]
    public void TheNamesOfTheFilesOwnDirectory_NameItOnlyWhereTheyAreMadeOfWhereItIs(string made, bool own)
    {
        var extract = Read("src/where.mjs", $$"""
            import path from 'path';
            import { fileURLToPath } from 'url';
            {{made}}
            export const a = path.join(__dirname, 'data/a.json');
            """);

        Assert.Equal([new ExtractPath("data/a.json", 5) { Node = "javascript:src/where.mjs.a", Beside = own, Open = !own }], extract.Paths);
    }

    /// <summary>
    /// Where a statement ends is found once for the file, however many declarations stand in one left open: they are read
    /// in work linear in how many they are - the tokens looked at - where one that looked for the end of each would read
    /// the rest again for each. What one of them declares by a <c>require</c> is imported once.
    /// </summary>
    [Fact]
    public void AStatementLeftOpen_IsReadOnce_HoweverManyDeclarationsItHolds()
    {
        static string Text(int many) => "import path from 'path';\n" + string.Concat(Enumerable.Repeat("const __dirname = await\n", many)) + "other();\nexport const a = path.join(__dirname, 'a.json');\n";

        LinearWork.Holds(many => () => new JavaScriptExtractor().Extract(new CodeFileInput("src/where.mjs", Text(many))), 200);

        Assert.Equal([new ExtractPath("a.json", 203) { Node = "javascript:src/where.mjs.a", Open = true }], new JavaScriptExtractor().Extract(new CodeFileInput("src/where.mjs", Text(200))).Paths);
        Assert.Equal(
            [("./data.js", "data")],
            Read("src/open.js", "const first = await\nconst second = 1, data = require('./data.js');\n").Imports.Select(import => (import.Target, import.Prefix)));
    }

    /// <summary>
    /// The declarations of one line that leaves out what ends each are each read up to the next, in work linear in how
    /// many they are - the tokens looked at - where reading each to the line's end would read the later declarators of
    /// all that follow it again; a later declarator after one is still read.
    /// </summary>
    [Fact]
    public void DeclarationsOfOneLineLeftOpen_AreEachReadUpToTheNext()
    {
        LinearWork.Holds(many => () => new JavaScriptExtractor().Extract(new CodeFileInput("src/many.js", string.Concat(Enumerable.Range(0, many).Select(at => $"const a{at} = {at}, b{at} = {at} ")) + "\n")), 200);
        Assert.Equal(
            [("./m.js", "m")],
            Read("src/open.js", "const first = 1 const second = 2, m = require('./m.js')\n").Imports.Select(import => (import.Target, import.Prefix)));
    }

    /// <summary>
    /// What each <c>__dirname</c> a file declares is given is worked out no further than its value is seen: the declarations
    /// of one statement left open are read in work linear in how many they are, where working each one's value out to the
    /// statement's end would read the rest of the statement again for each.
    /// </summary>
    [Fact]
    public void ManyDeclarationsOfTheFilesDirectory_InOneStatementLeftOpen_AreReadInLinearWork()
    {
        static string Text(int many) => "import path from 'path';\n" + string.Concat(Enumerable.Repeat("const __dirname = await\n", many)) + "other();\nexport const a = path.join(__dirname, 'a.json');\n";

        LinearWork.Holds(many => () => new JavaScriptExtractor().Extract(new CodeFileInput("src/where.mjs", Text(many))), 200);

        Assert.Equal([new ExtractPath("a.json", 203) { Node = "javascript:src/where.mjs.a", Open = true }], new JavaScriptExtractor().Extract(new CodeFileInput("src/where.mjs", Text(200))).Paths);
    }

    /// <summary>A module one function loads gives its calls by the names that function takes them by, as an import of the file does.</summary>
    [Fact]
    public void AModuleAFunctionLoads_GivesItsCallsByTheNamesItTakesThemBy()
    {
        var extract = Read("src/load.mjs", """
            export async function load() {
              const path = await import('node:path');
              const { readdirSync: list } = require('fs');
              return list(path.join('plugins', 'all'));
            }
            """);

        Assert.Equal([new ExtractPath("plugins/all", 4) { Node = "javascript:src/load.mjs.load", Within = "**" }], extract.Paths);
    }

    /// <summary>
    /// A module code loads is imported, and what that code takes of it used - each name of the pattern it is declared by
    /// or that <c>then</c>'s function takes, the member read of it, and what it exports by default where it is taken whole
    /// - through an import by a prefix no name of the code is; one a statement of its own loads, for what that does, gives
    /// no name. Linked, each is an edge to what it takes, and to nothing else the module declares.
    /// </summary>
    [Fact]
    public void AModuleCodeLoads_IsImported_AndWhatTheCodeTakesOfItUsed()
    {
        var extract = Read("src/app.js", """
            export async function open() {
              const { charge, refund: undo } = await import('./pay.js');
              const cart = await import('./cart.js');
              (await import('./tax.js')).rate();
              import('./log.js').then(({ write }) => write());
              await import('./side.js');
              const view = lazy(() => import('./View.jsx'));
              const { ...rest } = require('./rest.js');
              return require('./old.js').run(charge(), undo(), cart);
            }
            """);

        Assert.Equal(
            [
                ("./pay.js", null, 0, false), ("./pay.js", "'./pay.js'", null, false), ("./cart.js", null, 0, false), ("./cart.js", "'./cart.js'", null, false),
                ("./tax.js", null, 0, false), ("./tax.js", "'./tax.js'", null, false), ("./log.js", null, 0, false), ("./log.js", "'./log.js'", null, false),
                ("./side.js", null, 0, false), ("./View.jsx", null, 0, false), ("./View.jsx", "'./View.jsx'", null, false),
                ("./rest.js", null, 0, false), ("./rest.js", "'./rest.js'", null, false), ("./old.js", null, 0, false), ("./old.js", "'./old.js'", null, false),
            ],
            extract.Imports.Select(import => (import.Target, import.Prefix, import.Show?.Count, import.Export)));
        Assert.Equal(
            [
                ("charge", "'./pay.js'", 2), ("refund", "'./pay.js'", 2), ("default", "'./cart.js'", 3), ("rate", "'./tax.js'", 4), ("write", "'./log.js'", 5),
                ("default", "'./View.jsx'", 7), ("default", "'./rest.js'", 8), ("run", "'./old.js'", 9),
            ],
            Taken(extract));

        var linked = Link(
            ("src/app.js", "export async function open() {\n  const { charge } = await import('./pay.js');\n  const Cart = await import('./cart.js');\n}"),
            ("src/pay.js", "export function charge() {}\nexport function refund() {}\nexport default function pay() {}"),
            ("src/cart.js", "export default class Cart {}\nexport function other() {}"));

        Assert.Equal(
            [("javascript:src/app.js.open", "javascript:src/pay.js.charge", 2), ("javascript:src/app.js.open", "javascript:src/cart.js.Cart", 3)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).OrderBy(edge => edge.Line).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// A module a runner's mock names, or a resolve does, is imported, and what is taken of one that answers it used; a
    /// mock given its module alone reads the one kept beside that in <c>__mocks__</c>, whatever its extension - a package's
    /// is kept elsewhere; and a <c>mock</c> of anything else names none.
    /// </summary>
    [Fact]
    public void AModuleAMockOrAResolveNames_IsImported_AndAMockKeptBesideItRead()
    {
        var extract = Read("test/shop.test.mjs", """
            jest.mock('./pay.js');
            vi.mock('./tax.js', () => ({ rate: 1 }));
            vi.doMock('../src/lib/log.js');
            mock.module('./fees.js', {});
            const actual = jest.requireActual('./cart.js');
            const data = require.resolve('./data.json');
            const page = import.meta.resolve('./page.html');

            test('reads', async () => {
              const { one } = await vi.importActual('./one.js');
              jest.mock('lodash');
              other.mock('./none.js');
            });
            """);

        Assert.Equal(
            ["./pay.js", "./tax.js", "../src/lib/log.js", "./fees.js", "./cart.js", "./data.json", "./page.html", "./one.js", "lodash"],
            extract.Imports.Where(import => import is { Prefix: null, Fallback: false, Show.Count: 0 }).Select(import => import.Target));
        Assert.Equal([("default", "'./cart.js'", 5), ("one", "'./one.js'", 10)], Taken(extract));
        Assert.Equal([Kept("__mocks__", 1, "pay.*"), Kept("../src/lib/__mocks__", 3, "log.*")], extract.Paths);

        static ExtractPath Kept(string names, int line, string within) => new(names, line) { Node = "javascript:test/shop.test.mjs.(module)", Beside = true, Within = within };
    }

    /// <summary>
    /// A blank string names nothing: no module is imported by one, and one that code loads is a module it computes; no
    /// name is taken of a module by one; and a member it is called or read by is one the code computes.
    /// </summary>
    [Fact]
    public void ABlankString_NamesNoModule_AndNoMember()
    {
        const string Text = """
            import ' ';
            import none from '  ';
            export * from ' ';
            export function go(table) {
              const { ' ': x } = require('./a.js');
              table[' ']();
              require.resolve(' ');
              import(' ');
              require('');
              return table[' '];
            }
            jest.mock(' ');
            """;

        var extract = Read("test/blank.test.mjs", Text);

        Assert.Equal([("./a.js", null, 0)], extract.Imports.Select(import => (import.Target, import.Prefix, import.Show?.Count)));
        Assert.Equal(
            [(6, JsReading.FunctionValue), (8, JsReading.ComputedImport), (9, JsReading.ComputedImport), (10, JsReading.ComputedRead)],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Kind)));
        Assert.Null(extract.Problem("javascript", CodeFileText.Lines(Text).Count));
    }

    /// <summary>What a string names is held as whole text, whatever its escapes say: a module, a name taken of one, a member called and one declared.</summary>
    [Fact]
    public void WhatAStringNames_IsWholeText()
    {
        const string Text = """
            import './@.js';
            import { '@' as half } from './whole.js';

            export class Cart {
              '@'() {}
            }

            export function go(table) {
              return table['@']();
            }
            """;

        var written = Text.Replace("@", "\\uD83D", StringComparison.Ordinal);
        var whole = ((char)0xFFFD).ToString();
        var extract = Read("src/half.mjs", written);

        Assert.Equal(
            [($"./{whole}.js", null, ""), ("./whole.js", "half", whole)],
            extract.Imports.Select(import => (import.Target, import.Prefix, string.Join(' ', import.Show ?? []))));
        Assert.Equal([whole], extract.Nodes.Where(node => node.SubKind == "method").Select(node => node.Name));
        Assert.Equal([whole], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => reference.Name));
        Assert.Null(extract.Problem("javascript", CodeFileText.Lines(written).Count));
    }

    /// <summary>
    /// The snapshots a test's assertion compares with are read by it, where each framework keeps them beside its file by
    /// default, each once for each test; one written in the code or named by it is none of those, nor is anything in a file
    /// that is no test's.
    /// </summary>
    [Fact]
    public void ASnapshotAnAssertionComparesWith_IsReadByItsTest()
    {
        const string Text = """
            test('draws', async ({ page }) => {
              expect(one).toMatchSnapshot();
              expect(two).toThrowErrorMatchingSnapshot();
              await expect(page).toHaveScreenshot('page.png');
              expect(image).toMatchImageSnapshot();
            });
            test('writes', (t) => { t.assert.snapshot(value); });
            test('compares', async () => {
              expect(three).toMatchInlineSnapshot(`x`);
              await expect(four).toMatchFileSnapshot('./four.txt');
            });
            """;

        Assert.Equal(
            [
                Kept("draws", "__snapshots__/cart.test.mjs.snap", 2), Kept("draws", "cart.test.mjs-snapshots", 2, "**"), Kept("draws", "__screenshots__/cart.test.mjs", 4, "**"),
                Kept("draws", "__image_snapshots__", 5, "**"), Kept("writes", "cart.test.mjs.snapshot", 7),
            ],
            Read("src/cart.test.mjs", Text).Paths);
        Assert.Null(Read("src/cart.mjs", Text).Paths);

        static ExtractPath Kept(string test, string names, int line, string? within = null) => new(names, line) { Node = $"javascript:src/cart.test.mjs.'{test}'", Beside = true, Within = within };
    }

    /// <summary>
    /// A test is listed by its own title, a string's value, strings joined or a template with no code, and by those of the
    /// groups around it - none for a title code makes - with whether its own table or a group's makes several of it, as
    /// its call's every form says; a group and a hook are listed by nothing.
    /// </summary>
    [Fact]
    public void ATest_IsListedByItsTitlesAndItsCases_AndNoGroupIs()
    {
        const string Text = """
            jest.setTimeout(100);

            describe('Cart', () => {
              beforeEach(() => { reset(); });
              it('adds "one" \u0041', () => {});
              it.only('joins ' + "two", () => {});
              test(`plain`, () => {});
              it(`with ${hole}`, () => {});
              it.each([[1, 2]])('sums %i', (a) => {});
              test.each`
                a
                ${1}
              `('multiplies $a', ({ a }) => {});
              it.todo('later');
              xit('skipped', () => {});
              describe.each(kinds)('kind %s', () => {
                it('holds', () => {});
              });
              describe(title(), () => {
                it('is within', () => {});
              });
            });
            """;
        var extract = Read("test/cart.test.mjs", Text);

        Assert.Equal(
            [
                Row("'adds \"one\" \\u0041'", "adds \"one\" A"), Row("'joins ' + \"two\"", "joins two"), Row("`plain`", "plain"), Row("`with ${hole}`", null),
                Row("'sums %i'", "sums %i", cases: true), Row("'multiplies $a'", "multiplies $a", cases: true), Row("'later'", "later"), Row("'skipped'", "skipped"),
                Row("'kind %s'.'holds'", "holds", "Cart > kind %s", cases: true), Row("title().'is within'", "is within", "Cart > ?"),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(["'Cart'", "'kind %s'", "title()"], extract.Nodes.Where(node => node is { Test: true, Listed: null }).Select(node => node.Name));
        Assert.Null(extract.Problem("javascript", CodeFileText.Lines(Text).Count));

        static RunnerTestRow Row(string id, string? name, string groups = "Cart", bool cases = false)
            => new($"javascript:test/cart.test.mjs.'Cart'.{id}", CodeTestFrameworks.Jest, name, groups, Cases: cases);
    }

    /// <summary>
    /// A test made in a function its caller calls - one a function declares, a local function's, an arrow's kept in a value
    /// - is run in the groups the caller is in, which no text says: it is listed by the titles written around it there and
    /// one code makes, so a runner that names a test by its titles takes it for any, and a group made so lists what it holds
    /// so. One made in the function a test or a group is given, or a list's repeat is, stands where it is written. One a
    /// function declares refers to the function, and is run with it, so what reaches the test leads on to the function and
    /// to whatever calls it. A script's function is the script's global, and a test it makes is named under it, as a Pest
    /// function's is.
    /// </summary>
    [Fact]
    public void ATestMadeInAFunctionItsCallerCalls_IsListedInTheGroupsTheCallerMakes()
    {
        const string Frameworks = "jest,vitest,mocha,jasmine,cypress";
        const string Text = """
            function behavesLikeAStack() {
              it('pushes', () => {});
              describe('when empty', () => {
                it('is empty', () => {});
              });
            }

            describe('Array', () => {
              function shared() {
                it('pops', () => {});
              }
              const peeks = () => it('peeks', () => {});
              shared();
              peeks();
              behavesLikeAStack();
              ['a', 'b'].forEach((name) => {
                it('each', () => {});
              });
              it('sizes', function () {});
              describe('List', async () => {
                shared();
              });
            });
            """;
        var extract = Read("test/stack.test.js", Text);
        const string Stack = "javascript:behavesLikeAStack";

        Assert.Equal(
            [
                new($"{Stack}.'pushes'", Frameworks, "pushes", "?"), new($"{Stack}.'when empty'.'is empty'", Frameworks, "is empty", "? > when empty"),
                Row("'Array'.'each'", "each", "Array", cases: true), Row("'Array'.'peeks'", "peeks", "Array > ?"), Row("'Array'.'pops'", "pops", "Array > ?"),
                Row("'Array'.'sizes'", "sizes", "Array"),
            ],
            RunnerTestRow.Of(extract).OrderBy(row => row.Id, StringComparer.Ordinal));
        Assert.Equal([$"{Stack}.'pushes'", $"{Stack}.'when empty'"], extract.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.Equal(
            [($"{Stack}.'pushes'", 2), ($"{Stack}.'when empty'", 3)],
            Link(("test/stack.test.js", Text)).Edges.Where(edge => edge is { Kind: CodeEdgeKinds.References } && edge.To == Stack).Select(edge => (edge.From, edge.Line)).Order());
        Assert.Null(extract.Problem("javascript", CodeFileText.Lines(Text).Count));

        static RunnerTestRow Row(string id, string name, string groups, bool cases = false)
            => new($"javascript:test/stack.test.js.{id}", Frameworks, name, groups, Cases: cases);
    }

    /// <summary>A test made by a framework's global, in a file that shows no sign of one, is of each framework that gives that name.</summary>
    [Fact]
    public void ATestAGlobalMakes_IsOfEachFrameworkThatGivesIt()
        => Assert.Equal(
            [
                ("it", "jest,vitest,mocha,jasmine,cypress"), ("test", "jest,vitest,mocha"), ("specify", "mocha,cypress"), ("fit", "jest,jasmine"),
                ("xit", "jest,mocha,jasmine,cypress"), ("xtest", "jest"), ("xspecify", "mocha,cypress"),
            ],
            RunnerTestRow.Of(Read("test/all.js", """
                suite('all', () => {
                  it('it', () => {});
                  test('test', () => {});
                  specify('specify', () => {});
                  fit('fit', () => {});
                  xit('xit', () => {});
                  xtest('xtest', () => {});
                  xspecify('xspecify', () => {});
                });
                """)).Select(row => (row.Name!, row.Frameworks)));

    /// <summary>
    /// A test of a file that imports nothing - a script, as jest, vitest and mocha run one - is its file's, as a module's
    /// is: two files' tests of one description are two, each in its own file, and a change of one reaches it alone.
    /// </summary>
    [Fact]
    public void AScriptsTest_IsItsFiles_AsAModulesIs()
    {
        var tree = AffectedTree.Of(("a.test.js", "test('adds', () => {});\n"), ("sub/a.test.js", "test('adds', () => {});\n"));

        var sub = Assert.Single(tree.Affected(new GraphAffecting("sub/a.test.js")).Tests);
        var top = Assert.Single(tree.Affected(new GraphAffecting("a.test.js")).Tests);

        Assert.Equal(("javascript:sub/a.test.js.'adds'", "sub/a.test.js"), (sub.Id, sub.Path));
        Assert.Equal(("javascript:a.test.js.'adds'", "a.test.js"), (top.Id, top.Path));
    }

    /// <summary>
    /// A file is one a runner takes, whose frameworks' globals make its tests, by its own name, as any of them tells one,
    /// or by a directory of tests around it, and by neither where a name only holds such a word.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="takes">Whether its globals make tests.</param>
    [Theory]
    [InlineData("src/a.test.js", true)]
    [InlineData("src/a.Spec.js", true)]
    [InlineData("src/a.cy.js", true)]
    [InlineData("src/test.js", true)]
    [InlineData("src/test-a.js", true)]
    [InlineData("src/a-test.js", true)]
    [InlineData("src/a_test.js", true)]
    [InlineData("src/cartSpec.js", true)]
    [InlineData("test/a.js", true)]
    [InlineData("tests/a.js", true)]
    [InlineData("src/__tests__/a.js", true)]
    [InlineData("spec/a.js", true)]
    [InlineData("specs/a.js", true)]
    [InlineData("e2e/a.js", true)]
    [InlineData("cypress/a.js", true)]
    [InlineData("src/a.js", false)]
    [InlineData("src/latest.js", false)]
    [InlineData("src/testing/a.js", false)]
    public void AFileARunnerTakes_IsToldByItsNameOrItsDirectory(string path, bool takes)
        => Assert.Equal(takes, RunnerTestRow.Of(Read(path, "it('a', () => {});")).Count > 0);

    /// <summary>
    /// Where no import gives a test's name, what the file shows signs of tells its frameworks apart: an import of one,
    /// what it reads by a name one gives - unless it gives the name to something else - and its own name and directory.
    /// A test built by the project is of each framework shown, and where none is, of those whose tests take fixtures by
    /// name, where its tests do, else of none.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="text">Its text, which makes one test.</param>
    /// <param name="frameworks">The test's frameworks.</param>
    [Theory]
    [InlineData("test/a.js", "jest.mock('x');\nit('a', () => {});", "jest")]
    [InlineData("test/a.js", "vi.fn();\nit('a', () => {});", "vitest")]
    [InlineData("test/a.js", "jasmine.createSpy();\nit('a', () => {});", "jest,jasmine")]
    [InlineData("test/a.js", "jasmine.createSpy();\ntest('a', () => {});", "jest")]
    [InlineData("test/a.js", "it('a', () => { cy.visit('/'); });", "cypress")]
    [InlineData("test/a.js", "test('a', () => { cy.visit('/'); });", "jest,vitest,mocha")]
    [InlineData("test/a.js", "const cy = graph();\nit('a', () => { cy.add(1); });", "jest,vitest,mocha,jasmine,cypress")]
    [InlineData("test/a.js", "import { expect } from 'vitest';\nit('a', () => {});", "vitest")]
    [InlineData("src/a.cy.js", "it('a', () => {});", "cypress")]
    [InlineData("cypress/e2e/a.js", "it('a', () => {});", "cypress")]
    [InlineData("test/a.js", "import { test } from './fixtures.js';\ntest('a', async ({ page }) => {});", "vitest,playwright")]
    [InlineData("test/a.js", "import { test } from './fixtures.js';\ntest('a', async () => {});", "")]
    [InlineData("test/a.js", "import { test } from './fixtures.js';\ntest.use({ locale: 'en' });\ntest('a', async () => {});", "playwright")]
    [InlineData("test/a.js", "import { test as base } from 'vitest';\nconst test = base.extend({ db: open });\ntest('a', ({ db }) => {});", "vitest")]
    public void ATestsFrameworks_AreThoseItsFileShowsSignsOf(string path, string text, string frameworks)
        => Assert.Equal(("a", frameworks), Assert.Single(RunnerTestRow.Of(Read(path, text)).Select(row => (row.Name, row.Frameworks))));

    /// <summary>
    /// A test made by the name an import of a framework gives is that framework's alone, in a file of any name, whatever
    /// the file calls it - a test written beside what it tests, in Vitest's own block, among them - where a global makes
    /// one in a test file alone.
    /// </summary>
    /// <param name="text">A file's text, which makes one test.</param>
    /// <param name="framework">The test's framework.</param>
    [Theory]
    [InlineData("import { test } from 'node:test';\ntest('a', () => {});", "node")]
    [InlineData("import check from 'node:test';\ncheck('a', () => {});", "node")]
    [InlineData("const check = require('node:test');\ncheck('a', () => {});", "node")]
    [InlineData("const { it } = require('node:test');\nit('a', () => {});", "node")]
    [InlineData("import { it as spec } from '@jest/globals';\nspec('a', () => {});", "jest")]
    [InlineData("import { test } from 'vitest';\ntest('a', () => {});", "vitest")]
    [InlineData("import { test } from '@playwright/experimental-ct-react';\ntest('a', () => {});", "playwright")]
    [InlineData("import { specify } from 'mocha';\nspecify('a', () => {});", "mocha")]
    [InlineData("import { it } from 'jasmine-core';\nit('a', () => {});", "jasmine")]
    [InlineData("if (import.meta.vitest) {\n  const { it } = import.meta.vitest;\n  it('a', () => {});\n}", "vitest")]
    [InlineData("import { expect } from 'vitest';\nit('a', () => {});", null)]
    public void ATestAnImportsNameMakes_IsThatFrameworks_InAnyFile(string text, string? framework)
        => Assert.Equal(
            framework is null ? "" : $"a of {framework}",
            string.Join(", ", RunnerTestRow.Of(Read("src/check.js", text)).Select(row => $"{row.Name} of {row.Frameworks}")));

    /// <summary>
    /// A test in a Node test, made by the context that is given, is listed below it, however deep; a <c>test</c> of any
    /// other value, given no function, makes none.
    /// </summary>
    [Fact]
    public void ANodeTestsSubtest_IsListedBelowIt()
    {
        var extract = Read("test/run.mjs", """
            import test from 'node:test';

            test('outer', async (t) => {
              await t.test('inner', async (u) => {
                await u.test('deep', () => {});
              });
              await t.test(`made ${name}`, () => {});
              const pattern = /x/;
              pattern.test('text');
            });
            """);

        Assert.Equal(
            [
                new RunnerTestRow("javascript:test/run.mjs.'outer'", CodeTestFrameworks.Node, "outer"),
                new RunnerTestRow("javascript:test/run.mjs.'outer'.'inner'", CodeTestFrameworks.Node, "inner", "outer"),
                new RunnerTestRow("javascript:test/run.mjs.'outer'.'inner'.'deep'", CodeTestFrameworks.Node, "deep", "outer > inner"),
                new RunnerTestRow("javascript:test/run.mjs.'outer'.`made ${name}`", CodeTestFrameworks.Node, null, "outer"),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(4, extract.Nodes.Count(node => node.Test));
    }

    /// <summary>
    /// Playwright's tests carry the tags their titles and their options write, and their groups', each once; a group with
    /// no title is listed by nothing, so a test in it is listed as one beside it; and none of its other calls makes a test
    /// - a hook, a step, a configuration, a mark on the file or on the test it is in - nor does a method named as one.
    /// </summary>
    [Fact]
    public void APlaywrightTest_CarriesItsTags_AndNoOtherCallOfItsTestMakesOne()
    {
        var extract = Read("e2e/cart.spec.js", """
            import { test, expect } from '@playwright/test';

            test.beforeEach(async ({ page }) => { await open(page); });
            test.describe.configure({ mode: 'parallel' });
            test.skip(isMac, 'why');
            test.skip(({ browserName }) => browserName === 'webkit', 'why');

            test.describe('Cart @cart', { tag: '@group' }, () => {
              test('pays @smoke now', { tag: ['@fast', '@smoke'] }, async ({ page }) => {
                test.fixme(true, 'soon');
                await test.step('step', async () => { click(); });
              });
              test.skip('skipped', async () => {});
            });
            test.describe.serial('Order', () => { test('ships', async () => {}); });
            test.describe(() => { test('bare', async () => {}); });
            const helpers = { test(name) { return name; } };
            """);

        Assert.Equal(
            [
                Row("'Cart @cart'.'pays @smoke now'", "pays @smoke now", "Cart @cart", "@cart,@group,@smoke,@fast"),
                Row("'Cart @cart'.'skipped'", "skipped", "Cart @cart", "@cart,@group"),
                Row("'Order'.'ships'", "ships", "Order"),
                Row("'bare'", "bare"),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(["'Cart @cart'", "'Order'"], extract.Nodes.Where(node => node is { Test: true, Listed: null }).Select(node => node.Name));

        static RunnerTestRow Row(string id, string name, string? groups = null, string? tags = null)
            => new($"javascript:e2e/cart.spec.js.{id}", CodeTestFrameworks.Playwright, name, groups, Tags: tags);
    }

    /// <summary>
    /// A title that names a class or a function, or reads its <c>name</c>, is that name: one the file declares, and a
    /// class an import takes by its own - a default may have another, and an imported value is none. A string's escapes
    /// are read and an empty one is no title, and a test that is only a function is listed by the function's name.
    /// </summary>
    [Fact]
    public void ATitle_IsAStringsValue_OrTheNameOfTheClassOrFunctionItNames()
    {
        const string Text = """
            import { Cart, MAX, helper } from '../src/cart.js';
            import Default from '../src/default.js';

            class Local {}
            function local() {}
            const value = 'v';

            describe(Cart, () => { it('a', () => {}); });
            describe(Cart.name, () => { it('b', () => {}); });
            describe(Local.name, () => { it('c', () => {}); });
            describe(local, () => { it('d', () => {}); });
            describe(Default, () => { it('e', () => {}); });
            describe(MAX, () => { it('f', () => {}); });
            describe(helper, () => { it('g', () => {}); });
            describe(value, () => { it('h', () => {}); });
            describe(Cart.title, () => { it('i', () => {}); });
            it('line\r\nbreak \x41', () => {});
            it('', () => {});
            it(function named() {});
            it(() => {});
            """;
        var extract = Read("test/titles.test.mjs", Text);

        Assert.Equal(
            [
                ("a", "Cart"), ("b", "Cart"), ("c", "Local"), ("d", "local"), ("e", "?"), ("f", "?"), ("g", "?"), ("h", "?"), ("i", "?"),
                ("line\nbreak A", null), (null, null), ("named", null), (null, null),
            ],
            RunnerTestRow.Of(extract).Select(row => (row.Name, row.Groups)));
        Assert.Null(extract.Problem("javascript", CodeFileText.Lines(Text).Count));
    }

    /// <summary>A test or a group made in a loop, or in what each item of a list is given to, may be several; one made after it is one.</summary>
    [Fact]
    public void ATestMadeInALoop_HasSeveralCases()
        => Assert.Equal(
            [("for", true), ("each", true), ("while", true), ("comma", true), ("do", true), ("map", true), ("in", true), ("within", true), ("after", false)],
            RunnerTestRow.Of(Read("test/loops.js", """
                for (const kind of kinds) { test('for', () => {}); }
                kinds.forEach((kind) => { test('each', () => {}); });
                while (next()) test('while', () => {});
                while (next()) log(), test('comma', () => {});
                do { test('do', () => {}); } while (more());
                kinds.map(kind => test('map', () => {}));
                for (const kind of kinds) {
                  describe('group', () => { it('in', () => {}); });
                }
                describe('all', () => {
                  for (const one of ones) test('within', () => {});
                  test('after', () => {});
                });
                """)).Select(row => (row.Name!, row.Cases)));

    /// <summary>
    /// A test made by a name the file takes from its project uses what that name is, whose fixtures it runs, so a change of
    /// them reaches it; a word other code uses too, taken from the project, makes no test.
    /// </summary>
    [Fact]
    public void ATestTheProjectsOwnNameMakes_UsesIt_AndAWordOtherCodeUsesMakesNone()
    {
        const string Text = """
            import { test } from './fixtures.js';
            import { fit } from './model.js';

            fit('data', () => {});
            test('pays', async ({ page }) => {});
            """;
        var extract = Read("e2e/pay.spec.js", Text);
        var test = "javascript:e2e/pay.spec.js.'pays'";

        Assert.Equal([test], extract.Nodes.Where(node => node.Test).Select(node => node.Id.Whole()));
        Assert.Equal([(test, 5)], extract.References.Where(reference => reference is { Kind: CodeEdgeKinds.Uses, Name: "test" }).Select(reference => (reference.From.Whole(), reference.Line)));

        var linked = Link(
            ("e2e/pay.spec.js", Text),
            ("e2e/fixtures.js", "import { test as base } from '@playwright/test';\nexport const test = base.extend({ page: open });\n"));

        Assert.Equal(
            [(test, "javascript:e2e/fixtures.js.test", 5)],
            linked.Edges.Where(edge => edge.To == "javascript:e2e/fixtures.js.test" && edge.Kind != CodeEdgeKinds.Contains).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// A hook makes no node: what it calls is the group's it stands in, so a change of it reaches the group and each test
    /// in it, and at the file's top the node's of the file's top, which is the whole file's.
    /// </summary>
    [Fact]
    public void AHooksCode_IsItsGroups_AndAtTheFilesTopTheFiles()
    {
        const string Text = """
            import { reset, open, close } from '../src/db.js';

            beforeAll(() => { open(); });

            describe('Cart', () => {
              beforeEach(() => { reset(); });
              it('adds', () => {});
            });

            afterAll(() => close());
            """;
        var extract = Read("test/cart.test.js", Text);

        Assert.Equal(["(module)"], extract.Nodes.Where(node => node.Top).Select(node => node.Name));
        Assert.Equal(["'Cart'", "'adds'"], extract.Nodes.Where(node => node.Test).Select(node => node.Name));

        var linked = Link(("test/cart.test.js", Text), ("src/db.js", "export function reset() {}\nexport function open() {}\nexport function close() {}\n"));

        Assert.Equal(
            [
                ("javascript:test/cart.test.js.(module)", "javascript:src/db.js.open"), ("javascript:test/cart.test.js.'Cart'", "javascript:src/db.js.reset"),
                ("javascript:test/cart.test.js.(module)", "javascript:src/db.js.close"),
            ],
            linked.Edges.Where(edge => edge.From.StartsWith("javascript:test/", StringComparison.Ordinal) && edge.To.StartsWith("javascript:src/db.js.", StringComparison.Ordinal))
                .OrderBy(edge => edge.Line).Select(edge => (edge.From, edge.To)).Distinct());
    }

    /// <summary>
    /// What a file's top does outside its declarations - a registration, a call that is given a declaration - is a node of
    /// its own, so what it names is reached from the file; a file that only declares has none.
    /// </summary>
    [Fact]
    public void WhatAFilesTopDoes_IsANodeThatReachesWhatItNames()
    {
        var linked = Link(
            ("src/app.mjs", "import { guard, Cart, open } from './parts.js';\napp.use(guard);\ncustomElements.define('x-cart', Cart);\nopen();\n"),
            ("src/parts.js", "export function guard() {}\nexport class Cart {}\nexport function open() {}\n"));

        Assert.Equal(
            [
                ("javascript:src/app.mjs.(module)", "javascript:src/parts.js.guard", CodeEdgeKinds.Uses, 2), ("javascript:src/app.mjs.(module)", "javascript:src/parts.js.Cart", CodeEdgeKinds.Uses, 3),
                ("javascript:src/app.mjs.(module)", "javascript:src/parts.js.open", CodeEdgeKinds.Calls, 4),
            ],
            linked.Edges.Where(edge => edge.To.StartsWith("javascript:src/parts.js.", StringComparison.Ordinal) && edge.Kind != CodeEdgeKinds.Contains && edge.From.StartsWith("javascript:", StringComparison.Ordinal))
                .OrderBy(edge => edge.Line).Select(edge => (edge.From, edge.To, edge.Kind, edge.Line)));
        Assert.DoesNotContain(Read("src/parts.js", "export function guard() {}\nexport class Cart {}\n").Nodes, node => node.Top);
    }

    /// <summary>
    /// What runs as its type is made, or its file loaded, is marked so: a constructor and a field's value, what a CommonJS
    /// file exports whole, a wrapper's body, and what a Backbone object's constructor calls - and neither a field given
    /// none, one given a function, nor a variable of a file's top. A static block is its type's own code.
    /// </summary>
    [Fact]
    public void WhatRunsWithItsTypeOrItsFile_IsMarked()
    {
        var types = Read("src/cart.mjs", """
            export class Cart extends Base {
              static rate = load();
              lines = [];
              label;
              scale = (by) => by;
              static { register(Cart); }
              constructor(items) { super(items); }
              total() { return 1; }
            }
            """);

        Assert.Equal(["rate", "lines", "constructor"], WithHolder(types));
        Assert.Equal("javascript:src/cart.mjs.Cart", Assert.Single(types.References, reference => reference.Name == "register").From.Whole());
        Assert.Equal(["default"], WithHolder(Read("lib/app.cjs", "exports.extra = make();\nmodule.exports.more = make();\nmodule.exports = create({ a: 1 });\n")));
        Assert.Empty(WithHolder(Read("src/values.mjs", "const shared = make();")));
        Assert.Equal(["(wrapper 1:2)"], WithHolder(Read("public/page.js", "(function () { run(); })();\n")));
        Assert.Equal(["initialize"], WithHolder(Read("lib/view.js", "var View = Backbone.View.extend({\n  initialize: function () {},\n  render() {}\n});\n")));

        static IEnumerable<string> WithHolder(FileExtract extract) => extract.Nodes.Where(node => node.WithHolder).Select(node => node.Name);
    }

    /// <summary>
    /// A function a class that extends another declares asks whether one of its bases declares it too, an accessor and one
    /// a field holds alike, as does one of a type Backbone builds - which neither a static one nor a private one
    /// overrides - and linked, only what a base declares is overridden.
    /// </summary>
    [Fact]
    public void AFunctionOfADerivedType_AsksWhetherABaseDeclaresIt()
    {
        const string Text = """
            export class Cart extends Base {
              lines = [];
              scale = (by) => by;
              constructor(items) { super(items); }
              total() { return 1; }
              static make() { return new Cart(); }
              #sum() { return 2; }
              get size() { return 3; }
            }
            export class Base {
              total() { return 0; }
            }
            """;
        var extract = Read("src/cart.mjs", Text);

        Assert.Equal([("scale", 3, true), ("total", 5, true), ("size", 8, true)], Overrides(extract));
        Assert.All(extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Overrides), reference => Assert.Equal(new ExtractQualifier(CodeQualifierKinds.Base), reference.Qualifier));
        Assert.Equal(
            [("render", 2, true)],
            Overrides(Read("lib/view.js", "var View = Backbone.View.extend({\n  render() {}\n}, {\n  create() {}\n});\n")));
        Assert.Equal(
            [("javascript:src/cart.mjs.Cart.total", "javascript:src/cart.mjs.Base.total")],
            Link(("src/cart.mjs", Text)).Edges.Where(edge => edge.Kind == CodeEdgeKinds.Overrides).Select(edge => (edge.From, edge.To)));

        static IEnumerable<(string Name, int Line, bool Probe)> Overrides(FileExtract extract)
            => extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Overrides).Select(reference => (reference.Name, reference.Line, reference.Probe));
    }

    /// <summary>
    /// A member a computed name finds among declarations is marked as found as the code runs: one called on this, super, a
    /// type or the global object, and one of a module's namespace, called or not; and a type read so is used whole. One
    /// called on any other value - a style sheet's names among them - is a call through what that holds, and a member a
    /// string names is called as one a dot names is. Each a computed name reaches, called or read, may be any member of
    /// what it is of - read on this, a type or a value, it finds no declaration as it runs - but one a number alone
    /// reaches, an element.
    /// </summary>
    [Fact]
    public void AMemberAComputedNameFindsAmongDeclarations_IsMarkedAsFoundSo()
    {
        var extract = Read("src/find.mjs", """
            import * as icons from './icons.js';
            import * as sheet from './site.css';
            import data from './data.json';

            class Cart {
              run(name) { this[name](); super[name](); return this[name]; }
            }

            export function go(name, handlers) {
              Cart[name]();
              window[name]();
              globalThis[name]();
              const icon = icons[name];
              const other = Cart[name];
              handlers[name]();
              sheet[name]();
              return icons['cart']() + data[name] + sheet[name] + handlers[0];
            }
            """);

        Assert.Equal(
            [
                Found(6, "this"), Found(6, "super"), ReadOf(6, "this"), Found(10, "Cart"), Found(11, "window"), Found(12, "globalThis"), Found(13, "icons"), ReadOf(14, "Cart"),
                new ExtractDynamic(15, "a call through a computed member", JsReading.FunctionValue),
                new ExtractDynamic(16, "a call through a computed member", JsReading.FunctionValue),
                OfValue(17), OfValue(17),
            ],
            extract.Dynamic);
        Assert.Equal([10, 14], extract.References.Where(reference => reference is { Kind: CodeEdgeKinds.Uses, Name: "Cart" }).Select(reference => reference.Line));
        Assert.Equal(
            [("cart", (int?)0, CodeQualifierKinds.Prefix, "icons", 17)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => (reference.Name, reference.Arity, reference.Qualifier!.Kind, extract.Written(reference.Qualifier), reference.Line)));
        CodeGraphContract.Signed(new JavaScriptExtractor(), extract, "src/find.mjs");

        static ExtractDynamic Found(int line, string on) => ReadOf(line, on) with { Kind = JsReading.ComputedMember };
        static ExtractDynamic ReadOf(int line, string on) => new(line, $"a member of {on} by a name the code computes", JsReading.ComputedRead);
        static ExtractDynamic OfValue(int line) => new(line, "a value's member read by a name the code computes", JsReading.ComputedRead);
    }

    /// <summary>Code a string holds, a module the code computes and a call through a value are each marked, by their own kind.</summary>
    [Fact]
    public void CodeAStringHolds_AndAModuleTheCodeComputes_AreMarkedAsFindingDeclarations()
        => Assert.Equal(
            [
                JsReading.ComputedCode, JsReading.ComputedCode, JsReading.ComputedImport, JsReading.ComputedImport, JsReading.FunctionValue,
            ],
            Read("src/run.mjs", """
                export function go(name, handlers) {
                  eval('x');
                  new Function('x');
                  import(name);
                  require(name);
                  handlers[name]();
                }
                """).Dynamic.Select(dynamic => dynamic.Kind));

    /// <summary>
    /// A test five thousand groups deep is listed by the title of each, and has several cases where the outermost's table
    /// gives it some - in a child given a small stack, which a reading by recursion would overflow.
    /// </summary>
    [Fact]
    public async Task ATestFiveThousandGroupsDeep_IsListedByEachOfThem()
        => Assert.Equal(
            new ChildRunAnswer(0, "deep in 5000 groups, all titled g; cases True", ""),
            await ChildRun.MethodAsync(typeof(JavaScriptAffectedTests), nameof(GroupsFiveThousandDeep), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="ATestFiveThousandGroupsDeep_IsListedByEachOfThem"/>: what the deepest test is listed by.</summary>
    internal static string GroupsFiveThousandDeep() => SmallStack.Run(() =>
    {
        var text = "describe.each(rows)('g', () => {" + string.Concat(Enumerable.Repeat("describe('g', () => {", 4_999)) + "it('deep', () => {});" + string.Concat(Enumerable.Repeat("});", 5_000));
        var listed = Assert.Single(Read("test/g.js", text).Nodes, node => node.Listed is not null).Listed!;

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{listed.Name} in {listed.Groups!.Count} groups, {(listed.Groups.All(group => group == "g") ? "all" : "not all")} titled g; cases {listed.Cases}");
    });

    /// <summary>
    /// Tests nested 2,500 deep in one another's descriptions - as the code of each, and as that of a template's hole in
    /// each - are one test, named once by all of that, in a child given a small stack; a test in what a test does is one.
    /// </summary>
    [Fact]
    public async Task TestsInDescriptions_AreNamedOnce_HoweverDeepTheyNest()
        => Assert.Equal(new ChildRunAnswer(0, "1 1 2", ""), await ChildRun.MethodAsync(typeof(JavaScriptAffectedTests), nameof(DeepDescriptions), TestContext.Current.CancellationToken));

    /// <summary>
    /// The child of <see cref="TestsInDescriptions_AreNamedOnce_HoweverDeepTheyNest"/>: how many tests there are of those
    /// nested as code, of those nested in holes, and of one in what another does.
    /// </summary>
    internal static string DeepDescriptions() => SmallStack.Run(() =>
    {
        const int Deep = 2_500;

        var code = Read("test/a.test.js", string.Concat(Enumerable.Repeat("test(", Deep)) + "'a'" + new string(')', Deep) + ";");
        var holes = Read("test/b.test.js", string.Concat(Enumerable.Repeat("test(`${", Deep)) + "a" + string.Concat(Enumerable.Repeat("}`)", Deep)) + ";");
        var inner = Read("test/c.test.js", "test(named(), () => { test('in', () => {}); });");

        return string.Join(' ', new[] { code, holes, inner }.Select(extract => extract.Nodes.Count(node => node.Test).ToString(CultureInfo.InvariantCulture)));
    });

    private static FileExtract Read(string path, string text) => new JavaScriptExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>Each place each literal of <paramref name="extract"/> is written, and whether it is part of a path there.</summary>
    private static List<(string Value, bool Joined)> Joined(FileExtract extract)
        => [.. (extract.Literals ?? []).SelectMany(literal => literal.Places.Select(place => (literal.Value, place.Joined)))];

    /// <summary>What the code of <paramref name="extract"/> takes of the modules it loads: each name, the prefix it is used through, and its line.</summary>
    private static IEnumerable<(string Name, string? Prefix, int Line)> Taken(FileExtract extract)
        => extract.References.Where(reference => reference is { Kind: CodeEdgeKinds.Uses, Qualifier.Kind: CodeQualifierKinds.Prefix })
            .Select(reference => (reference.Name, extract.Written(reference.Qualifier), reference.Line));

    /// <summary>The files linked together, each read by JavaScript's implementation.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => new CodeGraphFile(file.Path, "javascript", Read(file.Path, file.Text)))], TreeRoots.Any);
}
