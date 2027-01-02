using System.Text.Json;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The graph of C and C++ as clang binds it, through the graph's own service over a real repository and a real libclang: what
/// each name is linked to, what is said unbound, and what a change has read again.
/// </summary>
public sealed class ClangResolverTests
{
    private const string Header = "struct Shape { virtual int area() const; int twice(int n) const; };\nint helper(int x);\nnamespace other { int helper(int x); }\n";

    /// <summary>What each sync asked clang for, a list of files each time it was asked.</summary>
    private readonly List<IReadOnlyList<string>> _asked = [];

    /// <summary>What was read and written of what is kept of the units.</summary>
    private readonly List<(string What, string Name, long Length)> _touched = [];

    /// <summary>What another process does to what is kept, before a bind has its place to itself.</summary>
    private Action _holding = () => { };

    /// <summary>What a row does to the tree once it is listed, before clang reads it.</summary>
    private Action _meanwhile = () => { };

    /// <summary>What another does to the main checkout's build as it is read for a worktree.</summary>
    private Action _lentRead = () => { };

    private ClangResolver Resolver(ClangInstall? clang, IProcessRunner? runner = null)
        => ClangTrees.Resolver(clang, runner, asked =>
        {
            _asked.Add([.. asked.Select(Path.GetFileName).Order(StringComparer.Ordinal)!]);
            _meanwhile();
        }, (what, name, length) => _touched.Add((what, name, length)), () => { _holding(); return new MemoryStream(); }, lentRead: () => _lentRead());

    private static void Compiles(CodebaseGraphTree tree, string build, params (string File, string[] Options)[] files)
        => tree.Write($"build/{build}/compile_commands.json", ClangTrees.CompilesOf(tree.Tree, files));

    private async Task<CodebaseGraphTree> TreeAsync(params (string Path, string Text)[] files)
    {
        var clang = await ClangReadersTests.ClangAsync();
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving().Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(Resolver(clang));
        tree.Write(".gitignore", "build/\n");

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        Compiles(tree, "x", [.. files.Where(file => file.Path.EndsWith(".cpp", StringComparison.Ordinal)).Select(file => (file.Path, Array.Empty<string>()))]);
        return tree;
    }

    /// <summary>What the share at <paramref name="path"/> holds.</summary>
    private static string Inflated(string path)
    {
        using var reader = new StreamReader(new System.IO.Compression.GZipStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress));
        return reader.ReadToEnd();
    }

    private static async Task<FileExtract> OfAsync(CodebaseGraphTree tree, string path)
    {
        await tree.SyncAsync();
        return (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf(path)!;
    }

    private static IReadOnlyList<string> Said(FileExtract extract)
        => [.. extract.References.Select(reference => $"{reference.Line} {reference.Kind} {reference.Name} -> {string.Join(" ", reference.Targets!)}{(reference.Perhaps is null ? string.Empty : " perhaps")}")];

    private static IReadOnlyList<string> Marks(FileExtract extract) => [.. extract.Dynamic.Where(mark => CodeGraphResolverMarks.IsOne(mark.Kind)).Select(mark => $"{mark.Line} {mark.Kind}: {mark.Why}")];

    /// <summary>A call is linked to the declaration clang binds it to, whose body stands in another file, and never to one of its name elsewhere.</summary>
    [Fact]
    public async Task ACall_IsLinkedToWhatClangBindsIt_AndNotToANameAlike()
    {
        using var tree = await TreeAsync(
            ("shape.h", Header),
            ("shape.cpp", "#include \"shape.h\"\nint Shape::area() const { return 1; }\nint Shape::twice(int n) const { return n; }\nint helper(int x) { return x; }\nint other::helper(int x) { return -x; }\n"),
            ("main.cpp", "#include \"shape.h\"\nint use(const Shape& s) {\n  return s.twice(2)\n    + helper(1);\n}\nint also() {\n  return other::helper(3);\n}\n"));

        var main = await OfAsync(tree, "main.cpp");

        Assert.True(main.Bound);
        Assert.Empty(Marks(main));
        Assert.Equal(
            ["2 references Shape -> cpp:Shape", "3 calls twice -> cpp:Shape.twice(int)const", "4 calls helper -> cpp:helper(int)", "7 calls helper -> cpp:other.helper(int)"],
            Said(main));
    }

    /// <summary>
    /// What the compiler has itself is declared by no file, though clang says it is where it is first named: a call of it, written or through a macro as a
    /// system's headers write theirs, leads out of the repository and leaves nothing unsure, and what is given to it is linked as ever.
    /// </summary>
    [Fact]
    public async Task ACallOfTheCompilersOwn_LeadsOutOfTheRepository_AndIsNoDoubt()
    {
        using var tree = await TreeAsync(
            ("copies.hpp", "#define COPY(to, from) __builtin___memcpy_chk(to, from, sizeof(to), __builtin_object_size(to, 0))\nint length(int x);\n"),
            ("main.cpp", "#include \"copies.hpp\"\nvoid copy(int (&to)[2], int from) {\n  int held[2] = {length(from), 0};\n  COPY(to, held);\n}\nint most(int x) {\n  if (x < 0) __builtin_trap();\n  return __builtin_abs(length(x));\n}\nint added(int* x) { return __sync_fetch_and_add(x, length(1)); }\n"));

        var main = await OfAsync(tree, "main.cpp");

        Assert.True(main.Bound);
        Assert.Empty(main.Dynamic);
        Assert.Empty((await OfAsync(tree, "copies.hpp")).Dynamic);
        Assert.Equal(["3 calls length -> cpp:length(int)", "4 uses COPY -> cpp:COPY", "8 calls length -> cpp:length(int)", "10 calls length -> cpp:length(int)"], Said(main).Where(said => !said.EndsWith("-> ", StringComparison.Ordinal)));
        Assert.All(main.References.Where(reference => reference.Targets is []), reference => Assert.StartsWith("__", reference.Name, StringComparison.Ordinal));
    }

    /// <summary>What a runtime of the repository's own defines of the compiler's functions, as clang lets it for some machines, is linked as any function is.</summary>
    [Fact]
    public async Task ACompilersFunctionTheRepositoryDefines_IsLinkedToItsBody()
    {
        using var tree = await TreeAsync(
            ("cache.hpp", "extern \"C\" void __clear_cache(void* from, void* to);\n"),
            ("cache.cpp", "#include \"cache.hpp\"\nvoid __clear_cache(void* from, void* to) {}\n"),
            ("jit.cpp", "#include \"cache.hpp\"\nvoid written(char* code) { __clear_cache(code, code + 4); }\n"));
        Compiles(tree, "x", ("cache.cpp", ["--target=aarch64-linux-gnu"]), ("jit.cpp", ["--target=aarch64-linux-gnu"]));

        var jit = await OfAsync(tree, "jit.cpp");

        Assert.Empty(jit.Dynamic);
        Assert.Equal(["2 calls __clear_cache -> cpp:__clear_cache(void*,void*)"], Said(jit));
    }

    /// <summary>A method that overrides another is run by whoever calls that one: the edge is said from the one overridden, whatever file it is in.</summary>
    [Fact]
    public async Task AnOverride_IsReachedFromWhatItOverrides()
    {
        using var tree = await TreeAsync(
            ("shape.h", Header),
            ("square.cpp", "#include \"shape.h\"\nstruct Square : Shape {\n  int area() const override { return 4; }\n};\n"));

        var square = await OfAsync(tree, "square.cpp");

        Assert.Equal(["2 inherits Shape -> cpp:Shape", "2 measures Shape -> cpp:Shape", "3 overrides area -> cpp:Shape.area()const"], Said(square));
        Assert.Equal([("cpp:Shape.area()const", "cpp:Square.area()const", CodeEdgeKinds.Dispatches, 3)], square.Edges!.Select(edge => (edge.From, edge.To, edge.Kind, edge.Line)));
    }

    /// <summary>
    /// A file clang refuses is bound to nothing with clang's words, one no build compiles with that, and a header it shares with a
    /// file clang reads is bound by that one and marked in part.
    /// </summary>
    [Fact]
    public async Task AFileClangRefuses_AndOneNoBuildCompiles_AreBoundToNothing_WithWhy()
    {
        using var tree = await TreeAsync(
            ("shape.h", Header), ("bad.cpp", "#include \"shape.h\"\nint bad() { return missing(1); }\n"), ("good.cpp", "#include \"shape.h\"\nint good() { return helper(1); }\n"), ("alone.hpp", "int alone();\n"));

        var why = $"{Path.Combine(tree.Tree, "bad.cpp")}:2: error: use of undeclared identifier 'missing'";

        Assert.Equal([$"1 unbound: {why}"], Marks(await OfAsync(tree, "bad.cpp")));
        Assert.True((await OfAsync(tree, "bad.cpp")).Dynamic.Single(mark => mark.Kind == CodeGraphResolverMarks.Unbound).ToolFailed);
        Assert.Equal([$"1 partly-bound: {why}"], Marks(await OfAsync(tree, "shape.h")));
        Assert.Equal(["1 unbound: " + ClangResolver.NotCompiled], Marks(await OfAsync(tree, "alone.hpp")));
        Assert.Equal(["2 calls helper -> cpp:helper(int)"], Said(await OfAsync(tree, "good.cpp")));
    }

    /// <summary>
    /// A test file clang finds an error in names nothing the graph is told, so a change of what it includes, at any remove, runs each of its
    /// tests, and none of a file that includes neither.
    /// </summary>
    [Fact]
    public async Task ATestFileClangRefuses_RunsItsTests_WhereAChangeIsInWhatItIncludes()
    {
        using var tree = await TreeAsync(
            ("low.hpp", "#pragma once\ninline int low() { return 1; }\n"), ("mid.hpp", "#pragma once\n#include \"low.hpp\"\n"), ("apart.hpp", "inline int apart() { return 1; }\n"),
            ("bad.cpp", "#include <gtest/gtest.h>\n#include \"mid.hpp\"\nTEST(Bad, Runs) { missing(); }\n"),
            ("good.cpp", "#include <gtest/gtest.h>\n#include \"apart.hpp\"\nTEST(Good, Runs) { EXPECT_EQ(1, apart()); }\n"));

        foreach (var (path, text) in ClangFrameworks.Headers)
        {
            tree.Write($"build/frameworks/{path}", text);
        }

        Compiles(tree, "x", [.. new[] { "bad.cpp", "good.cpp" }.Select(file => (file, (string[])["-isystem", Path.Combine(tree.Tree, "build", "frameworks")]))]);
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        IReadOnlyList<string> Of(string path, string id) => [.. CodebaseAffected.Of(queries, [new GraphAffecting(path) { Id = id }], []).Tests.Select(test => queries.PartsOf(test.Id)[0].Node.Name)];

        Assert.Equal(["Bad.Runs"], Of("low.hpp", "cpp:low()"));
        Assert.Equal(["Good.Runs"], Of("apart.hpp", "cpp:apart()"));
    }

    /// <summary>
    /// A source that takes in a C++20 module no file is made of, by a macro too, is what the machine lacks to read, whichever way it says so, and every test that may use what changed runs: of a module's interface, of the file of its bodies, of a file of C beside them. A module's interface that takes in none is
    /// read, or lacked too where its own statement of the module is what clang refuses, as Apple's does and any does of an older C++; and a source broken by itself stays one clang refuses, though it names a value <c>module</c> or takes a module in under a condition that does not hold.
    /// </summary>
    [Fact]
    public async Task ASourceThatTakesInAModule_IsLackedToRead_AndOneBrokenByItselfIsNot()
    {
        using var tree = await TreeAsync(
            ("cart.cppm", "export module cart;\nexport int total();\nexport int first() { return 1; }\n"), ("cart.cpp", "module cart;\nint total() { return 1; }\n"), ("plain.c", "int plain(void) { return 1; }\n"),
            ("uses.cpp", "import cart;\nint main() { return total(); }\n"), ("split.cpp", "import\n  cart;\nint split() { return total(); }\n"), ("vector.cpp", "import <vector>;\nint vector() { return 1; }\n"),
            ("beside.cpp", "#define REGISTER(name)\nREGISTER(cart)\nimport cart;\nint beside() { return total(); }\n"), ("named.cpp", "#define SHOP(name) name\nimport SHOP(cart);\nint named() { return total(); }\n"),
            ("takes.hpp", "#define TAKES_CART \\\n  import cart\n"), ("macro.cpp", "#include \"takes.hpp\"\nTAKES_CART;\nint macro() { return total(); }\n"),
            ("bad.cpp", "#ifdef TAKES\nimport cart;\n#endif\n#define LOAD(module) load(module)\nint module = 1;\nint bad() { return missing(1) + LOAD(1); }\n"), ("brokencart.cppm", "export module broken;\nexport int broken() { return missing(1); }\n"),
            ("older.cppm", "export module older;\nexport int older() { return 1; }\n"), ("global.cppm", "module;\nint above();\nexport module global;\nexport int global() { return above(); }\n"));

        Compiles(tree, "x", [.. new[] { "cart.cppm", "cart.cpp", "uses.cpp", "split.cpp", "vector.cpp", "beside.cpp", "named.cpp", "macro.cpp", "bad.cpp", "brokencart.cppm" }.Select(file => (file, (string[])["-x", "c++", "-std=c++20"])), .. new[] { "older.cppm", "global.cppm" }.Select(file => (file, (string[])["-x", "c++", "-std=c++17"])), ("plain.c", [])]);

        // Of one its file names a file of the module is made, where the clang has a program that does; of what a macro names, and of a header, none.
        var makes = File.Exists((await ClangReadersTests.ClangAsync()).Program) && !OperatingSystem.IsMacOS();

        foreach (var file in (string[])["cart.cpp", "uses.cpp", "beside.cpp"])
        {
            var why = (await OfAsync(tree, file)).Lack?.Why;

            Assert.True(makes ? why is null : why?.Contains("; the C++20 module 'cart' could not be made: ", StringComparison.Ordinal) == true, $"{file}: {why}");
        }

        const string OfNone = " by words a macro or a header of it writes, or a header as one, and this tool makes none of those";

        // A clang of a newer C++ takes the words of an import on one line alone; one that makes no module reads neither.
        var split = (await OfAsync(tree, "split.cpp")).Lack?.Why;
        Assert.True(split is null || (makes ? !split.Contains("C++20 module", StringComparison.Ordinal) : split.Contains("; the C++20 module 'cart' could not be made: ", StringComparison.Ordinal)), split);

        foreach (var file in (string[])["vector.cpp", "named.cpp", "macro.cpp"])
        {
            Assert.EndsWith(OfNone, (await OfAsync(tree, file)).Lack?.Why, StringComparison.Ordinal);
        }

        // Read as an older C++ no clang knows a module, and Apple's knows none of C++20 either.
        const string IsOfOne = "; it is of a C++20 module, which this clang does not read as it is compiled";

        foreach (var file in (string[])["older.cppm", "global.cppm"])
        {
            Assert.EndsWith(IsOfOne, (await OfAsync(tree, file)).Lack?.Why, StringComparison.Ordinal);
        }

        var cart = await OfAsync(tree, "cart.cppm");
        var reads = cart.Lack is null;

        if (reads)
        {
            Assert.Empty(Marks(cart));
        }
        else
        {
            Assert.True(OperatingSystem.IsMacOS(), cart.Lack!.Why);
            Assert.EndsWith(IsOfOne, cart.Lack.Why, StringComparison.Ordinal);
            Assert.EndsWith(IsOfOne, (await OfAsync(tree, "brokencart.cppm")).Lack?.Why, StringComparison.Ordinal);
        }

        foreach (var file in reads ? (string[])["bad.cpp", "brokencart.cppm"] : ["bad.cpp"])
        {
            var broken = await OfAsync(tree, file);

            Assert.Null(broken.Lack);
            Assert.True(broken.Dynamic.Single(mark => mark.Kind == CodeGraphResolverMarks.Unbound).ToolFailed);
            var said = Assert.Single(Marks(broken));

            Assert.True(said.Contains("use of undeclared identifier 'missing'", StringComparison.Ordinal), $"{file}: {said}");
        }

        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        foreach (var (path, id) in ((string, string)[])[("cart.cppm", "cpp:first()"), ("cart.cpp", "cpp:total()"), ("plain.c", "c:plain")])
        {
            var unstated = Assert.Single(CodebaseAffected.Of(queries, [new GraphAffecting(path) { Id = id }], []).Unstated);

            Assert.Equal([path], unstated.Files);
            Assert.Equal(["c", "cpp"], unstated.Languages.Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// What GoogleTest's environment calls and what a program's own <c>main</c> does choose the tests of the programs their files are built into, those of a library it links among them, and of a
    /// file no build compiles, and none of another program's: told by CMake's own answer, read again with no source asked again as it configures anew. A library a program may open, a
    /// source no program holds, one not read and a build that lists its compiles alone say no program, so every test is chosen.
    /// </summary>
    [Fact]
    public async Task WhatRunsAroundAWholeProgram_ChoosesTheTestsOfItsProgramsAlone()
    {
        static string Test(string suite) => $"#include <gtest/gtest.h>\nTEST({suite}, Runs) {{ EXPECT_EQ(1, 1); }}\n";

        using var tree = await TreeAsync(
            ("open.hpp", "#pragma once\ninline int open() { return 1; }\ninline int begun() { return 1; }\ninline int registered() { return 1; }\n"),
            ("env.cpp", "#include <gtest/gtest.h>\n#include \"open.hpp\"\nclass Server : public ::testing::Environment { void SetUp() override { open(); } };\n::testing::Environment* server = ::testing::AddGlobalTestEnvironment(new Server);\nstatic int early = registered();\n"),
            ("main.cpp", "#include <gtest/gtest.h>\n#include \"open.hpp\"\nint main(int argc, char** argv) { begun(); ::testing::InitGoogleTest(&argc, argv); return RUN_ALL_TESTS(); }\n"),
            ("a.cpp", Test("A")), ("shared.cpp", Test("Shared")), ("b.cpp", Test("B")), ("late.cpp", Test("Late")));

        foreach (var (path, text) in ClangFrameworks.Headers)
        {
            tree.Write($"build/frameworks/{path}", text);
        }

        File.Delete(Path.Combine(tree.Tree, "build", "x", ClangCompiles.FileName));
        var options = $"-std=c++17 -isystem \"{Path.Combine(tree.Tree, "build", "frameworks").Replace('\\', '/')}\"";
        (string Name, string Type, string[] Sources, string[] Links) support = ("support", "STATIC_LIBRARY", ["env.cpp", "shared.cpp"], []);
        (string Name, string Type, string[] Sources, string[] Links) a = ("a", "EXECUTABLE", ["a.cpp"], ["support"]);
        (string Name, string Type, string[] Sources, string[] Links) b = ("b", "EXECUTABLE", ["main.cpp", "b.cpp"], []);

        await ConfigureAsync(1, support, a, b);

        Assert.Equal(["A.Runs", "Late.Runs", "Shared.Runs"], await ChosenAsync("cpp:open()"));
        Assert.Equal(["B.Runs", "Late.Runs"], await ChosenAsync("cpp:begun()"));

        // What runs as any program starts may be of one a test starts.
        Assert.Equal(["A.Runs", "B.Runs", "Late.Runs", "Shared.Runs"], await ChosenAsync("cpp:registered()"));

        // What the other program links now holds the environment too, and nothing was compiled otherwise.
        _asked.Clear();
        await ConfigureAsync(2, support, a, b with { Links = ["support"] });
        Assert.Empty(_asked);
        Assert.Equal(["A.Runs", "B.Runs", "Late.Runs", "Shared.Runs"], await ChosenAsync("cpp:open()"));
        Assert.Equal(["B.Runs", "Late.Runs", "Shared.Runs"], await ChosenAsync("cpp:begun()"));

        // A source a program gains is one of its tests' files.
        await ConfigureAsync(3, support, a, b with { Sources = ["main.cpp", "b.cpp", "late.cpp"] });
        Assert.Equal(["A.Runs", "Shared.Runs"], await ChosenAsync("cpp:open()"));
        Assert.Equal(["B.Runs", "Late.Runs"], await ChosenAsync("cpp:begun()"));

        // One that is opened as a program runs may be opened by any.
        await ConfigureAsync(4, support with { Type = "MODULE_LIBRARY" }, a with { Links = [] }, b with { Sources = ["main.cpp", "b.cpp", "late.cpp"] });
        Assert.Equal(["A.Runs", "B.Runs", "Late.Runs", "Shared.Runs"], await ChosenAsync("cpp:open()"));
        Assert.Equal(["B.Runs", "Late.Runs", "Shared.Runs"], await ChosenAsync("cpp:begun()"));

        // One no program links is run by one the build does not say.
        await ConfigureAsync(5, support, a with { Links = [] }, b with { Sources = ["main.cpp", "b.cpp", "late.cpp"] });
        Assert.Equal(["A.Runs", "B.Runs", "Late.Runs", "Shared.Runs"], await ChosenAsync("cpp:open()"));

        // One of a program's sources that is not read may take in any test.
        tree.Write("late.cpp", "#include \"nowhere.hpp\"\n" + Test("Late"));
        await ConfigureAsync(6, support, a, b with { Sources = ["main.cpp", "b.cpp", "late.cpp"] });
        Assert.Equal(["A.Runs", "Late.Runs", "Shared.Runs"], await ChosenAsync("cpp:open()"));
        Assert.Equal(["A.Runs", "B.Runs", "Late.Runs", "Shared.Runs"], await ChosenAsync("cpp:begun()"));

        async Task ConfigureAsync(int configure, params (string Name, string Type, string[] Sources, string[] Links)[] targets)
        {
            foreach (var (path, text) in ClangTrees.Answers(tree.Tree, configure, options, targets))
            {
                tree.Write($"{ClangTrees.Build}/{path}", text);
            }

            await tree.SyncAsync();
        }

        async Task<IReadOnlyList<string>> ChosenAsync(string id)
        {
            var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
            return [.. CodebaseAffected.Of(queries, [new GraphAffecting("open.hpp") { Id = id }], []).Tests.Select(test => queries.PartsOf(test.Id)[0].Node.Name).Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// A macro another joins the name of is marked, for some use of it may be told by nothing: that is said to who asks for the places of a macro, and says nothing of what else its header holds - no
    /// line there says <c>dynamic</c>, its outline tells of no place not bound, and the graph is sure of the file. A header with a place clang does not bind is as unsure as ever.
    /// </summary>
    [Fact]
    public async Task AMacroSomeUseOfWhichIsNotTold_MakesNothingElseOfItsHeaderDynamic()
    {
        const string Level = "#define LEVEL_debug 3\n#define LEVEL_trace 4\n#define LEVEL(name) LEVEL_##name\n#define KEPT(name) 1\nstruct Low { int size; };\nint low(int x);\n";
        using var tree = await TreeAsync(
            ("level.hpp", Level),
            ("called.hpp", $"#define CALLED_debug 3\n#define CALLED(name) CALLED_##name\nstruct Held {{ int size; }};\ntemplate <class T> int held(T one) {{ return one.count(); }}\n"),
            ("a.cpp", "#include \"level.hpp\"\n#include \"called.hpp\"\nint low(int x) { return x + LEVEL(debug) + CALLED(debug) + KEPT(trace); }\n"),
            ("notes.txt", "LEVEL_trace and Low\n"));

        await tree.SyncAsync();

        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal([(1, CodeGraphResolverMarks.UsesUntold), (2, CodeGraphResolverMarks.UsesUntold)], queries.ExtractOf("level.hpp")!.Dynamic.Select(mark => (mark.Line, mark.Kind)));
        Assert.False(queries.Dynamic("level.hpp"));
        Assert.Null(queries.UnsureOfFile("level.hpp"));
        Assert.Empty(queries.Unread("level.hpp"));
        Assert.True(queries.Dynamic("called.hpp"));
        Assert.StartsWith("line 4: ", Assert.Single(queries.Unread("called.hpp")), StringComparison.Ordinal);

        Assert.DoesNotContain("dynamic", await AskAsync("""{"op":"outline","path":"level.hpp"}"""), StringComparison.Ordinal);
        Assert.DoesNotContain("macro-uses", await AskAsync("""{"op":"sites","data":"Low"}"""), StringComparison.Ordinal);
        Assert.Contains("macro-uses (1 file(s))", await AskAsync("""{"op":"sites","data":"LEVEL_debug"}"""), StringComparison.Ordinal);

        // The macro itself, asked of: some use of it is told by nothing, whether the answer gives a caller or none. Its neighbours say nothing of it.
        const string Untold = "'LEVEL_debug' of level.hpp: this macro may be used where nothing says: ";

        foreach (var ask in (string[])["""{"op":"node","symbol":"LEVEL_debug"}""", """{"op":"related","symbol":"LEVEL_debug","relation":"callers"}""", """{"op":"around","symbol":"LEVEL_debug"}""", """{"op":"impact","symbol":"LEVEL_debug"}"""])
        {
            Assert.Contains($"{CodebaseGraphTool.NotWhole}: {Untold}", await AskAsync(ask), StringComparison.Ordinal);
            Assert.DoesNotContain(CodebaseGraphTool.NotWhole, await AskAsync(ask.Replace("LEVEL_debug", "Low", StringComparison.Ordinal)), StringComparison.Ordinal);
        }

        // One nothing is told to use is searched for by text, and a type nothing uses, which clang would have said, is not.
        Assert.Contains("notes.txt:1", await AskAsync("""{"op":"related","symbol":"LEVEL_trace","relation":"callers"}"""), StringComparison.Ordinal);
        Assert.DoesNotContain("notes.txt", await AskAsync("""{"op":"related","symbol":"Low","relation":"callers"}"""), StringComparison.Ordinal);

        Assert.True(queries.Unsure("cpp:LEVEL_debug"));
        Assert.False(queries.Unsure("cpp:Low"));
        Assert.False(queries.Unsure("cpp:low(int)"));
        Assert.StartsWith("line 1: this macro may be used where nothing says: ", Assert.Single(queries.UnreadOf(queries.Card("cpp:LEVEL_debug"))), StringComparison.Ordinal);
        Assert.Empty(queries.UnreadOf(queries.Card("cpp:Low")));

        async Task<string> AskAsync(string ask) => (await CodebaseGraphToolTests.AskAsync(CodebaseGraphToolTests.Tool(tree, queries, sync: false), ask)).Text;
    }

    /// <summary>
    /// A unit whose build says its files are written in another character set is read with each of them turned into UTF-8, where a character of two bytes would end a text otherwise, and stands as
    /// the files do: nothing is asked again of one that did not move.
    /// </summary>
    [Fact]
    public async Task AUnitOfAnotherCharacterSet_IsRead_AndStands()
    {
        using var tree = await TreeAsync(
            ("plain.hpp", "int plain();\n"), ("word.hpp", "\n"), ("a.cpp", "// \u00e9\n#include \"word.hpp\"\n#include \"plain.hpp\"\nint a() { return plain() + sizeof(word()); }\n"));

        // The second byte of the character is a backslash.
        File.WriteAllBytes(Path.Combine(tree.Tree, "word.hpp"), [.. "inline const char* word() { return \""u8, 0x95, 0x5C, .. "\"; }\n"u8]);
        Compiles(tree, "x", ("a.cpp", ["-finput-charset=CP932"]));

        var file = await OfAsync(tree, "a.cpp");

        Assert.Empty(Marks(file));
        Assert.Contains("4 calls plain -> cpp:plain()", Said(file));
        Assert.Contains("4 calls word -> cpp:word()", Said(file));

        // The one file is UTF-8 though its build names another set, which is said of it and nowhere else.
        Assert.Equal([(1, CodeGraphResolverMarks.OtherCharset)], file.Dynamic.Select(mark => (mark.Line, mark.Kind)));
        Assert.Empty((await OfAsync(tree, "word.hpp")).Dynamic);

        _asked.Clear();
        await tree.SyncAsync();
        Assert.Empty(_asked);
    }

    /// <summary>
    /// A file that is no UTF-8 is read in the character set its tree's builds name: a change of a function of it chooses the tests of that one, its body is served as it is written, and an edit of it writes it back in
    /// the set, or is refused for a letter the set does not hold. One read in a set that does not hold a byte of it is not read, naming that.
    /// </summary>
    [Theory]
    [InlineData("CP932", "shift_jis", "\u8868", new byte[] { 0x95, 0x5C })]
    [InlineData("CP1252", "windows-1252", "\u00e9", new byte[] { 0xE9 })]
    public async Task AFileOfAnotherCharacterSet_IsReadInTheOneItsBuildsName(string given, string set, string character, byte[] bytes)
    {
        using var tree = await CharsetTreeAsync(bytes, given);
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal((CodeFileStates.Parsed, set), (queries.Files["src/shop.hpp"].State, queries.Files["src/shop.hpp"].Charset));
        Assert.Null(queries.Files["tests/shop_test.cpp"].Charset);

        var tool = CodebaseGraphToolTests.Tool(tree, queries);
        Assert.Contains($"\"{character}\"", (await CodebaseGraphToolTests.AskAsync(tool, """{"op":"body","symbols":["one"]}""")).Text, StringComparison.Ordinal);
        Assert.Equal(
            $"'src/shop.hpp' is not changed: line 2 holds '\uD55C' (U+D55C), which '{set}', the character set the tree's builds name, does not hold",
            (await CodebaseGraphToolTests.AskAsync(tool, $$"""{"op":"edit","symbol":"one","hash":"#{{queries.Card("cpp:one()").Hash}}","text":"// \uD55C"}""")).Text.TrimEnd());
        Assert.Equal(Shop(bytes), await File.ReadAllBytesAsync(Path.Combine(tree.Tree, "src", "shop.hpp"), TestContext.Current.CancellationToken));

        _ = await CodebaseGraphToolTests.AskAsync(tool, $$"""{"op":"edit","symbol":"one","hash":"#{{queries.Card("cpp:one()").Hash}}","text":"inline const char* one() { return \"{{character}}{{character}}\"; }"}""");
        Assert.Equal(Shop([.. bytes, .. bytes]), await File.ReadAllBytesAsync(Path.Combine(tree.Tree, "src", "shop.hpp"), TestContext.Current.CancellationToken));

        tree.WriteBytes("src/shop.hpp", Shop(bytes, two: 3));
        var answer = (await OlderSideTests.AskAsync(tree, "src/shop.hpp")).Answer;

        Assert.Empty(answer.Lacking);
        Assert.Equal(["Shop.Two"], answer.Tests.Select(reached => reached.Test.Qualified));
    }

    /// <summary>
    /// What the builds name of the character set is told of what is kept of their answer while they stand as they did, and a file read in one is read again where they name another, though it did not move: in none
    /// where they name none, or several, or one that does not hold a byte of it, each said with why.
    /// </summary>
    [Fact]
    public async Task AFileOfAnotherCharacterSet_IsReadAgain_WhereItsBuildsNameAnother()
    {
        using var tree = await CharsetTreeAsync([0xE9], "CP1252");
        await tree.SyncAsync();
        Assert.Equal("windows-1252", (await ShopAsync()).Charset);

        // Kept beside the binding, and answered by while the builds stand: what is written there is what is said.
        var kept = Assert.Single(Directory.GetFiles(tree.Request().Run.GraphDirectory, "charset", SearchOption.AllDirectories));
        var before = await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(kept, before.Replace("=windows-1252", "=iso-8859-1", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        await tree.SyncAsync();
        Assert.Equal("iso-8859-1", (await ShopAsync()).Charset);

        CompilesIn(tree, "x", "CP1251");
        await tree.SyncAsync();
        Assert.Equal("windows-1251", (await ShopAsync()).Charset);

        CompilesIn(tree, "y", "CP1252");
        await tree.SyncAsync();
        Assert.Equal((CodeFileStates.Unreadable, null), ((await ShopAsync()).State, (await ShopAsync()).Charset));
        Assert.EndsWith("; the builds of its tree name several character sets, 'windows-1251', 'windows-1252'", (await ShopAsync()).Why, StringComparison.Ordinal);

        Directory.Delete(Path.Combine(tree.Tree, "build", "y"), recursive: true);
        CompilesIn(tree, "x", null);
        await tree.SyncAsync();
        Assert.EndsWith("; no build of its tree names the character set it is written in", (await ShopAsync()).Why, StringComparison.Ordinal);

        CompilesIn(tree, "x", "CP932");
        await tree.SyncAsync();
        Assert.EndsWith("; nor is it 'shift_jis', the character set the tree's builds name", (await ShopAsync()).Why, StringComparison.Ordinal);

        async Task<CodeGraphFileEntry> ShopAsync() => (await CodebaseGraphToolTests.QueriesAsync(tree)).Files["src/shop.hpp"];
    }

    /// <summary>
    /// A build that has written no list of its compiles yet names no set until it writes one, which the next sync reads; and one whose list cannot be read is why none is told, of the header it leaves unread, for that
    /// sync alone.
    /// </summary>
    [Fact]
    public async Task ABuildsList_NotWrittenYetOrNotRead_IsReadBySyncsAfter()
    {
        using var tree = await CharsetTreeAsync([0xE9], null);
        var list = Path.Combine(tree.Tree, "build", "x", "compile_commands.json");
        File.Delete(list);
        await tree.SyncAsync();
        Assert.EndsWith("; no build of its tree names the character set it is written in", (await ShopAsync()).Why, StringComparison.Ordinal);

        CompilesIn(tree, "x", "CP1252");

        using (Unreadable(list))
        {
            await tree.SyncAsync();
            var why = (await ShopAsync()).Why;
            Assert.Contains("; what character set its tree's builds name is not known: ", why, StringComparison.Ordinal);
            Assert.Contains("compile_commands.json", why, StringComparison.Ordinal);
        }

        await tree.SyncAsync();
        Assert.Equal("windows-1252", (await ShopAsync()).Charset);

        async Task<CodeGraphFileEntry> ShopAsync() => (await CodebaseGraphToolTests.QueriesAsync(tree)).Files["src/shop.hpp"];
    }

    /// <summary>The file at <paramref name="path"/> kept from every reader while it is held: opened by this process alone on Windows, and with no right to read it elsewhere, where an open file keeps no other from it.</summary>
    private static IDisposable Unreadable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        }

        var mode = File.GetUnixFileMode(path);
        File.SetUnixFileMode(path, UnixFileMode.None);
        return new Given(path, mode);
    }

    /// <summary>The rights of a file, given back at its end.</summary>
    private sealed class Given(string path, UnixFileMode mode) : IDisposable
    {
        public void Dispose()
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, mode);
            }
        }
    }

    /// <summary>A tree whose header holds <paramref name="bytes"/>, in no UTF-8, and is compiled with the character set <paramref name="charset"/>.</summary>
    internal async Task<CodebaseGraphTree> CharsetTreeAsync(byte[] bytes, string? charset)
    {
        var tree = await TreeAsync(
            ("src/shop.hpp", "\n"),
            ("tests/shop_test.cpp", "#include <gtest/gtest.h>\n#include \"../src/shop.hpp\"\nTEST(Shop, One) { EXPECT_EQ(1, sizeof(one())); }\nTEST(Shop, Two) { EXPECT_EQ(2, two()); }\n"));
        tree.WriteBytes("src/shop.hpp", Shop(bytes));
        await tree.CommitAsync();

        foreach (var (path, text) in ClangFrameworks.Headers)
        {
            tree.Write($"build/frameworks/{path}", text);
        }

        CompilesIn(tree, "x", charset);
        return tree;
    }

    internal static byte[] Shop(byte[] bytes, int two = 2) => [.. "#pragma once\ninline const char* one() { return \""u8, .. bytes, .. System.Text.Encoding.UTF8.GetBytes($"\"; }}\ninline int two() {{ return {two}; }}\n")];

    internal static void CompilesIn(CodebaseGraphTree tree, string build, string? charset)
        => Compiles(tree, build, ("tests/shop_test.cpp", ["-isystem", Path.Combine(tree.Tree, "build", "frameworks"), .. charset is null ? (string[])[] : [$"-finput-charset={charset}"]]));

    /// <summary>
    /// A file no build compiles that writes a macro's name uses what the macro's text names, however many macros on, and is said of an answer that gives some callers, as one that writes the name is; an
    /// operator is run by code that writes no name of it, so such a file is said of its answer alike.
    /// </summary>
    [Fact]
    public async Task AFileNoBuildCompiles_ThatUsesANodeByAMacro_OrAnOperator_IsSaid()
    {
        using var tree = await TreeAsync(
            ("low.hpp", "struct Coin { int size; };\nint low(int x);\nint other(int x);\nint operator+(Coin a, Coin b);\n#define LOW(x) low(x)\n#define LOWEST(x) LOW(x)\n"),
            ("a.cpp", "#include \"low.hpp\"\nint a(Coin one) { return low(1) + other(1) + (one + one); }\n"),
            ("loose.cpp", "#include \"low.hpp\"\nint loose() { return LOWEST(1); }\n"));
        Compiles(tree, "x", ("a.cpp", []));
        await tree.SyncAsync();

        Assert.StartsWith("1 file(s) is bound by no build, writing a name this answer reaches: ", Assert.Single(await OfAsync("low")), StringComparison.Ordinal);
        Assert.Equal(["1 file(s) no build binds write no 'operator+' (loose.cpp)"], await OfAsync("operator+"));
        Assert.Empty(await OfAsync("other"));

        async Task<IReadOnlyList<string>> OfAsync(string symbol)
            => (await CodebaseGraphToolTests.AskAsync(CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree), sync: false), $$"""{"op":"related","symbol":"{{symbol}}","relation":"callers"}""")).NotBound!;
    }

    /// <summary>A file whose compile holds an option that is not let through is never handed to clang, and says which.</summary>
    [Fact]
    public async Task AFileOfAnOptionNotLetThrough_IsNeverRead()
    {
        using var tree = await TreeAsync(("a.cpp", "int a() { return 1; }\n"));
        Compiles(tree, "x", ("a.cpp", ["-fplugin=evil.so"]));

        Assert.Equal(
            "'a.cpp' is compiled with '-fplugin=evil.so', which this tool does not know to be safe to hand clang",
            (await OfAsync(tree, "a.cpp")).Lack!.Why);
        Assert.Empty(_asked);
    }

    /// <summary>
    /// A change has clang read again each unit that reads the file changed and no other; a sync that finds nothing moved reads none;
    /// a build that compiles a file another way has that one read; and a header that comes under the name of one read has its unit read.
    /// </summary>
    [Fact]
    public async Task AChange_HasOnlyTheUnitsItReachesReadAgain()
    {
        using var tree = await TreeAsync(("one.h", "int one();\n"), ("one.cpp", "#include \"one.h\"\nint one() { return 1; }\n"), ("two.cpp", "int two() { return 2; }\n"));
        await tree.SyncAsync();
        await tree.SyncAsync();
        tree.Write("one.h", "int one();\nint more();\n");
        await tree.SyncAsync();
        Compiles(tree, "x", ("one.cpp", []), ("two.cpp", ["-DTWO"]));
        await tree.SyncAsync();
        tree.Write("sub/one.h", "int other();\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        Assert.Equal(["one.cpp two.cpp", "one.cpp", "two.cpp", "one.cpp"], _asked.Select(files => string.Join(' ', files)));
    }

    /// <summary>
    /// A file edited after the tree is listed and before clang reads it is bound by what clang read, and what it said is kept for
    /// nothing: the next sync reads it again, though by then the file is as the first listed it.
    /// </summary>
    [Fact]
    public async Task AFileEditedBeforeClangReadsIt_IsReadAgainAtTheNextSync()
    {
        const string Listed = "int one();\nint two();\nint use() { return one(); }\n";
        using var tree = await TreeAsync(("a.cpp", Listed));
        _meanwhile = () => tree.Write("a.cpp", Listed.Replace("return one", "return two", StringComparison.Ordinal));

        Assert.Equal(["3 calls two -> cpp:two()"], Said(await OfAsync(tree, "a.cpp")));

        _meanwhile = () => { };
        tree.Write("a.cpp", Listed);

        Assert.Equal(["3 calls one -> cpp:one()"], Said(await OfAsync(tree, "a.cpp")));
        Assert.Equal(2, _asked.Count);
    }

    /// <summary>
    /// A sync that finds nothing moved reads nothing of what clang said of a file, though each is no more what was written. The next
    /// change that asks for one has clang asked again of the units that say it, and of no other.
    /// </summary>
    [Fact]
    public async Task ASyncThatFindsNothingMoved_ReadsNoShareKept()
    {
        using var tree = await TreeAsync(("one.h", "inline int one() { return 1; }\n"), ("one.cpp", "#include \"one.h\"\nint first() { return one(); }\n"), ("two.cpp", "#include \"one.h\"\nint two() { return one(); }\n"), ("three.cpp", "int three() { return 3; }\n"));
        await tree.SyncAsync();
        var shares = Directory.GetFiles(Path.Combine(Directory.GetDirectories(tree.Run.GraphResolvedDirectory("base"), "shares", SearchOption.AllDirectories).Single()));

        // What the two sources say, and what a file that names nothing does: the header and the third say it alike.
        Assert.Equal(3, shares.Length);
        Assert.All(shares, share => File.WriteAllText(share, "none"));

        await tree.SyncAsync();
        Assert.Single(_asked);

        tree.Write("one.h", "inline int one() { return 2; }\n");
        Assert.Empty(Marks(await OfAsync(tree, "two.cpp")));
        Assert.Equal(["one.cpp three.cpp two.cpp", "one.cpp two.cpp"], _asked.Select(files => string.Join(' ', files)));
    }

    /// <summary>
    /// What a file names of a library is the same wherever the library stands - a template of it given a type of the file's own unnamed namespace, what its template runs of the tree given that, a macro and a
    /// function only its own file sees -, and two headers of one name are two, each by its path below the directory it is looked for in.
    /// </summary>
    [Fact]
    public async Task WhatALibraryDeclares_IsNamedAlike_WhereverTheLibraryStands()
    {
        using var first = new TempDirectory();
        using var second = new TempDirectory();
        using var third = new TempDirectory();

        foreach (var system in (TempDirectory[])[first, second])
        {
            system.WriteFile("lib/a/each.hpp", "#pragma once\n#define EACH(x) each(x)\ntemplate <class T> struct Held { T value; };\ntemplate <class T> int each(T t) { return t.run(); }\nstatic int own() { return 1; }\n");
            system.WriteFile("lib/b/each.hpp", "#pragma once\nstatic int own(int x) { return x; }\n");
        }

        // One a directory says nothing of the folder of.
        third.WriteFile("each.hpp", "#pragma once\nstatic int own(long x) { return 2; }\n");
        using var tree = await TreeAsync(("a.cpp", """
            #include <a/each.hpp>
            #include <b/each.hpp>
            #include <each.hpp>
            int helper() { return 1; }
            namespace { struct Shop { int run() { return helper(); } }; }
            int use() { Held<Shop> held; return each(Shop()) + EACH(held.value) + own() + own(1) + own(1L); }

            """));

        async Task<string> GivenAsync(TempDirectory system)
        {
            Compiles(tree, "x", ("a.cpp", ["-isystem", system.Combine("lib"), "-isystem", third.Path]));
            await tree.SyncAsync();
            return string.Join('\n', (await OfAsync(tree, "a.cpp")).References.Select(reference => $"{reference.From.Whole()} {reference.Kind} {reference.Name} -> {string.Join(' ', reference.Targets ?? [])}"));
        }

        var given = await GivenAsync(first);

        Assert.Equal(given, await GivenAsync(second));
        Assert.Equal(2, _asked.Count);
        Assert.DoesNotContain(Path.GetFileName(first.Path), given, StringComparison.Ordinal);
        Assert.Contains("cpp:use() calls own -> outside:each.hpp:c:@F@own#@a/each.hpp outside:each.hpp:c:@F@own#I#@b/each.hpp outside:each.hpp:c:@F@own#L#@each.hpp", given, StringComparison.Ordinal);
        Assert.Contains("cpp:use() instantiates Held -> outside:each.hpp:c:@S@Held>#$a.cpp@aN@S@Shop@a/each.hpp", given, StringComparison.Ordinal);
    }

    /// <summary>What gives a library's template a lambda is the code it was where a line above it is edited, though clang names that template by the place the lambda begins at.</summary>
    [Fact]
    public async Task WhatGivesALibraryALambda_IsTheSame_WhereTheCodeAboveItIsEdited()
    {
        using var system = new TempDirectory();
        system.WriteFile("each.hpp", "template <class F> int each(F f) { return f(1); }\n");
        using var tree = await TreeAsync(("a.cpp", "#include <each.hpp>\nint above() { return 1; }\nint use() { return each([](int x) { return x; }); }\n"));
        Compiles(tree, "x", ("a.cpp", ["-isystem", system.Path]));
        await tree.SyncAsync();
        var before = await GivenAsync();

        tree.Write("a.cpp", "#include <each.hpp>\nint above() { return 1 + 1; }\nint use() { return each([](int x) { return x; }); }\n");
        await tree.SyncAsync();

        Assert.Contains("each -> outside:each.hpp:", before, StringComparison.Ordinal);
        Assert.Equal(before, await GivenAsync());

        async Task<string> GivenAsync()
            => string.Join('\n', (await OfAsync(tree, "a.cpp")).References.Where(reference => reference.From.Whole() == "cpp:use()").Select(reference => $"{reference.Name} -> {string.Join(' ', reference.Targets ?? [])}"));
    }

    /// <summary>
    /// What an edit of one source costs is that source's: with twice the units, the same one unit asked, the same shares read and the same
    /// bytes written - what each unit says kept in a record of its own, and what they say of a header they share kept once.
    /// </summary>
    [Fact]
    public async Task AnEditOfOneSource_ReadsAndWritesTheSame_HoweverManyUnitsThereAre()
    {
        using var system = new TempDirectory();
        system.WriteFile("size.h", "typedef int size;\n");

        async Task<string> EditedAsync(int units)
        {
            using var tree = await TreeAsync(
            [
                ("shape.hpp", $"#include <size.h>\n{Header}"), ("a.cpp", "#include \"shape.hpp\"\nint a() { return helper(1); }\n"), ("helper.cpp", "#include \"shape.hpp\"\nint helper(int x) { return x; }\n"),
                .. Enumerable.Range(0, units).Select(unit => ($"u{unit}.cpp", $"#include \"shape.hpp\"\nint u{unit}(const Shape& s) {{ return s.twice({unit}) + helper(1); }}\n")),
            ]);
            Compiles(tree, "x", [.. new[] { "a.cpp", "helper.cpp" }.Concat(Enumerable.Range(0, units).Select(unit => $"u{unit}.cpp")).Select(file => (file, (string[])["-isystem", system.Path]))]);
            await tree.SyncAsync();
            _asked.Clear();
            _touched.Clear();
            tree.Write("a.cpp", "#include \"shape.hpp\"\nint a() { return helper(2) + 1; }\n");
            await tree.SyncAsync();
            return $"{string.Join(' ', Assert.Single(_asked))}; {string.Join(", ", _touched.GroupBy(one => one.What).OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => $"{one.Key} {one.Count()} of {one.Sum(touched => touched.Length)}"))}";
        }

        var few = await EditedAsync(4);

        Assert.StartsWith("a.cpp; ", few, StringComparison.Ordinal);
        Assert.Equal(few, await EditedAsync(8));
    }

    /// <summary>
    /// A tree is the same one by whichever path it is given: clang names its files by the build's spelling of them, which is another then, and each is bound as it was, read again where it
    /// changes, and bound as the older side of a change holds it.
    /// </summary>
    [Theory]
    [InlineData("short")]
    [InlineData("link")]
    public async Task ATree_IsBoundAlike_ByWhicheverPathItIsGiven(string spelling)
    {
        _ = await ClangReadersTests.ClangAsync();
        using var beside = new TempDirectory();
        var side = new CppInstanceOlderSide();
        using var tree = await side.TreeAsync([.. side.Files]);
        var edges = tree.Symbols().Edges;
        Assert.Contains(edges, edge => edge.To == "cpp:kept()");

        tree.GivenAs(Spelt(spelling, tree.Tree, beside));
        await tree.SyncAsync(rebuild: true);
        Assert.Empty(Marks((await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("tests/shop_test.cpp")!));
        Assert.Equal(edges, tree.Symbols().Edges);

        tree.Write(side.Changed, side.Newer.Removed);
        var answer = (await OlderSideTests.AskAsync(tree, side.Changed)).Answer;

        Assert.Empty(answer.Lacking);
        Assert.Equal([side.Test], answer.Tests.Select(reached => reached.Test.Qualified));
    }

    /// <summary>
    /// A header a change takes out is there on the older side of it, whichever path the tree is given by and however it is included, from another folder too: asked for as any is, or only where it is there, which says
    /// nothing where it is not.
    /// </summary>
    [Theory]
    [InlineData("own", false)]
    [InlineData("own", true)]
    [InlineData("link", false)]
    [InlineData("link", true)]
    [InlineData("short", false)]
    [InlineData("short", true)]
    [InlineData("own", false, "Gone.hpp")]
    [InlineData("own", true, "Gone.hpp")]
    public async Task AHeaderTakenOut_IsThereOnTheOlderSide_ByWhicheverPathTheTreeIsGiven(string spelling, bool isAsked, string named = "gone.hpp")
    {
        Assert.SkipWhen(OperatingSystem.IsLinux() && named != "gone.hpp", "Linux finds a file in its own letter case alone.");
        const string Gone = "src/gone.hpp";
        const string Place = "src/place.hpp";
        const string Without = "template <class T> int gone(T) { return 1; }";
        const string Uses = "\ninline int place() { return gone(1); }\ninline int kept() { return 1; }\n";
        var including = isAsked ? $"#if __has_include(\"{named}\")\n#include \"{named}\"\n#else\n{Without}\n#endif" : $"#include \"{named}\"";
        _ = await ClangReadersTests.ClangAsync();
        using var beside = new TempDirectory();
        using var tree = await new CppInstanceOlderSide().TreeAsync(
        [
            (Gone, "#pragma once\ninline int gone(int x) { return x; }\n"),
            (Place, $"#pragma once\n{including}{Uses}"),
            ("tests/shop_test.cpp", "#include <gtest/gtest.h>\n#include \"../src/place.hpp\"\n\nTEST(Shop, Prices) { EXPECT_EQ(1, place()); }\n\nTEST(Shop, Keeps) { EXPECT_EQ(1, kept()); }\n"),
        ]);
        tree.GivenAs(Spelt(spelling, tree.Tree, beside));
        await tree.SyncAsync(rebuild: true);
        File.Delete(Path.Combine(tree.Tree, "src", "gone.hpp"));
        var sides = new List<CodeFileSides> { await SideAsync(tree, Gone) };

        if (!isAsked)
        {
            tree.Write(Place, $"#pragma once\n{Without}{Uses}");
            sides.Add(await SideAsync(tree, Place));
        }

        var before = (await tree.Service.CompareAsync(tree.Request(), sides, reach: true, TestContext.Current.CancellationToken)).Before!;

        Assert.Null(before.Lacking);
        Assert.Contains(before.Changes, was => was.Change is { Id: "cpp:place()", Rebound: true });
        Assert.Contains("cpp:gone(int) -> cpp:place()", Steps(before));
        Assert.DoesNotContain(before.Changes, was => was.Change is { Id: "cpp:kept()" });

        var answer = (await Core.Orchestration.Flow.SidesAffected.AskAsync(tree.Service, tree.Request(), "change", "the change", sides, [], programs: false, _ => throw new Xunit.Sdk.XunitException("No changed file says how a build is made."), TestContext.Current.CancellationToken)).Answer;
        Assert.Empty(answer.Lacking);
        Assert.Contains("Shop.Prices", answer.Tests.Select(reached => reached.Test.Qualified));
    }

    /// <summary>The ways a source names a header of <c>src</c>, each by its name and what an <c>#include</c> writes before the header's own name and after; and whether the header's name is in another letter case.</summary>
    private static IEnumerable<(string Name, string Before, string After, bool IsOtherCase)> Namings()
    {
        yield return ("exact", "\"../src/", "\"", false);
        yield return ("dots", "\"../src/sub/../", "\"", false);
        yield return ("angle", "<", ">", false);
        yield return ("link", "\"../build/made/", "\"", false);

        if (!OperatingSystem.IsLinux())
        {
            yield return ("case", "\"../src/", "\"", true);
            yield return ("folder", "\"../SRC/", "\"", false);
            yield return ("linkcase", "\"../build/Made/", "\"", true);
        }

        // Windows takes a '..' by the path's text, so no build there names a file so.
        if (!OperatingSystem.IsWindows())
        {
            yield return ("past", "\"../build/below/../", "\"", false);
        }
    }

    /// <summary>
    /// A header is the tree's file however a source names it and whichever path the tree is given by (<see cref="ClangTreeFiles"/>): as the tree stands; and on the older side of a change, where it stands and what it
    /// takes in is gone, where it holds another text, and where it is gone with what it took in. Each naming has a source, a header and what that takes in of its own, so none is told by another's.
    /// </summary>
    [Theory]
    [InlineData("own", "now")]
    [InlineData("own", "stands")]
    [InlineData("own", "changed")]
    [InlineData("own", "gone")]
    [InlineData("link", "now")]
    [InlineData("link", "stands")]
    [InlineData("link", "changed")]
    [InlineData("link", "gone")]
    [InlineData("short", "now")]
    [InlineData("short", "stands")]
    [InlineData("short", "changed")]
    [InlineData("short", "gone")]
    public async Task AHeader_IsTheTreesFile_HoweverItIsNamed(string root, string side)
    {
        _ = await ClangReadersTests.ClangAsync();
        var namings = Namings().ToList();
        using var beside = new TempDirectory();
        using var tree = await new CppInstanceOlderSide().TreeAsync(
        [
            ("src/sub/kept.hpp", "#pragma once\n"),
            .. namings.SelectMany(naming => new[]
            {
                (Taken(naming.Name), $"#pragma once\ninline int taken{naming.Name}(int x) {{ return x; }}\n"),
                (Head(naming.Name), $"#pragma once\n#if __has_include(\"taken{naming.Name}.hpp\")\n#include \"taken{naming.Name}.hpp\"\n#endif\ntemplate <class T> int taken{naming.Name}(T) {{ return 1; }}\ninline int head{naming.Name}(int x) {{ return taken{naming.Name}(x); }}\n"),
                (Source(naming.Name), $"#include <gtest/gtest.h>\n#if __has_include({Named(naming)})\n#include {Named(naming)}\n#endif\ntemplate <class T> int head{naming.Name}(T) {{ return 1; }}\n\nTEST(Shop, {naming.Name}) {{ EXPECT_EQ(1, head{naming.Name}(1)); }}\n"),
            }),
        ]);
        TestLinks.DirectoryLink(PathIn(tree, "build/made"), PathIn(tree, "src"));
        TestLinks.DirectoryLink(PathIn(tree, "build/below"), PathIn(tree, "src/sub"));
        tree.Write(
            $"{ClangTrees.Build}/compile_commands.json",
            ClangTrees.CompilesOf(tree.Tree, [.. namings.Select(naming => (
                naming.IsOtherCase ? $"Tests/{naming.Name.ToUpperInvariant()}_test.cpp" : Source(naming.Name),
                new[] { "-isystem", PathIn(tree, "build/frameworks"), "-I", PathIn(tree, "src") }))]));
        tree.GivenAs(Spelt(root, tree.Tree, beside));
        await tree.SyncAsync(rebuild: true);

        if (side == "now")
        {
            foreach (var name in namings.Select(naming => naming.Name))
            {
                Assert.Contains($"7 calls head{name} -> cpp:head{name}(int)", Said(await OfAsync(tree, Source(name))));
                Assert.Contains($"6 calls taken{name} -> cpp:taken{name}(int)", Said(await OfAsync(tree, Head(name))));
            }

            return;
        }

        var sides = new List<CodeFileSides>();

        foreach (var path in namings.SelectMany(naming => side switch { "stands" => new[] { Taken(naming.Name) }, "changed" => [Head(naming.Name)], _ => [Head(naming.Name), Taken(naming.Name)] }))
        {
            if (side == "changed")
            {
                tree.Write(path, "#pragma once\n");
            }
            else
            {
                File.Delete(PathIn(tree, path));
            }

            sides.Add(await SideAsync(tree, path));
        }

        var before = (await tree.Service.CompareAsync(tree.Request(), sides, reach: true, TestContext.Current.CancellationToken)).Before!;

        Assert.Null(before.Lacking);
        var steps = Steps(before).ToHashSet();
        Assert.Equal(
            [],
            namings.SelectMany(naming => new[]
            {
                side == "changed" ? null : $"cpp:taken{naming.Name}(int) -> cpp:head{naming.Name}(int)",
                side == "stands" ? null : $"cpp:head{naming.Name}(int) -> cpp:{Source(naming.Name)}:Shop.{naming.Name}",
            }).OfType<string>().Where(step => !steps.Contains(step)));

        static string Taken(string name) => $"src/taken{name}.hpp";

        static string Head(string name) => $"src/head{name}.hpp";

        static string Source(string name) => $"tests/{name}_test.cpp";

        static string Named((string Name, string Before, string After, bool IsOtherCase) naming)
            => $"{naming.Before}{(naming.IsOtherCase ? "Head" : "head")}{naming.Name}.hpp{naming.After}";
    }

    /// <summary>A header a change takes out, by whose name clang then finds another, of the tree or of none of the graph's, is the one read on the older side.</summary>
    [Theory]
    [InlineData("include")]
    [InlineData("build/frameworks")]
    public async Task AHeaderTakenOut_IsReadOnTheOlderSide_WhereItHidAnother(string folder)
    {
        const string Config = "src/config.hpp";
        const string Tests = "tests/shop_test.cpp";

        // In another letter case, where the system finds it so.
        var other = $"{folder}/{(OperatingSystem.IsLinux() ? "config" : "Config")}.hpp";
        _ = await ClangReadersTests.ClangAsync();
        using var tree = await new CppInstanceOlderSide().TreeAsync(
        [
            (Config, "#pragma once\ninline int rate(int x) { return x; }\n"),
            (other, "#pragma once\ninline int rate(long) { return 1; }\n"),
            ("src/place.hpp", "#pragma once\n#include \"config.hpp\"\ninline int place() { return rate(1); }\n"),
            (Tests, $"#include <gtest/gtest.h>\n#include \"../src/place.hpp\"\n#include \"../{other}\"\n\nTEST(Shop, Prices) {{ EXPECT_EQ(1, place()); }}\n"),
        ]);
        tree.Write($"{ClangTrees.Build}/compile_commands.json", ClangTrees.CompilesOf(tree.Tree, (Tests, ["-isystem", PathIn(tree, "build/frameworks"), "-I", PathIn(tree, "include")])));
        File.Delete(PathIn(tree, Config));
        await tree.SyncAsync(rebuild: true);

        var before = (await tree.Service.CompareAsync(tree.Request(), [await SideAsync(tree, Config)], reach: true, TestContext.Current.CancellationToken)).Before!;

        Assert.Null(before.Lacking);
        Assert.Contains("cpp:rate(int) -> cpp:place()", Steps(before));
    }

    /// <summary>Each step between two declarations <paramref name="before"/> says there was and is no more.</summary>
    internal static IEnumerable<string> Steps(GraphBefore before)
        => before.Steps.SelectMany(from => from.Value.Select(step => $"{from.Key[(from.Key.IndexOf(' ') + 1)..]} -> {step.To[(step.To.IndexOf(' ') + 1)..]}"));

    private static string PathIn(CodebaseGraphTree tree, string path) => Path.Combine([tree.Tree, .. path.Split('/')]);

    /// <summary>What <paramref name="path"/> held in the last commit, and what it holds now.</summary>
    internal static async Task<CodeFileSides> SideAsync(CodebaseGraphTree tree, string path)
    {
        var now = Path.Combine(tree.Tree, path);
        return new(
            path,
            new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", $"HEAD:{path}")).Trim()),
            File.Exists(now) ? new CodeFileSide.Bytes(now, Core.FileSystem.FileContentHash.Of(await File.ReadAllBytesAsync(now, TestContext.Current.CancellationToken))) : new CodeFileSide.None());
    }

    /// <summary>A header asked for by <c>__has_include</c> has its unit read again where it comes, and where it goes, though no file that was read moved; one of another name has none.</summary>
    [Fact]
    public async Task AHeaderAskedForByHasInclude_HasItsUnitReadAgain_WhereItComesAndGoes()
    {
        using var tree = await TreeAsync(
            ("own.hpp", "#pragma once\nint own();\n"),
            ("a.cpp", "#include \"own.hpp\"\n#if __has_include(\"late.hpp\")\n#include \"late.hpp\"\n#else\nint late(long);\n#endif\nint use() { return late(1); }\n"),
            ("b.cpp", "int b() { return 1; }\n"));

        Assert.Equal(["7 calls late -> cpp:late(long)"], Said(await OfAsync(tree, "a.cpp")));

        tree.Write("other.hpp", "int other();\n");
        await tree.CommitAsync();
        Assert.Equal(["7 calls late -> cpp:late(long)"], Said(await OfAsync(tree, "a.cpp")));

        tree.Write("late.hpp", "#pragma once\nint late(int);\n");
        await tree.CommitAsync();
        Assert.Contains("7 calls late -> cpp:late(int)", Said(await OfAsync(tree, "a.cpp")));

        File.Delete(Path.Combine(tree.Tree, "late.hpp"));
        await tree.CommitAsync();
        Assert.Equal(["7 calls late -> cpp:late(long)"], Said(await OfAsync(tree, "a.cpp")));
        Assert.Equal(["a.cpp b.cpp", "a.cpp", "a.cpp"], _asked.Select(files => string.Join(' ', files)));
    }

    /// <summary>So where a link in the tree leads elsewhere, one a build made or one the repository holds, neither file it led to moved: and what is then changed in the file it leads to moves the unit.</summary>
    [Theory]
    [InlineData("build/led")]
    [InlineData("include/led")]
    public async Task ALinkInTheTreeLedElsewhere_HasItsUnitReadAgain(string link)
    {
        using var tree = await TreeAsync(
            ("src/a/config.hpp", "#pragma once\nusing Kind = int;\n"),
            ("src/b/config.hpp", "#pragma once\nusing Kind = long;\n"),
            ("include/kept.hpp", "#pragma once\n"),
            ("a.cpp", $"#include \"{link}/config.hpp\"\nint late(int);\nint late(long);\nint use() {{ return late(Kind(1)); }}\n"),
            ("b.cpp", "#include \"src/a/config.hpp\"\nint b() { return 1; }\n"));
        TestLinks.DirectoryLink(PathIn(tree, link), PathIn(tree, "src/a"));
        await tree.CommitAsync();
        Assert.Contains("4 calls late -> cpp:late(int)", Said(await OfAsync(tree, "a.cpp")));
        _asked.Clear();

        TestLinks.RemoveDirectoryLink(PathIn(tree, link));
        TestLinks.DirectoryLink(PathIn(tree, link), PathIn(tree, "src/b"));
        await tree.CommitAsync();
        Assert.Contains("4 calls late -> cpp:late(long)", Said(await OfAsync(tree, "a.cpp")));

        tree.Write("src/b/config.hpp", "#pragma once\nusing Kind = int;\n");
        await tree.CommitAsync();
        Assert.Contains("4 calls late -> cpp:late(int)", Said(await OfAsync(tree, "a.cpp")));
        Assert.Equal(["a.cpp", "a.cpp"], _asked.Select(files => string.Join(' ', files)));
    }

    /// <summary>The older side of a change that leads a link of the tree elsewhere is said to be read by nothing: what the link held is a place, and no text of C or C++.</summary>
    [Fact]
    public async Task ALinkOfTheTreeAChangeLedElsewhere_HasTheOlderSideSaidUnread()
    {
        const string Link = "include/config.hpp";
        using var tree = await TreeAsync(
            ("src/a.hpp", "#pragma once\nusing Kind = int;\n"),
            ("src/b.hpp", "#pragma once\nusing Kind = long;\n"),
            ("include/kept.hpp", "#pragma once\n"),
            ("a.cpp", $"#include \"{Link}\"\nint late(int);\nint late(long);\nint use() {{ return late(Kind(1)); }}\n"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(PathIn(tree, Link), Path.Combine("..", "src", "a.hpp")));
        await tree.CommitAsync();
        await tree.SyncAsync();
        File.Delete(PathIn(tree, Link));
        File.CreateSymbolicLink(PathIn(tree, Link), Path.Combine("..", "src", "b.hpp"));
        using var kept = new TempDirectory();
        kept.WriteFile("now", "../src/b.hpp");
        var now = new CodeFileSide.Bytes(kept.Combine("now"), Core.FileSystem.FileContentHash.Of(await File.ReadAllBytesAsync(kept.Combine("now"), TestContext.Current.CancellationToken)));
        var side = new CodeFileSides(Link, new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", $"HEAD:{Link}")).Trim()), now);

        var before = (await tree.Service.CompareAsync(tree.Request(), [side], reach: true, TestContext.Current.CancellationToken)).Before!;

        Assert.Contains($"'{Link}' is a link, and where it led is not told", Assert.Single(before.Lacking!).Lack.Why, StringComparison.Ordinal);
    }

    /// <summary>A unit is read again where a link outside the tree by which it names a library leads to another version, though the one it led to stands as it did.</summary>
    [Fact]
    public async Task ALinkToALibraryLedElsewhere_HasItsUnitReadAgain()
    {
        using var library = new TempDirectory();

        foreach (var (version, kind) in new[] { ("1.0", "int"), ("2.0", "long") })
        {
            Directory.CreateDirectory(library.Combine(version));
            await File.WriteAllTextAsync(library.Combine(version, "sdk.hpp"), $"#pragma once\nusing Kind = {kind};\n", TestContext.Current.CancellationToken);
        }

        var current = library.Combine("current");
        TestLinks.DirectoryLink(current, library.Combine("1.0"));
        using var tree = await TreeAsync(("a.cpp", "#include <sdk.hpp>\nint late(int);\nint late(long);\nint use() { return late(Kind(1)); }\n"), ("b.cpp", "int b() { return 1; }\n"));
        Compiles(tree, "x", ("a.cpp", ["-isystem", current]), ("b.cpp", []));
        Assert.Contains("4 calls late -> cpp:late(int)", Said(await OfAsync(tree, "a.cpp")));
        _asked.Clear();

        TestLinks.RemoveDirectoryLink(current);
        TestLinks.DirectoryLink(current, library.Combine("2.0"));
        await tree.SyncAsync();

        Assert.Contains("4 calls late -> cpp:late(long)", Said(await OfAsync(tree, "a.cpp")));
        Assert.Equal(["a.cpp"], _asked.Select(files => string.Join(' ', files)));
    }

    /// <summary>So where a file outside the graph asks for it, as a fetched library does for the project's own settings.</summary>
    [Fact]
    public async Task AHeaderALibraryAsksFor_HasItsUnitReadAgain_WhereItComes()
    {
        using var tree = await TreeAsync(
            ("a.cpp", "#include \"build/lib/lib.hpp\"\nint use() { return late(1); }\n"),
            ("b.cpp", "int b() { return 1; }\n"));
        tree.Write("build/lib/lib.hpp", "#pragma once\n#if __has_include(\"../../late.hpp\")\n#include \"../../late.hpp\"\n#else\nint late(long);\n#endif\n");
        await tree.SyncAsync(rebuild: true);
        Assert.DoesNotContain("2 calls late -> cpp:late(int)", Said(await OfAsync(tree, "a.cpp")));
        _asked.Clear();

        tree.Write("late.hpp", "#pragma once\nint late(int);\n");
        await tree.CommitAsync();

        Assert.Contains("2 calls late -> cpp:late(int)", Said(await OfAsync(tree, "a.cpp")));
        Assert.Equal(["a.cpp"], _asked.Select(files => string.Join(' ', files)));
    }

    /// <summary>The tree at <paramref name="folder"/> as <paramref name="spelling"/> names it: by its own path, a link to it, or its short name.</summary>
    private static string Spelt(string spelling, string folder, TempDirectory beside)
    {
        if (spelling == "link")
        {
            var link = beside.Combine("linked");
            TestLinks.DirectoryLink(link, folder);
            return link;
        }

        if (spelling != "short")
        {
            return folder;
        }

        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names a place by a short name.");
        var named = TestLinks.ShortOf(folder);
        Assert.SkipUnless(named?.Contains('~', StringComparison.Ordinal) == true, "This volume keeps no short names.");
        return named!;
    }

    /// <summary>
    /// What the instances of a tree's templates come to is said once a unit, whatever header a place that uses one stands in: with twice the headers, or twice the
    /// sources, no more than twice is kept, and a header more costs the same however long what its places come to is.
    /// </summary>
    [Fact]
    public async Task WhatInstancesRun_IsKeptOnceAUnit_HoweverManyHeadersUseThem()
    {
        async Task<int> KeptAsync(int headers, int sources, int length)
        {
            var steps = Enumerable.Range(0, length).ToList();
            var all = Enumerable.Range(0, headers).ToList();
            using var tree = await TreeAsync(
            [
                ("chain.hpp", "#pragma once\n" + string.Concat(steps.Select(at => $"inline int own{at}(int x) {{ return x; }}\ntemplate <class T> int step{at}(T x) {{ return own{at}(x) + {(at == 0 ? "0" : $"step{at - 1}(x)")}; }}\n"))),
                .. all.Select(at => ($"h{at}.hpp", $"#pragma once\n#include \"chain.hpp\"\ninline int place{at}() {{ return step{length - 1}(1); }}\n")),
                .. Enumerable.Range(0, sources).Select(at => ($"s{at}.cpp", string.Concat(all.Select(header => $"#include \"h{header}.hpp\"\n")) + $"int source{at}() {{ return 1; }}\n")),
            ]);
            await tree.SyncAsync();
            var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
            return queries.Files.Keys.Where(ClangTrees.Is).Select(path => queries.ExtractOf(path)!).Sum(extract => extract.References.Count + (extract.Edges?.Count ?? 0));
        }

        var kept = await KeptAsync(2, 2, 4);

        Assert.InRange(await KeptAsync(4, 2, 4), kept + 1, 2 * kept);
        Assert.InRange(await KeptAsync(2, 4, 4), kept + 1, 2 * kept);
        Assert.Equal(await KeptAsync(4, 2, 4) - kept, await KeptAsync(4, 2, 8) - await KeptAsync(2, 2, 8));
    }

    /// <summary>
    /// A place of a header is linked to what its instance runs by each source that takes it in: by a sync of another process, and in a worktree by its own; and a source
    /// that is compiled no more, or is gone, takes its links from the header's place with it, and no other's.
    /// </summary>
    [Fact]
    public async Task AHeadersPlace_IsLinkedThroughEachSourceThatTakesItIn_WhileItDoes()
    {
        const string Taking = "#include \"place.hpp\"\nint b() { return place(); }\n";
        using var tree = await TreeAsync(
            ("place.hpp", "#pragma once\ninline int one(int x) { return x; }\ninline int two(int x) { return x; }\ntemplate <class T> int shown(T x) { return one(x); }\ninline int place() { return shown(1); }\n"),
            ("a.cpp", "#include \"place.hpp\"\nint a() { return place(); }\n"),
            ("b.cpp", Taking));

        async Task<IReadOnlyList<string>> LinksAsync(string? agent = null, string? worktree = null)
        {
            _ = agent is null ? await tree.SyncAsync() : await tree.SyncViewAsync(agent, worktree!);
            var queries = new CodebaseGraphQueries((await tree.CheckAsync(agent, worktree)).Read);
            return [.. queries.Files.Keys.Where(ClangTrees.Is).Order(StringComparer.Ordinal).SelectMany(path => (queries.ExtractOf(path)!.Edges ?? []).Where(edge => CodeGraphGeneratedMember.Is(edge.From)).Select(edge => $"{path}: {End(edge.From)} -> {End(edge.To)}"))];
        }

        static string End(string id) => CodeGraphGeneratedMember.Is(id) ? CodeGraphGeneratedMember.SymbolOf(id).Split(" #")[0] : id;
        static string[] Of(string source, string run) => [$"{source}: shown -> cpp:{run}(int)", $"{source}: shown in cpp:place() -> shown"];

        Assert.Equal([.. Of("a.cpp", "one"), .. Of("b.cpp", "one")], (await LinksAsync()).Order(StringComparer.Ordinal));
        Assert.Contains("5 calls shown -> cpp:shown(T) generated:place.hpp:shown in cpp:place()", Said(await OfAsync(tree, "place.hpp")));

        var worktree = await tree.WorktreeAsync("w1");
        CodebaseGraphTree.WriteIn(worktree, "build/x/compile_commands.json", ClangTrees.CompilesOf(worktree, ("a.cpp", []), ("b.cpp", [])));
        CodebaseGraphTree.WriteIn(worktree, "place.hpp", (await File.ReadAllTextAsync(Path.Combine(worktree, "place.hpp"), TestContext.Current.CancellationToken)).Replace("return one(x)", "return two(x)", StringComparison.Ordinal));
        Assert.Equal([.. Of("a.cpp", "two"), .. Of("b.cpp", "two")], (await LinksAsync("w1", worktree)).Order(StringComparer.Ordinal));
        Assert.Equal([.. Of("a.cpp", "one"), .. Of("b.cpp", "one")], (await LinksAsync()).Order(StringComparer.Ordinal));

        tree.Restarted();
        Compiles(tree, "x", ("a.cpp", []));
        Assert.Equal(Of("a.cpp", "one"), await LinksAsync());

        Compiles(tree, "x", ("a.cpp", []), ("b.cpp", []));
        Assert.Equal(4, (await LinksAsync()).Count);

        File.Delete(Path.Combine(tree.Tree, "a.cpp"));
        Compiles(tree, "x", ("b.cpp", []));
        await tree.CommitAsync();
        Assert.Equal(Of("b.cpp", "one"), await LinksAsync());
    }

    /// <summary>
    /// A body that moves to another source, its header as it was, is where the header's declaration and each caller lead, and never where
    /// it stood: a caller in a unit nothing of which moved, though the body spells its parameter another way there.
    /// </summary>
    [Fact]
    public async Task ABodyThatMoves_IsWhereItsCallersLead()
    {
        using var tree = await TreeAsync(
            ("shape.hpp", "int helper(signed x);\n"), ("first.cpp", "#include \"shape.hpp\"\nint helper(int x) { return x; }\n"), ("second.cpp", "#include \"shape.hpp\"\n"),
            ("main.cpp", "#include \"shape.hpp\"\nint use() { return helper(1); }\n"));

        Assert.Equal(["2 calls helper -> cpp:helper(int)"], Said(await OfAsync(tree, "main.cpp")));
        Assert.Equal([("cpp:helper(signed)", "cpp:helper(int)")], (await OfAsync(tree, "shape.hpp")).Edges!.Select(edge => (edge.From, edge.To)));

        tree.Write("first.cpp", "#include \"shape.hpp\"\n");
        Assert.Equal(["2 calls helper -> cpp:helper(signed)"], Said(await OfAsync(tree, "main.cpp")));
        Assert.Null((await OfAsync(tree, "shape.hpp")).Edges);

        tree.Write("second.cpp", "#include \"shape.hpp\"\nint helper(const int x) { return x; }\n");
        Assert.Equal(["2 calls helper -> cpp:helper(const int)"], Said(await OfAsync(tree, "main.cpp")));
        Assert.Equal([("cpp:helper(signed)", "cpp:helper(const int)")], (await OfAsync(tree, "shape.hpp")).Edges!.Select(edge => (edge.From, edge.To)));
        Assert.DoesNotContain(_asked.Skip(1), files => files.Contains("main.cpp"));
    }

    /// <summary>A header read under other defines by another unit is linked to all either links it to, whichever is read again.</summary>
    [Fact]
    public async Task AHeaderReadUnderOtherDefines_IsLinkedToWhatEitherSays()
    {
        const string Choice = "int left();\nint right();\n#ifdef LEFT\n#define SIDE left\n#else\n#define SIDE right\n#endif\ninline int side() { return SIDE(); }\n";
        using var tree = await TreeAsync(("side.hpp", Choice), ("a.cpp", "#define LEFT\n#include \"side.hpp\"\nint a() { return side(); }\n"), ("b.cpp", "#include \"side.hpp\"\nint b() { return side(); }\n"));

        async Task<IReadOnlyList<string>> CallsAsync() => [.. Said(await OfAsync(tree, "side.hpp")).Where(said => said.StartsWith("8 calls", StringComparison.Ordinal))];

        Assert.Equal(["8 calls left -> cpp:left()", "8 calls right -> cpp:right()"], await CallsAsync());

        tree.Write("b.cpp", "#include \"side.hpp\"\nint b() { return side() + 1; }\n");
        Assert.Equal(["8 calls left -> cpp:left()", "8 calls right -> cpp:right()"], await CallsAsync());

        tree.Write("a.cpp", "#include \"side.hpp\"\nint a() { return side(); }\n");
        Assert.Equal(["8 calls right -> cpp:right()"], await CallsAsync());
    }

    /// <summary>
    /// What this machine could not read a unit by is what its project lacks, so every test of it runs: a header made for another clang, said
    /// with the clang and in the header's words, and asked again only once something it was read of moves; a child that ended, asked
    /// again at the next sync though nothing did.
    /// </summary>
    [Fact]
    public async Task AUnitThisMachineCouldNotRead_IsWhatItsProjectLacks()
    {
        using var system = new TempDirectory();
        system.WriteFile("newer.h", "#error expected Clang 99.0.0 or newer\n");
        using var tree = await TreeAsync(("a.cpp", "#include <newer.h>\nint a();\n"), ("own.h", "int own();\n"), ("b.cpp", "#include \"own.h\"\n#pragma clang __debug crash\n"));
        Compiles(tree, "x", ("a.cpp", ["-isystem", system.Path]));

        var why = (await OfAsync(tree, "a.cpp")).Lack!.Why;

        Assert.Contains("clang version ", why, StringComparison.Ordinal);
        Assert.Contains(" could not read 'a.cpp' as the build compiles it: ", why, StringComparison.Ordinal);
        Assert.EndsWith("error: expected Clang 99.0.0 or newer", why, StringComparison.Ordinal);
        await tree.SyncAsync();
        Assert.Equal(["a.cpp"], Assert.Single(_asked));

        system.WriteFile("newer.h", "int now();\n");
        Assert.True((await OfAsync(tree, "a.cpp")).Bound);
        Assert.Equal(2, _asked.Count);

        Compiles(tree, "x", ("b.cpp", []));
        Assert.EndsWith(": clang crashed reading it", (await OfAsync(tree, "b.cpp")).Lack!.Why, StringComparison.Ordinal);
        Assert.NotNull((await OfAsync(tree, "own.h")).Lack);
        Assert.Equal([["b.cpp"], ["b.cpp"]], _asked.Skip(2));
    }

    /// <summary>A build that sanitizes and one whose sources CMake compiles together bind each source as any other does.</summary>
    [Fact]
    public async Task ASanitizedBuild_AndOneThatCompilesSourcesTogether_BindEachSource()
    {
        using var tree = await TreeAsync(("a.cpp", "int a() { return 1; }\n"), ("b.cpp", "int a();\nint b() { return a(); }\n"));
        const string Unity = "build/x/CMakeFiles/shop.dir/Unity/unity_0_cxx.cxx";
        tree.Write(Unity, $"#include \"{Path.Combine(tree.Tree, "a.cpp").Replace('\\', '/')}\"\n#include \"{Path.Combine(tree.Tree, "b.cpp").Replace('\\', '/')}\"\n");
        Compiles(tree, "x", (Unity, ["-fsanitize=address", "-fprofile-instr-generate", "-fcoverage-mapping"]));

        var bound = await OfAsync(tree, "b.cpp");

        Assert.Empty(Marks(bound));
        Assert.Null(bound.Lack);
        Assert.Equal(["2 calls a -> cpp:a()"], Said(bound));
        Assert.Null((await OfAsync(tree, "a.cpp")).Lack);
    }

    /// <summary>
    /// What a test framework's macro and another macro's text say is the file's own, and is told whenever the file is bound: after a sync that had no build
    /// to bind it by, and after one whose header did not compile, as if neither had been.
    /// </summary>
    [Fact]
    public async Task WhatAMacroSays_OutlivesASyncThatBoundTheFileToNothing()
    {
        const string Whole = "#pragma once\n#include <gtest/gtest.h>\n#include <boost/test/unit_test.hpp>\nstruct Filled : testing::Test { };\nstruct Store { void setup(); };\n";
        using var tree = await TreeAsync(
            ("filled.hpp", Whole),
            ("test.cpp", "#include \"filled.hpp\"\n#define ONE 1\n#define TWO (ONE + ONE)\nTEST_F(Filled, Holds) { }\nBOOST_FIXTURE_TEST_SUITE(shop, Store)\nBOOST_AUTO_TEST_CASE(Sells) { }\nBOOST_AUTO_TEST_SUITE_END()\n"));

        foreach (var (path, text) in ClangFrameworks.Headers)
        {
            tree.Write($"build/frameworks/{path}", text);
        }

        File.Delete(Path.Combine(tree.Tree, "build", "x", "compile_commands.json"));
        Assert.NotNull((await OfAsync(tree, "test.cpp")).Lack);

        Compiles(tree, "x", ("test.cpp", ["-isystem", Path.Combine(tree.Tree, "build", "frameworks")]));
        var built = Said(await OfAsync(tree, "test.cpp"));

        Assert.Contains(built, said => said.StartsWith("3 uses ONE -> cpp:", StringComparison.Ordinal));
        Assert.Contains(built, said => said.StartsWith("4 instantiates Filled -> cpp:Filled", StringComparison.Ordinal));
        Assert.Contains(built, said => said.Contains(" calls setup -> cpp:Store.setup()", StringComparison.Ordinal));

        tree.Write("filled.hpp", Whole + "broken\n");
        Assert.NotEmpty(Marks(await OfAsync(tree, "test.cpp")));
        tree.Write("filled.hpp", Whole);
        Assert.Equal(built, Said(await OfAsync(tree, "test.cpp")));
    }

    /// <summary>The body of a template's function in a source, which asks there for the instances others use, is where a call of it from another unit leads, as any body is.</summary>
    [Fact]
    public async Task ATemplatesBodyInAnotherSource_IsWhereItsCallersLead()
    {
        using var tree = await TreeAsync(
            ("foo.hpp", "template <class T> struct Foo { void run(signed n); };\ntemplate <class T> int sum(signed n);\n"),
            ("foo.cpp", "#include \"foo.hpp\"\ntemplate <class T> void Foo<T>::run(int n) { }\ntemplate <class T> int sum(int n) { return n; }\ntemplate struct Foo<int>;\ntemplate int sum<int>(int);\n"),
            ("main.cpp", "#include \"foo.hpp\"\nint use() {\n  Foo<int>().run(1);\n  return sum<int>(1);\n}\n"));

        var main = Said(await OfAsync(tree, "main.cpp"));

        Assert.Contains("3 calls run -> cpp:Foo.run(int)", main);
        Assert.Contains("4 calls sum -> cpp:sum(int)", main);
        Assert.Empty(Marks(await OfAsync(tree, "main.cpp")));
    }

    /// <summary>
    /// A template's body its header holds under a condition is where a caller that reads the header without it leads, and is said once
    /// with what the header says: twice the units that read it so write no record that names it.
    /// </summary>
    [Fact]
    public async Task ATemplatesBodyUnderACondition_IsItsHeadersToSay_HoweverManyUnitsReadIt()
    {
        async Task<int> KeptAsync(int units)
        {
            using var tree = await TreeAsync([
                ("sum.hpp", "#pragma once\ntemplate <class T> int sum(signed n);\ntemplate <class T> int all(signed n);\ntemplate <class T> int all(int n) { return n; }\n#ifdef SUM_BODIES\ntemplate <class T> int sum(int n) { return n; }\n#endif\n"),
                ("far.hpp", "#pragma once\ntemplate <class T> int far(signed n);\n#ifdef SUM_BODIES\n#include \"far.inl\"\n#endif\n"),
                ("far.inl", "template <class T> int far(int n) { return n; }\n"),
                ("main.cpp", "#include \"sum.hpp\"\n#include \"far.hpp\"\nint use() { return sum<int>(1) + far<int>(1); }\n"),
                .. Enumerable.Range(0, units).Select(unit => ($"u{unit}.cpp", $"#define SUM_BODIES\n#include \"sum.hpp\"\n#include \"far.hpp\"\nint u{unit}() {{ return sum<int>(1); }}\n"))]);

            var main = Said(await OfAsync(tree, "main.cpp"));
            Assert.Contains("3 calls sum -> cpp:sum(int)", main);
            Assert.Contains("3 calls far -> cpp:far(int)", main);
            var place = tree.Run.GraphResolvedDirectory("base");
            Assert.DoesNotContain(Directory.GetDirectories(place, "units", SearchOption.AllDirectories).SelectMany(Directory.GetFiles), record => File.ReadAllText(record).Contains("sum(", StringComparison.Ordinal) || File.ReadAllText(record).Contains("all(", StringComparison.Ordinal) || File.ReadAllText(record).Contains("far(", StringComparison.Ordinal));
            return Directory.GetDirectories(place, "shares", SearchOption.AllDirectories).SelectMany(Directory.GetFiles).Count(share => Inflated(share).StartsWith("[[", StringComparison.Ordinal));
        }

        Assert.Equal(2, await KeptAsync(4));
        Assert.Equal(2, await KeptAsync(8));
    }

    /// <summary>
    /// Which files the graph links is what clang is told, so a header kept out and then linked has its units read again though no file moved, and is
    /// bound by them.
    /// </summary>
    [Fact]
    public async Task AHeaderTheGraphComesToLink_HasItsUnitsReadAgain()
    {
        using var tree = await TreeAsync(("made.hpp", "// @generated\n#pragma once\nclass Made { public: int one() const { return 1; } };\n"), ("a.cpp", "#include \"made.hpp\"\nint a(const Made& made) { return made.one(); }\n"));

        Assert.DoesNotContain(Said(await OfAsync(tree.Shaped(CodebaseGraphShape.Default with { ExcludeGenerated = true }), "a.cpp")), said => said.Contains("cpp:Made", StringComparison.Ordinal));
        Assert.Contains("2 calls one -> cpp:Made.one()const", Said(await OfAsync(tree.Shaped(CodebaseGraphShape.Default), "a.cpp")));
        Assert.Empty(Marks(await OfAsync(tree, "made.hpp")));
        Assert.Equal([["a.cpp"], ["a.cpp"]], _asked);
    }

    /// <summary>A header a build makes, before it has: the project lacks it, said with what makes it, and the file is no error's of its own; once it is there its units are read again.</summary>
    [Fact]
    public async Task AHeaderNoBuildMadeYet_IsWhatTheProjectLacks()
    {
        using var tree = await TreeAsync(("a.cpp", "#include \"made/shop.pb.h\"\nint a() { return shop(); }\n"));
        Compiles(tree, "x", ("a.cpp", ["-I", Path.Combine(tree.Tree, "build", "x")]));

        var why = (await OfAsync(tree, "a.cpp")).Lack!.Why;

        Assert.Contains("'made/shop.pb.h' file not found", why, StringComparison.Ordinal);
        Assert.EndsWith("the tree holds no file of that name, so where a build makes it, run 'dssharness build --legs <leg>' in it", why, StringComparison.Ordinal);

        // Another file of its name is not the one the build makes.
        tree.Write("other/shop.pb.h", "int other();\n");
        Assert.EndsWith("none of the folders the build names holds it, so where a build makes it, run 'dssharness build --legs <leg>' in it", (await OfAsync(tree, "a.cpp")).Lack!.Why, StringComparison.Ordinal);
        _asked.Clear();
        await tree.SyncAsync();
        Assert.Empty(_asked);

        tree.Write("build/x/made/shop.pb.h", "int shop();\n");
        Assert.Null((await OfAsync(tree, "a.cpp")).Lack);
        Assert.Single(_asked);
    }

    /// <summary>
    /// A sync that stops once its records are written leaves none that says the tree is bound: the next binds each file, though clang is
    /// asked nothing, and what no record names is taken out then.
    /// </summary>
    [Fact]
    public async Task ASyncThatStopped_LeavesNoMixOfWhatItWroteAndWhatStood()
    {
        using var tree = await TreeAsync(("shape.hpp", "int helper(signed x);\n"), ("shape.cpp", "#include \"shape.hpp\"\n"), ("main.cpp", "#include \"shape.hpp\"\nint use() { return helper(1); }\n"));
        await tree.SyncAsync();
        var shares = Directory.GetDirectories(tree.Run.GraphResolvedDirectory("base"), "shares", SearchOption.AllDirectories).Single();
        File.WriteAllText(Path.Combine(shares, "left.json"), "[]");
        File.Delete(Path.Combine(Path.GetDirectoryName(shares)!, "bound"));

        Assert.Equal(["2 calls helper -> cpp:helper(signed)"], Said(await OfAsync(tree, "main.cpp")));
        Assert.Single(_asked);
        Assert.False(File.Exists(Path.Combine(shares, "left.json")));
        Assert.Equal(new[] { "bound", "shares", "units" }, Directory.GetFileSystemEntries(Path.GetDirectoryName(shares)!).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A sync after a sync binds a file that did not move against what did, through the service and its records: a call to a header's
    /// function that is another now, a test to what a file that comes gives its suite, though nothing gave it any before; a sync
    /// that finds nothing moved leaves each as it was, and what a file that goes declared is linked to no more.
    /// </summary>
    [Fact]
    public async Task AFileThatDidNotMove_IsBoundAgainstWhatDid_AtTheNextSync()
    {
        using var tree = await TreeAsync(
            ("shape.hpp", "#pragma once\nint helper(int x);\n"),
            ("body.cpp", "#include \"shape.hpp\"\nint helper(int x) { return x; }\n"),
            ("price.hpp", "#pragma once\n#include <gtest/gtest.h>\nstruct Price : testing::TestWithParam<int> {};\n"),
            ("price.cpp", "#include \"price.hpp\"\n#include \"shape.hpp\"\nTEST_P(Price, IsPositive) { helper(1); }\n"));

        foreach (var (path, text) in ClangFrameworks.Headers)
        {
            tree.Write($"build/frameworks/{path}", text);
        }

        void Building(params string[] files) => Compiles(tree, "x", [.. files.Select(file => (file, (string[])["-isystem", Path.Combine(tree.Tree, "build", "frameworks")]))]);

        async Task<string> OfTestAsync() => string.Join('\n', Said(await OfAsync(tree, "price.cpp")).Where(said => !said.EndsWith("-> ", StringComparison.Ordinal)));

        Building("body.cpp", "price.cpp");
        const string Fixture = "3 instantiates Price -> cpp:Price\n3 references Price -> cpp:Price";
        Assert.Equal($"3 calls helper -> cpp:helper(int)\n{Fixture}", await OfTestAsync());
        Assert.Equal($"3 calls helper -> cpp:helper(int)\n{Fixture}", await OfTestAsync());

        tree.Write("shape.hpp", "#pragma once\nint helper(long x);\n");
        Assert.Equal($"3 calls helper -> cpp:helper(long)\n{Fixture}", await OfTestAsync());

        tree.Write("cases.cpp", "#include \"price.hpp\"\nINSTANTIATE_TEST_SUITE_P(Low, Price, testing::Values(1, 2));\n");
        Building("body.cpp", "price.cpp", "cases.cpp");
        await tree.CommitAsync();
        Assert.Equal($"3 calls helper -> cpp:helper(long)\n{Fixture}\n3 uses Price.* -> cpp:cases.cpp:Low/Price.*", await OfTestAsync());

        File.Delete(Path.Combine(tree.Tree, "cases.cpp"));
        Building("body.cpp", "price.cpp");
        await tree.CommitAsync();
        Assert.Equal($"3 calls helper -> cpp:helper(long)\n{Fixture}", await OfTestAsync());
        Assert.Empty(Marks(await OfAsync(tree, "price.cpp")));
    }

    /// <summary>What another process wrote of the place between the judgement and the bind is judged by again, and not what was read before it: what it took out is asked for.</summary>
    [Fact]
    public async Task WhatAnotherProcessWroteSinceTheJudgement_IsJudgedByAgain()
    {
        using var tree = await TreeAsync(("one.cpp", "int one() { return 1; }\n"), ("two.cpp", "int two();\nint use() { return two(); }\n"));
        await tree.SyncAsync();
        _holding = () => Directory.Delete(Directory.GetDirectories(tree.Run.GraphResolvedDirectory("base")).Single(place => File.Exists(Path.Combine(place, "bound"))), recursive: true);
        tree.Write("one.cpp", "int one() { return 2; }\n");
        await tree.SyncAsync();
        _holding = () => { };

        Assert.Equal(["one.cpp two.cpp", "one.cpp two.cpp"], _asked.Select(files => string.Join(' ', files)));
        Assert.Equal(["2 calls two -> cpp:two()"], Said(await OfAsync(tree, "two.cpp")));
    }

    /// <summary>A build that does not say how it compiles its files may compile any: one another build reads is marked so, one none reads is what the project lacks.</summary>
    [Fact]
    public async Task ABuildThatDoesNotSayItsCompiles_IsSaidOfWhatAnotherReads()
    {
        using var tree = await TreeAsync(("a.cpp", "int a() { return 1; }\n"), ("b.cpp", "int b() { return 1; }\n"));
        Compiles(tree, "x", ("a.cpp", []));
        tree.Write("build/y/compile_commands.json", "{}");
        var why = $"'{Path.Combine(tree.Tree, "build", "y", "compile_commands.json")}' does not say how the files are compiled: it is no list of compiles";

        var bound = await OfAsync(tree, "a.cpp");

        Assert.Equal([$"1 partly-bound: {why}"], Marks(bound));
        Assert.Null(bound.Lack);
        Assert.Equal(why, (await OfAsync(tree, "b.cpp")).Lack!.Why);
    }

    /// <summary>A header's declaration leads to the body clang knows for it, whatever file it is in and however it spells a parameter's type, and to none of a name alike.</summary>
    [Fact]
    public async Task ADeclaration_LeadsToTheBodyClangKnowsForIt()
    {
        using var tree = await TreeAsync(
            ("shape.h", Header.Replace("(int ", "(signed ", StringComparison.Ordinal)),
            ("shape.cpp", "#include \"shape.h\"\nint helper(int x) { return x; }\nnamespace other { int helper(int x) { return -x; } }\nint Shape::twice(int n) const { return n; }\n"));

        Assert.Equal(
            [("cpp:Shape.twice(signed)const", "cpp:Shape.twice(int)const"), ("cpp:helper(signed)", "cpp:helper(int)"), ("cpp:other.helper(signed)", "cpp:other.helper(int)")],
            (await OfAsync(tree, "shape.h")).Edges!.Where(edge => edge.Kind == CodeEdgeKinds.Declares).Select(edge => (edge.From, edge.To)).Order());
    }

    /// <summary>
    /// A worktree with no build of its own has its files read as the main checkout's build compiles them, each path of that checkout at its own place, while that build is configured from what stands in the
    /// worktree too: said once, and a source it does not compile, and one it has read a file of that checkout by a define, are said to be told by nothing.
    /// </summary>
    [Fact]
    public async Task AWorktreeWithNoBuild_IsReadAsTheMainCheckoutsCompilesIt_WhileItIsConfiguredFromTheSameFiles()
    {
        const string Main = "#include \"shape.h\"\nint use(const Shape& s) { return s.area(); }\n";
        var config = Config("Debug");
        var variant = VariantOf(config);
        var lacking = $"; the main checkout's build is not taken for it, as 'build/{variant}' ";

        using var tree = await TreeAsync(
            ("include/shape.h", Header), ("CMakeLists.txt", "project(shop)\n"), ("main.cpp", Main),
            ("names.cpp", "#include NAMES\nint named() { return Shape{}.area(); }\n"),
            ("shape.cpp", "#include \"shape.h\"\nint Shape::area() const { return 1; }\n"));
        var place = Path.Combine(tree.Tree, "build");
        Directory.Delete(place, recursive: true);

        string At(string path) => Path.Combine(tree.Tree, path).Replace('\\', '/');

        void Configured(int configure, string? project)
            => ConfiguredBy(tree, config, configure, project, $"-I{At("include")} -DNAMES=\\\"{At("include/shape.h")}\\\"", ["main.cpp", "names.cpp", "shape.cpp"]);

        Configured(1, "project(shop)\n");
        var worktree = await tree.WorktreeAsync("one");
        CodebaseGraphTree.WriteIn(worktree, HarnessLayout.ConfigFileRelative, config);
        CodebaseGraphTree.WriteIn(worktree, "include/shape.h", Header + "\n// edited\n");
        CodebaseGraphTree.WriteIn(worktree, "new.cpp", "int added() { return 1; }\n");
        await tree.SyncAsync();

        // The worktree's own files, with its own header, by the compile that is the main checkout's.
        var synced = await tree.SyncViewAsync("one", worktree);
        var queries = await ViewAsync();

        Assert.Equal(["2 calls area -> cpp:Shape.area()const", "2 references Shape -> cpp:Shape"], Said(queries.ExtractOf("main.cpp")!));
        Assert.Contains($"1 {CodeGraphResolverMarks.Unbound}: {ClangResolver.NotCompiled}", Marks(queries.ExtractOf("new.cpp")!));
        Assert.Contains(synced.Notes, note => note.Contains($"C and C++ are read as the main checkout's build 'build/{variant}' compiles the same project, configured from the same files, as this tree has no build of its own yet", StringComparison.Ordinal));

        // A define is no option's path: what it names whole is the main checkout's, and is said.
        Assert.Equal(
            $"'names.cpp' is not told: the main checkout's build has it read that checkout's own 'include/shape.h', by the whole path of it; run 'dssharness build --legs <leg>' in the tree once",
            queries.ExtractOf("names.cpp")!.Lack!.Why);

        // Said once.
        CodebaseGraphTree.WriteIn(worktree, "main.cpp", Main + "\n");
        Assert.DoesNotContain((await tree.SyncViewAsync("one", worktree)).Notes, note => note.Contains("main checkout's build", StringComparison.Ordinal));

        // Only what a configure is given of the configuration counts.
        CodebaseGraphTree.WriteIn(worktree, HarnessLayout.ConfigFileRelative, Config("Debug", "\"defaults\":{\"testCores\":2},"));
        _ = await tree.SyncViewAsync("one", worktree);
        Assert.Empty(Marks((await ViewAsync()).ExtractOf("main.cpp")!));
        CodebaseGraphTree.WriteIn(worktree, HarnessLayout.ConfigFileRelative, Config("Release"));
        await LacksAsync(lacking + "was configured otherwise than '.harness-config/config.json' says here");
        CodebaseGraphTree.WriteIn(worktree, HarnessLayout.ConfigFileRelative, config);

        // One made anew as it is read, whole again though it is, is none that was read.
        _lentRead = () =>
        {
            _lentRead = () => { };
            Configured(5, "project(shop)\n");
        };
        await LacksAsync("; the main checkout's build is not taken for it, as it was made anew, or taken away, as it was read");
        _lentRead = () => Directory.Delete(place, recursive: true);
        await LacksAsync("; the main checkout's build is not taken for it, as it was made anew, or taken away, as it was read");
        _lentRead = () => { };

        // One made anew as clang reads what it names is taken for nothing either, and what stands then is read at the next sync.
        Configured(3, "project(shop)\n");
        _meanwhile = () => Configured(4, "project(shop)\n");
        _ = await tree.SyncViewAsync("one", worktree);
        _meanwhile = () => { };
        Assert.Equal(
            $"'main.cpp' is not told: {ClangLent.Moved}; run 'dssharness build --legs <leg>' in the tree once",
            (await ViewAsync()).ExtractOf("main.cpp")!.Lack!.Why);
        _asked.Clear();
        _ = await tree.SyncViewAsync("one", worktree);
        Assert.Equal(["main.cpp", "names.cpp", "shape.cpp"], Assert.Single(_asked));
        Assert.Empty(Marks((await ViewAsync()).ExtractOf("main.cpp")!));

        // One that is being configured does not say by what, and one of another file is another project's.
        Configured(6, null);
        await LacksAsync(lacking + "does not say by which files it was configured, as one that is being made does not");
        Configured(7, "project(shop)\n# otherwise\n");
        await LacksAsync(lacking + "was configured from another 'CMakeLists.txt'");

        // The worktree's own counts as soon as it is there.
        Configured(8, "project(shop)\n");
        CodebaseGraphTree.WriteIn(worktree, $"build/x/{ClangCompiles.FileName}", ClangTrees.CompilesOf(worktree, ("new.cpp", [])));
        _ = await tree.SyncViewAsync("one", worktree);
        queries = await ViewAsync();

        Assert.Empty(Marks(queries.ExtractOf("new.cpp")!));
        Assert.Contains($"1 {CodeGraphResolverMarks.Unbound}: {ClangResolver.NotCompiled}", Marks(queries.ExtractOf("main.cpp")!));

        async Task<CodebaseGraphQueries> ViewAsync() => new((await tree.CheckAsync("one", worktree)).Read);

        async Task LacksAsync(string why)
        {
            _ = await tree.SyncViewAsync("one", worktree);
            Assert.Equal(ClangResolver.NoBuild + why, (await ViewAsync()).ExtractOf("main.cpp")!.Lack!.Why);
        }
    }

    private static string Config(string type, string more = "")
        => """{"version":1,MORE"toolchains":{"cc":{"generator":"Ninja","env":{"CC":"cc","CXX":"c++"}}},"buildConfigs":{"debug":{"cmakeBuildType":"TYPE"}},"projects":[{"name":"shop","type":"cmake"}],"legs":{"native":{"os":"linux","processor":"x86_64","config":"debug","toolchain":"cc"}}}"""
            .Replace("MORE", more, StringComparison.Ordinal).Replace("TYPE", type, StringComparison.Ordinal);

    private static string ResolvedOf(string config)
        => JsonConfigStore.Parse(config, "config.json") is var read && VariantKey.For(read, read.Legs["native"], "linux") is var key ? CMakeAdapter.Resolved(read, key, read.Projects[0], new Dictionary<string, string>()) : string.Empty;

    private static string VariantOf(string config) => JsonConfigStore.Parse(config, "config.json") is var read ? VariantKey.For(read, read.Legs["native"], "linux").DirectoryName : string.Empty;

    /// <summary>A build of the main checkout's as CMake answers of it, configured the <paramref name="configure"/>th time from <paramref name="project"/>; null of one that does not say from what. <paramref name="local"/>: what a <c>local.cmake</c> holds it was configured from too.</summary>
    private static void ConfiguredBy(CodebaseGraphTree tree, string config, int configure, string? project, string options, string[] sources, bool isGivenKept = true, string? local = null)
    {
        foreach (var (path, text) in ClangTrees.Answers(tree.Tree, configure, options, ("shop", "EXECUTABLE", sources, [])))
        {
            tree.Write($"build/{VariantOf(config)}/{path}", text);
        }

        tree.Write($"build/{VariantOf(config)}/{BuildRecord.FileName}", new BuildRecord(null, "tree", null, new Dictionary<string, string>(), new Dictionary<string, DateTime>())
        {
            Configured = project is null ? null : new[] { ("CMakeLists.txt", project), ("local.cmake", local) }.Where(file => file.Item2 is not null).ToDictionary(file => file.Item1, file => FileContentHash.OfText(file.Item2!)),
            Resolved = isGivenKept ? ResolvedOf(config) : null,
        }.Write());
    }

    /// <summary>A tree whose build names <paramref name="charset"/>, and a worktree of it with no build of its own, configured from the same files: <c>src/shop.hpp</c> holds <paramref name="bytes"/> in both, which the graph has read. <paramref name="isGivenKept"/>: whether the build says what its configure was given.</summary>
    internal async Task<(CodebaseGraphTree Tree, string Worktree)> UnbuiltWorktreeAsync(byte[] bytes, string? charset, bool isGivenKept = true)
    {
        const string Project = "project(shop)\n";
        var config = Config("Debug");
        var tree = await TreeAsync(("CMakeLists.txt", Project), ("src/shop.hpp", "\n"), ("main.cpp", "#include \"src/shop.hpp\"\nint main() { return two(); }\n"));
        tree.WriteBytes("src/shop.hpp", Shop(bytes));
        await tree.CommitAsync();
        Directory.Delete(Path.Combine(tree.Tree, "build"), recursive: true);
        ConfiguredBy(tree, config, 1, Project, charset is null ? "-DSHOP" : $"-finput-charset={charset}", ["main.cpp"], isGivenKept);
        var worktree = await tree.WorktreeAsync("one");
        CodebaseGraphTree.WriteIn(worktree, HarnessLayout.ConfigFileRelative, config);
        await tree.SyncAsync();
        _ = await tree.SyncViewAsync("one", worktree);
        return (tree, worktree);
    }

    /// <summary>
    /// A worktree with no build of its own reads a file that is no UTF-8 in the character set the main checkout's build names, where that is configured from the same files, and says why it is not read where
    /// that build is not taken; what is kept of it falls once that build is made anew, or the worktree has one of its own.
    /// </summary>
    [Fact]
    public async Task AWorktreeWithNoBuild_IsReadInTheCharacterSetTheMainCheckoutsBuildNames()
    {
        const string Project = "project(shop)\n", Local = "set(HERE 1)\n", Not = "; the tree has no build that names the character set it is written in, and the main checkout's is not taken for it, as ";
        var config = Config("Debug");

        using var tree = await TreeAsync(("CMakeLists.txt", Project), ("src/shop.hpp", "\n"), ("main.cpp", "#include \"src/shop.hpp\"\nint main() { return two(); }\n"));
        tree.WriteBytes("src/shop.hpp", Shop([0xE9]));
        tree.Write(".gitignore", "build/\nlocal.cmake\n");
        await tree.CommitAsync();
        Directory.Delete(Path.Combine(tree.Tree, "build"), recursive: true);
        Configured(1, "CP1252");

        var worktree = await tree.WorktreeAsync("one");
        CodebaseGraphTree.WriteIn(worktree, "local.cmake", Local);
        CodebaseGraphTree.WriteIn(worktree, HarnessLayout.ConfigFileRelative, config);
        await File.WriteAllBytesAsync(Path.Combine(worktree, "src", "shop.hpp"), Shop([0xE9], two: 3), TestContext.Current.CancellationToken);
        await tree.SyncAsync();

        Assert.Equal((CodeFileStates.Parsed, "windows-1252"), await ShopAsync());
        Assert.Contains("\"\u00e9\"", (await CodebaseGraphToolTests.AskAsync(CodebaseGraphToolTests.Tool(tree, await ViewAsync()), """{"op":"body","symbols":["one"]}""")).Text, StringComparison.Ordinal);

        // Kept, and answered by while that build stands and is taken: what is written there is what is said.
        foreach (var kept in Directory.GetFiles(tree.Request().Run.GraphDirectory, "charset", SearchOption.AllDirectories))
        {
            await File.WriteAllTextAsync(kept, (await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken)).Replace("=windows-1252", "=iso-8859-1", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        }

        Assert.Equal((CodeFileStates.Parsed, "iso-8859-1"), await ShopAsync());

        Configured(2, "CP1251");
        Assert.Equal((CodeFileStates.Parsed, "windows-1251"), await ShopAsync());

        CodebaseGraphTree.WriteIn(worktree, HarnessLayout.ConfigFileRelative, Config("Release"));
        await LacksAsync($"{Not}'build/{VariantOf(config)}' was configured otherwise than '.harness-config/config.json' says here");
        CodebaseGraphTree.WriteIn(worktree, HarnessLayout.ConfigFileRelative, config);
        CodebaseGraphTree.WriteIn(worktree, "CMakeLists.txt", Project + "# more\n");
        await LacksAsync($"{Not}'build/{VariantOf(config)}' was configured from another 'CMakeLists.txt'");
        CodebaseGraphTree.WriteIn(worktree, "CMakeLists.txt", Project);

        // One that could not be read says so for that sync alone, though it stands as it did after: one git ignores, for a sync has git read each other file.
        using (Unreadable(Path.Combine(worktree, "local.cmake")))
        {
            await LacksAsync($"{Not}'build/{VariantOf(config)}' was configured from 'local.cmake', which could not be read here");
        }

        Assert.Equal((CodeFileStates.Parsed, "windows-1251"), await ShopAsync());

        // Another length or time of any part of a second is another file.
        var stood = Path.Combine(worktree, "CMakeLists.txt");
        var written = File.GetLastWriteTimeUtc(stood);
        CodebaseGraphTree.WriteIn(worktree, "CMakeLists.txt", Project.Replace("shop", "shed", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(stood, written.AddTicks(written.Ticks % TimeSpan.TicksPerSecond < TimeSpan.TicksPerSecond / 2 ? 100_000 : -100_000));
        await LacksAsync($"{Not}'build/{VariantOf(config)}' was configured from another 'CMakeLists.txt'");
        CodebaseGraphTree.WriteIn(worktree, "CMakeLists.txt", Project);
        Assert.Equal((CodeFileStates.Parsed, "windows-1251"), await ShopAsync());

        // One made anew as it is read says nothing, and is read at the next sync.
        Configured(3, "CP1252");
        _lentRead = () =>
        {
            _lentRead = () => { };
            Configured(4, "CP1252");
        };
        await LacksAsync($"; what character set its tree's builds name is not known: {ClangLent.Moved}");
        Assert.Equal((CodeFileStates.Parsed, "windows-1252"), await ShopAsync());

        // One not taken that names no set is as none, but where it is made anew as it is read, which is read at the next sync.
        CodebaseGraphTree.WriteIn(worktree, "CMakeLists.txt", Project + "# more\n");
        ConfiguredBy(tree, config, 5, Project, "-DSHOP", ["main.cpp"]);
        await LacksAsync($"; {CharacterSet.Unnamed}");
        ConfiguredBy(tree, config, 6, Project, "-DSHOP", ["main.cpp"]);
        _lentRead = () =>
        {
            _lentRead = () => { };
            ConfiguredBy(tree, config, 7, Project, "-DSHOP", ["main.cpp"]);
        };
        await LacksAsync($"{Not}'build/{VariantOf(config)}' was configured from another 'CMakeLists.txt'");
        await LacksAsync($"; {CharacterSet.Unnamed}");

        // The worktree's own counts as soon as it is there.
        CodebaseGraphTree.WriteIn(worktree, $"build/x/{ClangCompiles.FileName}", ClangTrees.CompilesOf(worktree, ("main.cpp", ["-finput-charset=CP1251"])));
        Assert.Equal((CodeFileStates.Parsed, "windows-1251"), await ShopAsync());

        void Configured(int configure, string charset) => ConfiguredBy(tree, config, configure, Project, $"-finput-charset={charset}", ["main.cpp"], local: Local);

        async Task<CodebaseGraphQueries> ViewAsync() => new((await tree.CheckAsync("one", worktree)).Read);

        async Task<(string State, string? Charset)> ShopAsync()
        {
            _ = await tree.SyncViewAsync("one", worktree);
            var shop = (await ViewAsync()).Files["src/shop.hpp"];
            return (shop.State, shop.Charset);
        }

        async Task LacksAsync(string why)
        {
            Assert.Equal((CodeFileStates.Unreadable, null), await ShopAsync());
            Assert.EndsWith(why, (await ViewAsync()).Files["src/shop.hpp"].Why, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A tree no build of which is there says so of each file, as what its project lacks, so its tests run, and is bound at the
    /// next sync once a build is, though no file moved; a machine without clang says what installs it, at a sync and to init.
    /// </summary>
    [Fact]
    public async Task ATreeWithNoBuild_AndAMachineWithNoClang_SayWhatIsLacking()
    {
        using var tree = await TreeAsync(("a.cpp", "int a() { return 1; }\n"));
        File.Delete(Path.Combine(tree.Tree, "build", "x", "compile_commands.json"));
        var none = await OfAsync(tree, "a.cpp");

        Assert.Equal(ClangResolver.NoBuild, none.Lack!.Why);
        Assert.EndsWith("whose CMake is 3.28 or later", ClangResolver.NoBuild, StringComparison.Ordinal);

        Compiles(tree, "x", ("a.cpp", []));
        var built = await OfAsync(tree, "a.cpp");

        Assert.Null(built.Lack);
        Assert.Empty(Marks(built));

        var token = TestContext.Current.CancellationToken;
        Assert.Equal([new ExtractLack("cpp", ClangInstalls.Missing(new HostPlatform().Current))], await Resolver(null).LackingAsync(tree.Tree, ["docs/a.md", "src/a.CPP"], token));
        Assert.Empty(await Resolver(null).LackingAsync(tree.Tree, ["docs/a.md"], token));
        Assert.Empty(await Resolver(await ClangReadersTests.ClangAsync()).LackingAsync(tree.Tree, ["a.c"], token));

        // One found whose library cannot be used, one too old among them, is told as one that lacks: its library is loaded to know.
        var broken = new ClangInstall(Path.Combine(tree.Tree, "a.cpp"), tree.Tree);
        Assert.StartsWith($"libclang '{broken.Library}' could not be used: ", Assert.Single(await Resolver(broken).LackingAsync(tree.Tree, ["a.c"], token)).Why);
        Assert.Empty(await Resolver(broken).LackingAsync(tree.Tree, ["docs/a.md"], token));

        tree.Resolving(Resolver(null));
        var lacking = await OfAsync(tree, "a.cpp");

        Assert.Equal(ClangInstalls.Missing(new HostPlatform().Current), lacking.Lack!.Why);
    }

    /// <summary>
    /// A function two programs of the tree each define, one symbol to clang and two nodes here since each writes its parameter
    /// another way, is to a file its own program's: what it is built with says which. From a file built with neither, nothing
    /// clang read says which, and each is a doubt. Where both write it alike they are one node of two parts, whose program is
    /// told where tests are chosen (<see cref="CodebaseAffectedDefinitions"/>).
    /// </summary>
    [Fact]
    public async Task AFunctionTwoProgramsDefine_IsTheProgramsOwn_AndADoubtFromNeither()
    {
        const string Caller = "int run(int);\nint call() { return run(1); }\n";
        using var tree = await TreeAsync(
            ("a/run.cpp", "int run(int n) { return n; }\n"), ("a/main.cpp", "int run(int);\nint main() { return run(1); }\n"), ("b/run.cpp", "int run(signed n) { return -n; }\n"), ("c/call.cpp", Caller));
        Compiles(tree, "x", ("a/run.cpp", []), ("a/main.cpp", []));
        Compiles(tree, "y", ("b/run.cpp", []));
        Compiles(tree, "z", ("c/call.cpp", []));

        Assert.Equal(["2 calls run -> cpp:run(int)"], Said(await OfAsync(tree, "a/main.cpp")));

        var neither = Assert.Single((await OfAsync(tree, "c/call.cpp")).References);
        Assert.Equal(["cpp:run(int)", "cpp:run(signed)"], neither.Targets);
        Assert.Contains("cpp:run(signed)", neither.Perhaps!);
    }

    /// <summary>
    /// A clang that stands where agents write reads none of their work, though it is their work a child inside the isolation reads:
    /// each file says so, and nothing is asked of it; a person's own tree is read by the clang they have.
    /// </summary>
    [Fact]
    public async Task AClangWhereAgentsWrite_ReadsNoneOfTheirWork()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        var library = Path.Combine(tree.Tree, "tools", "libclang.so");
        tree.Resolving().Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(Resolver(new(library, Path.Combine(tree.Tree, "tools"))));
        tree.Write("tools/libclang.so", "a library\n");
        tree.Write("a.cpp", "int a() { return 1; }\n");
        await tree.CommitAsync();
        Compiles(tree, "x", ("a.cpp", []));
        tree.AgentsWork = new GraphAgentsWork(new HarnessConfig(), tree.Layout);

        var why = (await OfAsync(tree, "a.cpp")).Lack!.Why;

        Assert.StartsWith($"'{library}' stands in '", why, StringComparison.Ordinal);
        Assert.Contains("where agents write", why, StringComparison.Ordinal);
        Assert.Empty(_asked);

        tree.AgentsWork = null;
        await tree.SyncAsync();

        Assert.Equal(["a.cpp"], Assert.Single(_asked));
    }

    /// <summary>
    /// An agent's C++ files are read inside this machine's own isolation, by the machine's own clang, and bound just as a
    /// person's own copy of them is with none held: run for real where a mechanism proves itself. So is a C++20 module's file made there, by clang's own program, and read by who takes the module in.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InsideTheSystemsOwnIsolation_CppFiles_AreBoundAsOutsideIt(bool module)
    {
        var token = TestContext.Current.CancellationToken;
        var clang = await ClangReadersTests.ClangAsync();
        Assert.SkipWhen(module && (OperatingSystem.IsMacOS() || !File.Exists(clang.Program)), $"This machine has no clang that makes a module's file beside its library: '{clang.Program}'.");
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, kit.Main, system: true, string.Empty, "isolation");
        var files = new IsolatedFiles(kit.Harness.FileSystem);
        var runner = RealIsolation.Runner();
        var machine = new HostPlatform();
        using var toolchains = new GraphToolchains(RealIsolation.Isolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, home.Path), files, WindowsDouble.Disks(), machine, kit.Harness.Output, new DssHarness.Core.Orchestration.AgentsWork(kit.Harness.FileSystem, kit.Harness.GitClient, kit.Harness.OrchestrationStore, kit.Harness.Identity));
        var graphs = new CodebaseGraphService(
            kit.Harness.GitClient, files, new OrchestrationStore(files, kit.Harness.Output), CodeGraphExtractors.OfThisBuild, machine, new RunningToolDouble(), kit.Harness.Output, TimeProvider.System,
            new CodeGraphResolvers([Resolver(clang, runner)], runner), toolchains);
        var request = new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test");
        await graphs.SyncAsync(request, token);
        var bound = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (agent, work) in new[] { ("a1", null), ("a2", new GraphAgentsWork(new HarnessConfig { Worktrees = OrchestrationKit.Settings }, new HarnessLayout(kit.Main, kit.Main))) })
        {
            var worktree = await kit.CreateAgentAsync(agent);
            Directory.CreateDirectory(Path.Combine(worktree, "build", "x"));
            await File.WriteAllTextAsync(Path.Combine(worktree, "shape.h"), Header, token);
            await File.WriteAllTextAsync(Path.Combine(worktree, "main.cpp"), "#include \"shape.h\"\nint use(const Shape& s) { return s.twice(2) + other::helper(1); }\n", token);
            await File.WriteAllTextAsync(Path.Combine(worktree, "build", "x", "compile_commands.json"), module ? ClangTrees.CompilesOf(worktree, ("cart.cppm", ["-std=c++20"]), ("main.cpp", ["-std=c++20"])) : ClangTrees.CompilesOf(worktree, ("main.cpp", [])), token);

            if (module)
            {
                await File.WriteAllTextAsync(Path.Combine(worktree, "cart.cppm"), "export module cart;\nexport inline int total() { return 1; }\n", token);
                await File.WriteAllTextAsync(Path.Combine(worktree, "main.cpp"), "import cart;\nint use() { return total(); }\n", token);
            }

            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            await graphs.SyncAsync(request with { Worktree = new CodebaseGraphWorktree(agent, worktree), AgentsWork = work }, token);
            TestContext.Current.TestOutputHelper?.WriteLine($"isolation measured: {(work is null ? "outside" : "inside")}: {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds:F2} s");

            using var read = (await graphs.ReadOnlyAsync(kit.Layout, agent, work, token))!;
            var extract = read.Extract("main.cpp")!;
            // Said whole: why clang could not read it inside is what tells the cause.
            Assert.True(Marks(extract) is [] && extract.Lack is null, $"{(work is null ? "outside" : "inside")} the isolation, 'main.cpp' is not bound whole: {string.Join("; ", Marks(extract))}; {extract.Lack}");
            bound[agent] = string.Join('\n', Said(extract));
        }

        Assert.Equal(module ? "2 calls total -> cpp:total()" : "2 calls helper -> cpp:other.helper(int)\n2 calls twice -> cpp:Shape.twice(int)const\n2 references Shape -> cpp:Shape", bound["a1"]);
        Assert.Equal(bound["a1"], bound["a2"]);
        Assert.Equal(module ? [["cart.cppm"], ["main.cpp"], ["cart.cppm"], ["main.cpp"]] : [["main.cpp"], ["main.cpp"]], _asked);
    }
}
