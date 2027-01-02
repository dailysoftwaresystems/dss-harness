using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// An answer of the graph that gives none, or some, says first what may name what was asked of and is not bound, with why and what to do
/// (<see cref="CodebaseGraphNotBound"/>): "none" stands alone only where all that could name it was bound.
/// </summary>
public sealed class CodebaseGraphNotBoundTests
{
    private static async Task<CodebaseGraphTree> TreeAsync(Action<CodebaseGraphTree> over, params (string Path, string Text)[] files)
    {
        var tree = await CodebaseGraphTree.CreateAsync();

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        over(tree);
        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }

    private static async Task<GraphToolAnswer> AskAsync(CodebaseGraphTree tree, string json, Func<string, bool>? mayRead = null)
    {
        using var queries = new CodebaseGraphQueries((await tree.ReadOnlyAsync())!);
        return await CodebaseGraphToolTests.AskAsync(CodebaseGraphToolTests.Tool(tree, queries, mayRead, sync: false), json);
    }

    private static string First(GraphToolAnswer answer, int line = 0) => answer.Text.Split('\n')[line];

    /// <summary>
    /// Where a whole language lacks its tool, each answer that asks what names a node of it, or what it names, begins with that lack - in the words <c>init</c> and the graph's step say it in, why
    /// and what to do -, before it says none; what a declaration's name finds is read without it, and says nothing.
    /// </summary>
    [Theory]
    [InlineData("c")]
    [InlineData("python")]
    [InlineData("typescript")]
    public async Task ALanguageWhoseToolIsNotHere_IsSaidBeforeNone_ByEachAnswer(string language)
    {
        using var mypy = new MypyDouble { Installed = false };
        using var tree = language switch
        {
            "c" => await TreeAsync(
                tree => tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(ClangTrees.Resolver(null)),
                ("use.c", "int clamp(int x) { return x; }\nint use(void) { return clamp(1); }\n")),
            "python" => await TreeAsync(
                tree => tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(mypy.Resolver(tree)),
                ("use.py", "def clamp(x): ...\n\ndef use():\n    clamp(1)\n")),
            _ => await TreeAsync(
                tree => tree.Over([.. CodeGraphExtractors.OfThisBuild.All]),
                ("web/package.json", "{}"), ("web/use.js", "export function clamp(x) { return x; }\nexport function use() { return clamp(1); }\n")),
        };

        var said = language switch
        {
            "c" => $"cpp is bound to nothing here: {ClangInstalls.Missing(new HostPlatform().Current)} (1 file(s))",
            "python" => "python is bound to nothing here: no type checker of Python is installed for it; ",
            _ => "typescript in 'web/package.json' is bound to nothing here: no TypeScript is installed for it: ",
        };
        var line = $"{CodebaseGraphTool.NotWhole}: {said}";

        var callers = await AskAsync(tree, """{"op":"related","symbol":"clamp","relation":"callers"}""");
        Assert.StartsWith(line, First(callers), StringComparison.Ordinal);
        Assert.StartsWith("no node is callers of '", First(callers, 1), StringComparison.Ordinal);
        Assert.StartsWith(said, Assert.Single(callers.NotBound!), StringComparison.Ordinal);

        Assert.StartsWith(line, First(await AskAsync(tree, """{"op":"related","symbol":"use","relation":"callees"}""")), StringComparison.Ordinal);
        Assert.StartsWith(line, First(await AskAsync(tree, """{"op":"related","symbol":"clamp","relation":"callers","depth":2}""")), StringComparison.Ordinal);

        var impact = await AskAsync(tree, """{"op":"impact","symbol":"clamp"}""");
        Assert.StartsWith(line, First(impact, 1), StringComparison.Ordinal);
        Assert.StartsWith("a change of '", First(impact, 2), StringComparison.Ordinal);

        foreach (var ask in (string[])["""{"op":"node","symbol":"clamp"}""", """{"op":"around","symbol":"clamp"}""", """{"op":"sites","data":"clamp"}"""])
        {
            Assert.StartsWith(line, First(await AskAsync(tree, ask), 1), StringComparison.Ordinal);
        }

        var found = await AskAsync(tree, """{"op":"find","query":"clamp"}""");
        Assert.DoesNotContain(CodebaseGraphTool.NotWhole, found.Text, StringComparison.Ordinal);
        Assert.Empty(found.NotBound!);
    }

    /// <summary>
    /// A file that writes a name in code no build compiles is said of each answer about it, whether that gives a caller or none, and of no other name's; a line of a node none is known to call counts those
    /// known alone. One the reads do not reach is counted and not named.
    /// </summary>
    [Fact]
    public async Task AFileWhoseLeftOutCodeWritesTheName_IsSaid()
    {
        using var tree = await TreeAsync(
            tree => tree.Over([.. CodeGraphExtractors.OfThisBuild.All]),
            ("Shop.cs", "class Shop { public void Open() { } public void Close() { } public void Shut() { } }\nclass Day { void Begin(Shop shop) { shop.Open(); } }\n"),
            ("Old.cs", "#if NEVER\nclass Old { void Go(Shop shop) { shop.Open(); shop.Close(); } }\n#endif\n"));

        string Said(string name) => $"1 file(s) hold code no build compiles, writing '{name}': an #if leaves it out (Old.cs)";

        Assert.Contains(Said("Open"), (await AskAsync(tree, """{"op":"related","symbol":"Shop.Open","relation":"callers"}""")).NotBound!);
        Assert.Contains(Said("Close"), (await AskAsync(tree, """{"op":"node","symbol":"Shop.Close"}""")).NotBound!);
        Assert.DoesNotContain((await AskAsync(tree, """{"op":"related","symbol":"Shop.Shut","relation":"callers"}""")).NotBound!, line => line.Contains("no build compiles", StringComparison.Ordinal));
        Assert.Contains("1 file(s) your reads do not reach hold code no build compiles, writing 'Open'", (await AskAsync(tree, """{"op":"related","symbol":"Shop.Open","relation":"callers"}""", path => path != "Old.cs")).NotBound!);
    }

    /// <summary>A tool that is not here is said of the languages whose code may name the node, and of no other's: Python's, of no C function; where all of those is bound, none stands alone.</summary>
    [Fact]
    public async Task AToolOfAnotherLanguage_IsNotSaid()
    {
        using var mypy = new MypyDouble { Installed = false };
        using var tree = await TreeAsync(
            tree => tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(ClangTrees.Resolver(null), mypy.Resolver(tree)),
            ("use.py", "def run(): ...\n"), ("use.c", "int clamp(int x) { return x; }\n"));

        Assert.StartsWith("cpp is bound to nothing here: ", Assert.Single((await AskAsync(tree, """{"op":"impact","symbol":"clamp"}""")).NotBound!), StringComparison.Ordinal);
        Assert.StartsWith("python is bound to nothing here: ", Assert.Single((await AskAsync(tree, """{"op":"impact","symbol":"run"}""")).NotBound!), StringComparison.Ordinal);
    }

    /// <summary>
    /// One project's lack is said before the places the bound ones give, naming the project, and only where the ask reaches it: neither of an answer narrowed to files that are bound, nor of what a
    /// bound node calls. A project the reads do not reach is counted and not named.
    /// </summary>
    [Fact]
    public async Task OneProjectsLack_IsSaidWhereTheAskReachesIt()
    {
        using var tree = await TreeAsync(
            tree => tree.Resolving(new Leaves { Lack = ("far/", new ExtractLack("toy", "its toolchain is not installed: run 'toy setup' in 'far'") { Project = "far/far.toyproj" }) }),
            ("near/a.toy", "class A\n"), ("near/b.toy", "class B\ncall A\n"), ("far/c.toy", "class C\ncall A\n"), ("apart/d.toy", "class D\n"));
        const string Said = "toy in 'far/far.toyproj' is bound to nothing here: its toolchain is not installed: run 'toy setup' in 'far' (1 file(s))";

        var callers = await AskAsync(tree, """{"op":"related","symbol":"A","relation":"callers"}""");
        Assert.Equal([Said], callers.NotBound!);
        Assert.Equal($"{CodebaseGraphTool.NotWhole}: {Said}", First(callers));
        Assert.Contains("near/b.toy", callers.Text, StringComparison.Ordinal);

        Assert.Empty((await AskAsync(tree, """{"op":"related","symbol":"B","relation":"callees"}""")).NotBound!);
        var apart = await AskAsync(tree, """{"op":"related","symbol":"A","relation":"callers","path":"apart"}""");
        Assert.StartsWith("no node is callers of 'A' under apart/", apart.Text, StringComparison.Ordinal);
        Assert.Empty(apart.NotBound!);

        var hidden = await AskAsync(tree, """{"op":"related","symbol":"A","relation":"callers"}""", path => !path.StartsWith("far/", StringComparison.Ordinal));
        Assert.Equal(["1 project(s) your reads do not reach is bound to nothing"], hidden.NotBound!);
        Assert.DoesNotContain("far", hidden.Text, StringComparison.Ordinal);
    }

    /// <summary>A build that does not bind its files whole - without what its generators write - may call what no file of it names: said once for the reason, however many files, of an answer that gives some as of none.</summary>
    [Fact]
    public async Task FilesBoundInPart_AreSaidByTheirReason_ThoughNoneWritesTheName()
    {
        const string Why = "its build for net10.0 is compiled without what its generators write: one failed";
        using var tree = await TreeAsync(
            tree => tree.Resolving(new Leaves { Partly = path => path.StartsWith("app/", StringComparison.Ordinal) ? Why : null }),
            ("lib/a.toy", "class Handle\n"), ("lib/b.toy", "class Known\ncall Used\n"), ("lib/c.toy", "class Used\n"),
            ("app/1.toy", "class One\n"), ("app/2.toy", "class Two\n"), ("app/3.toy", "class Three\n"), ("app/4.toy", "class Four\n"));
        var said = $"4 file(s) are bound in part: {Why} (app/1.toy, app/2.toy, app/3.toy, ...)";

        var none = await AskAsync(tree, """{"op":"related","symbol":"Handle","relation":"callers"}""");
        Assert.Equal([$"{CodebaseGraphTool.NotWhole}: {said}", "no node is callers of 'Handle'"], none.Text.Split('\n')[..2]);
        Assert.Equal([said], (await AskAsync(tree, """{"op":"related","symbol":"Used","relation":"callers"}""")).NotBound!);
        Assert.Empty((await AskAsync(tree, """{"op":"related","symbol":"Used","relation":"callers","path":"lib"}""")).NotBound!);
    }

    /// <summary>
    /// Files no build binds are said where they could add to the answer: those that write the name always, one line a reason with the first of them; those that write it nowhere where the answer is none
    /// alone.
    /// </summary>
    [Fact]
    public async Task FilesNoBuildBinds_AreSaidOnlyWhereTheyCouldAddToTheAnswer()
    {
        using var tree = await TreeAsync(
            tree => tree.Resolving(new Leaves { Alone = path => path.StartsWith("loose/", StringComparison.Ordinal) ? "no build compiles it" : null }),
            ("a.toy", "class Written\ncall Used\n"), ("b.toy", "class Used\ncall Lone\n"), ("c.toy", "class Lone\n"), ("d.toy", "class Unnamed\ncall Lone\n"), ("e.toy", "class Apart\n"), ("f.toy", "class Calls\ncall Apart\n"), ("g.toy", "class Solo\ndef inner\n"),
            ("loose/1.toy", "class L1\ncall Written\n"), ("loose/2.toy", "class L2\ncall Written\n"), ("loose/3.toy", "class L3\ncall Written\n"), ("loose/4.toy", "class L4\ncall Written\n"), ("loose/5.toy", "class L5\n"));

        Assert.Empty((await AskAsync(tree, """{"op":"related","symbol":"Used","relation":"callers"}""")).NotBound!);

        // A walk goes on from what it reached, so what writes a name of that adds to it alike: Used is called by Written, which the loose files call; none calls what calls Lone but by them.
        const string Further = "4 file(s) are bound by no build, writing a name this answer reaches: no build compiles it (loose/1.toy, loose/2.toy, loose/3.toy, ...)";
        Assert.Equal([Further], (await AskAsync(tree, """{"op":"impact","symbol":"Used"}""")).NotBound!);
        Assert.Equal([Further], (await AskAsync(tree, """{"op":"related","symbol":"Used","relation":"callers","depth":2}""")).NotBound!);
        Assert.Empty((await AskAsync(tree, """{"op":"impact","symbol":"Apart"}""")).NotBound!);
        Assert.Empty((await AskAsync(tree, """{"op":"related","symbol":"Lone","relation":"callers","depth":2}""")).NotBound!);
        Assert.Equal(["5 file(s) no build binds write no name this answer reaches (loose/1.toy, ...)"], (await AskAsync(tree, """{"op":"impact","symbol":"Solo"}""")).NotBound!);
        Assert.Equal(["5 file(s) no build binds write no 'Unnamed' (loose/1.toy, ...)"], (await AskAsync(tree, """{"op":"related","symbol":"Unnamed","relation":"callers"}""")).NotBound!);
        Assert.Equal(
            ["4 file(s) are bound by no build, writing 'Written': no build compiles it (loose/1.toy, loose/2.toy, loose/3.toy, ...)", "1 file(s) no build binds write no 'Written' (loose/5.toy)"],
            (await AskAsync(tree, """{"op":"related","symbol":"Written","relation":"callers"}""")).NotBound!);
        Assert.Contains(
            "3 file(s) your reads do not reach are bound by no build, writing 'Written'",
            (await AskAsync(tree, """{"op":"related","symbol":"Written","relation":"callers"}""", path => path is not ("loose/2.toy" or "loose/3.toy" or "loose/4.toy"))).NotBound!);
    }

    /// <summary>What a node names, further than one hop, is told by every file of each node gone on from: one bound in part is said, whichever of them it is.</summary>
    [Theory]
    [InlineData("a.toy")]
    [InlineData("b.toy")]
    public async Task WhatIsNamedFurtherOff_IsToldByEveryPartOfWhatIsWalked(string partly)
    {
        using var tree = await TreeAsync(
            tree => tree.Resolving(new Leaves([new ExtractEdge("toy:Start", "toy:Halved", CodeEdgeKinds.Calls, 1)]) { Partly = path => path == partly ? "a generator failed" : null }),
            ("a.toy", "class Halved\ncall Lone\n"), ("b.toy", "class Halved\n"), ("c.toy", "class Start\n"), ("d.toy", "class Lone\n"));

        Assert.Contains(partly, Assert.Single((await AskAsync(tree, """{"op":"related","symbol":"Start","relation":"callees","depth":2}""")).NotBound!), StringComparison.Ordinal);
        Assert.Empty((await AskAsync(tree, """{"op":"related","symbol":"Start","relation":"callees"}""")).NotBound!);
    }

    /// <summary>
    /// A node's line, wherever it stands, counts no callers as none known where code that is not bound may hold one - a file bound to nothing writes its name, a build binds in part - and as none where
    /// nothing may.
    /// </summary>
    [Theory]
    [InlineData(null, "0 known caller(s), 1 callee(s)", "0 caller(s), 1 callee(s)")]
    [InlineData("a generator failed", "0 known caller(s), 1 callee(s)", "0 known caller(s), 1 callee(s)")]
    public async Task ACountOfNoCallers_IsOfThoseKnown_WhereOneMayBeMissing(string? partly, string wrote, string apart)
    {
        using var tree = await TreeAsync(
            tree => tree.Resolving(new Leaves([new ExtractEdge("toy:M.wrote", "toy:M.goal", CodeEdgeKinds.Calls, 2), new ExtractEdge("toy:M.apart", "toy:M.goal", CodeEdgeKinds.Calls, 3)])
            {
                Alone = path => path == "loose.toy" ? "no build compiles it" : null,
                Partly = path => path == "other.toy" ? partly : null,
            }),
            ("a.toy", "class M\ndef wrote\ndef apart\ndef goal\n"), ("loose.toy", "class L\ncall wrote\n"), ("other.toy", "class O\n"));

        Assert.Contains(wrote, (await AskAsync(tree, """{"op":"find","query":"wrote"}""")).Text, StringComparison.Ordinal);
        Assert.Contains(apart, (await AskAsync(tree, """{"op":"find","query":"apart"}""")).Text, StringComparison.Ordinal);
        Assert.Contains("2 caller(s), 0 callee(s)", (await AskAsync(tree, """{"op":"find","query":"goal"}""")).Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A file no build binds may run what its language runs by no name, and write none: of such a member an answer that gives a caller says so too, and the line of one with none counts those known; of any
    /// other member of the type neither does.
    /// </summary>
    [Fact]
    public async Task AMemberCodeRunsByNoName_IsSaidOfAnAnswerThatGivesACaller_AndCountsThoseKnown()
    {
        using var tree = await TreeAsync(
            tree => tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(new Leaves(
            [
                new ExtractEdge("python:shop.day", "python:shop.Shop.__enter__", CodeEdgeKinds.Calls, 9), new ExtractEdge("python:shop.day", "python:shop.Shop.open", CodeEdgeKinds.Calls, 10),
                new ExtractEdge("python:shop.Shop.__exit__", "python:shop.sweep", CodeEdgeKinds.Calls, 5), new ExtractEdge("python:shop.Shop.shut", "python:shop.sweep", CodeEdgeKinds.Calls, 7),
            ])
            {
                Also = "python",
                Alone = path => path == "loose.py" ? "no build compiles it" : null,
            }),
            ("shop.py", "class Shop:\n    def __enter__(self): return self\n    def open(self): return 1\n    def __exit__(self, *why):\n        sweep()\n    def shut(self):\n        sweep()\n\ndef day(shop):\n    shop.open()\n\ndef sweep(): return 1\n"),
            ("loose.py", "def late(made):\n    with made() as one:\n        return one\n"));
        const string Said = "1 file(s) no build binds write no '__enter__' (loose.py)";

        var entered = await AskAsync(tree, """{"op":"related","symbol":"Shop.__enter__","relation":"callers"}""");
        Assert.Equal([Said], entered.NotBound!);
        Assert.Contains("shop.py", entered.Text, StringComparison.Ordinal);
        Assert.Empty((await AskAsync(tree, """{"op":"related","symbol":"Shop.open","relation":"callers"}""")).NotBound!);

        Assert.Contains("0 known caller(s), 1 callee(s)", (await AskAsync(tree, """{"op":"find","query":"__exit__"}""")).Text, StringComparison.Ordinal);
        Assert.Contains("0 caller(s), 1 callee(s)", (await AskAsync(tree, """{"op":"find","query":"shut"}""")).Text, StringComparison.Ordinal);
    }

    /// <summary>Each language says which of its members code may run by no name it writes, and no other of them, as its reader names them.</summary>
    /// <param name="path">A file of the language.</param>
    /// <param name="text">What it holds.</param>
    /// <param name="unnamed">The names of its declarations that are run so, by name.</param>
    [Theory]
    [InlineData(
        "a.cs",
        """
        static class Ext { public static int GetAwaiter(this int x) => x; public static int Dispose(int x) => x; public static int Slice(int x) => x; }
        class Shop : System.IDisposable
        {
            int Length;
            public Shop() { }
            ~Shop() { }
            public int this[int at] => at;
            public int Count => 1;
            public static Shop operator +(Shop a, Shop b) => a;
            public void Dispose() { }
            public void Deconstruct(out int a, out int b) { a = b = 1; }
            public override string ToString() => "";
            public override int GetHashCode() => 1;
            public static Shop Create(int[] of) => null;
            public void Open() { }
        }
        class Made { public void Create() { } }
        """,
        "Count Create Deconstruct Dispose GetAwaiter GetHashCode Shop ToString operator + this[] ~Shop")]
    [InlineData(
        "a.cpp",
        "struct Shop { Shop(); ~Shop(); int* begin(); int* end(); int begin(int a, int b); bool operator==(int o) const; bool await_ready(); template <int I> int get(); int size(); };\nstruct Plain { int get(); };\n",
        "Shop await_ready begin end get operator== ~Shop")]
    [InlineData("a.py", "class Shop:\n    limit = 1\n    __slots__ = ()\n    def __init__(self): pass\n    def __getitem__(self, at): pass\n    def _own(self): pass\n    def open(self): pass\n", "__getitem__ __init__")]
    [InlineData("a.php", "<?php\nclass Shop implements ArrayAccess { function __construct() {} function offsetGet($at) {} function open() {} }\nclass Plain { function next() {} }\n", "__construct offsetGet")]
    [InlineData("a.js", "class Shop { constructor() {} toString() { return ''; } static next() {} open() {} }\nfunction then() {}\n", "constructor toString")]
    [InlineData("a.ts", "class Shop { constructor() {} toJSON(): string { return ''; } open(): void {} }\n", "constructor toJSON")]
    [InlineData("a.dart", "class Shop { Shop(); Shop.named(); int call() => 1; Iterator<int> get iterator => throw 1; bool operator ==(Object o) => true; int open() => 1; }\nint call() => 1;\n", "call iterator new operator==")]
    public void ALanguage_SaysWhatCodeRunsByNoName(string path, string text, string unnamed)
    {
        var reader = CodeGraphExtractors.OfThisBuild.Route(path, text).Extractor!;

        Assert.Equal(unnamed, string.Join(' ', reader.Extract(new CodeFileInput(path, text)).Nodes.Where(reader.RunsUnnamed).Select(node => node.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)));
    }

    /// <summary>A file that could not be read may declare or name anything: a search, and what names a node, say it with why; an answer narrowed to others says nothing.</summary>
    [Fact]
    public async Task AFileNotRead_IsSaidByASearchAndARelation()
    {
        using var tree = await TreeAsync(
            tree =>
            {
                tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(ClangTrees.Resolver(null));
                tree.WriteBytes("odd.c", [.. "int odd(void) { return 1; } // "u8, 0xFF, 0xFE, 0xC3, 0x28]);
            },
            ("docs/a.md", "# A\n"));

        var found = await AskAsync(tree, """{"op":"find","query":"clamp"}""");
        Assert.Matches("^1 file\\(s\\) not read: unreadable: .+ \\(odd\\.c\\)$", Assert.Single(found.NotBound!));
        Assert.Equal($"{CodebaseGraphTool.NotWhole}: {found.NotBound![0]}", First(found));
        Assert.Equal("no node matched", First(found, 1));
        Assert.Equal(found.NotBound!, (await AskAsync(tree, """{"op":"node","symbol":"clamp"}""")).NotBound!);
        Assert.Empty((await AskAsync(tree, """{"op":"find","query":"clamp","path":"docs"}""")).NotBound!);
    }

    /// <summary>Where every file is bound, none stands alone, and the document says there is nothing it may miss; where one is not, the document lists each reason.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDocument_SaysWhatItsAnswerMayMiss(bool lacking)
    {
        var lack = new ExtractLack("toy", "its toolchain is not installed: install it");
        using var tree = await TreeAsync(tree => tree.Resolving(new Leaves { Lack = (lacking ? string.Empty : "none/", lack) }), ("a.toy", "class A\n"));
        using var queries = new CodebaseGraphQueries((await tree.ReadOnlyAsync())!);
        var answer = await CodebaseGraphToolTests.AskAsync(CodebaseGraphToolTests.Tool(tree, queries, sync: false), """{"op":"impact","symbol":"A"}""");
        var document = JsonNode.Parse(Assert.Single(CodebaseGraphQueryReports.Render(Core.Results.CommandOutcome.Ok("done"), null, "base", null, "impact", json: true, answer.Text, answer.Paging, notBound: answer.NotBound!).Data))!;

        Assert.Equal(lacking ? ["toy is bound to nothing here: its toolchain is not installed: install it (1 file(s))"] : [], document["notBound"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Equal(lacking, document["answer"]!.GetValue<string>().Contains(CodebaseGraphTool.NotWhole, StringComparison.Ordinal));
    }

    /// <summary>What answers nothing is not said to be whole: a symbol that is no node, one that is more than one, a page past the last and a misuse say nothing of what they may miss.</summary>
    [Theory]
    [InlineData("""{"op":"node","symbol":"Missing"}""")]
    [InlineData("""{"op":"node","symbol":"Same"}""")]
    [InlineData("""{"op":"impact","symbol":"A","page":9}""")]
    [InlineData("""{"op":"related","symbol":"A"}""")]
    public async Task WhatAnswersNothing_IsNotSaidToBeWhole(string ask)
    {
        using var tree = await TreeAsync(tree => tree.Resolving(new Leaves()), ("a.toy", "class A\n"), ("b.toy", "class B\ndef Same\n"), ("c.toy", "class C\ndef Same\n"));

        Assert.Null((await AskAsync(tree, ask)).NotBound);
        Assert.Empty((await AskAsync(tree, """{"op":"node","symbol":"A"}""")).NotBound!);
    }

    /// <summary>The toy language's resolver, but that it leaves files as it is told: every file under a folder lacking what its project does, others bound to nothing, or in part, each with why.</summary>
    private sealed class Leaves(IReadOnlyList<ExtractEdge>? said = null) : ICodeGraphResolver
    {
        private ToyResolver? _bound;

        private ToyResolver Toy => _bound ??= new(said ?? [], also: Also);

        /// <summary>Another language whose files it binds alike; none where it is null.</summary>
        public string? Also { get; init; }

        public IReadOnlyList<string> Languages => Toy.Languages;

        public (string Folder, ExtractLack Lack)? Lack { get; init; }

        public Func<string, string?> Alone { get; init; } = _ => null;

        public Func<string, string?> Partly { get; init; } = _ => null;

        public string Language => "toy";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Toy.JudgeAsync(tree, cancellationToken);

        public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => (await Toy.BindAsync(request, cancellationToken)).ToDictionary(file => file.Key, file => file.Value with { Extract = Left(file.Key, file.Value.Extract) }, StringComparer.Ordinal);

        private FileExtract Left(string path, FileExtract extract)
            => Lack is { } lacks && path.StartsWith(lacks.Folder, StringComparison.Ordinal) ? extract.UnboundBy(lacks.Lack)
                : Alone(path) is { } why ? extract.UnboundBy(why)
                : Partly(path) is { } partly ? extract with { Dynamic = [new ExtractDynamic(1, partly, CodeGraphResolverMarks.PartlyBound), .. extract.Dynamic] }
                : extract;
    }
}
