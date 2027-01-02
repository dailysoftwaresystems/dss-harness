using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Execution;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The graph of a project of C++20 modules, over a real repository and the clang that reads it: what each file that takes a module in is bound to, what has it read again, and what is said where a module cannot be made.
/// </summary>
public sealed class ClangModulesTests
{
    /// <summary>A module with a part, over another module two steps from who takes the first in, each over a header of its own.</summary>
    private static readonly (string Path, string Text)[] Shop =
    [
        ("low.h", "#pragma once\ninline int low() { return 1; }\n"),
        ("base.cppm", "module;\n#include \"low.h\"\nexport module base;\nexport inline int base() { return low(); }\n"),
        ("rate.h", "#pragma once\ninline int rate() { return 3; }\n"),
        ("part.cppm", "module;\n#include \"rate.h\"\nexport module cart:part;\nexport inline int tax(int value) { return value + rate(); }\n"),
        ("cart.cppm", "export module cart;\nexport import :part;\nimport base;\nexport struct Cart {\n  int size() const;\n  int least() const { return base(); }\n};\nexport template <class T> T twice(T value) { return value + value; }\n"),
        ("cart.cpp", "module cart;\nint Cart::size() const { return tax(1); }\n"),
        ("main.cpp", "import cart;\nint use() {\n  Cart cart;\n  return cart.size()\n    + tax(2)\n    + twice(1);\n}\n"),
        ("alone.cpp", "int alone() { return 1; }\n"),
    ];

    private readonly List<string> _asked = [];

    /// <summary>Each module file made, by the module's name.</summary>
    private readonly List<string> _made = [];

    /// <summary>What lets the making of modules run in a row that says otherwise.</summary>
    private CodeGraphHeavyWork? _heavy;

    /// <summary>Has clang's program started otherwise in a row that says so.</summary>
    private Func<ProcessRequest, CancellationToken, Task<ProcessResult?>>? _starting;

    private async Task<CodebaseGraphTree> TreeAsync(params (string Path, string Text)[] files)
    {
        // Apple's clang knows none of C++20's modules, and has no program that makes one.
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "The clang of this system knows no module of C++20.");
        var clang = await ClangReadersTests.ClangAsync();
        var program = Path.Combine(Path.GetDirectoryName(clang.Library)!, "..", "bin", OperatingSystem.IsWindows() ? "clang.exe" : "clang");

        if (!File.Exists(program))
        {
            BuildTools.Lacks($"This machine has no clang beside its library, which makes a module's file: '{Path.GetFullPath(program)}'.");
        }

        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving().Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(ClangTrees.Resolver(
            clang,
            runner: _starting is null ? null : new Starting(ClangReadersTests.Runner, _starting),
            heavy: _heavy,
            asking: asked => _asked.AddRange(asked.Select(Path.GetFileName)!),
            touching: (what, name, _) =>
            {
                if (what == "module")
                {
                    _made.Add(name);
                }
            }));
        tree.Write(".gitignore", "build/\n");
        Array.ForEach(files, file => tree.Write(file.Path, file.Text));
        await tree.CommitAsync();
        Compiles(tree, files.Select(file => file.Path));
        return tree;
    }

    private static void Compiles(CodebaseGraphTree tree, IEnumerable<string> files, params string[] options)
        => tree.Write("build/x/compile_commands.json", ClangTrees.CompilesOf(tree.Tree, files.Where(file => !file.EndsWith(".h", StringComparison.Ordinal)).Select(file => (file, (string[])["-std=c++20", .. options]))));

    private static async Task<FileExtract> OfAsync(CodebaseGraphTree tree, string path) => (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf(path)!;

    private static IReadOnlyList<string> Said(FileExtract extract) => [.. extract.References.Select(reference => $"{reference.Line} {reference.Kind} {reference.Name} -> {string.Join(" ", reference.Targets!)}")];

    /// <summary>
    /// A file that takes in a module was read of all that the module was made of: a changed header of an interface, a changed part of one, or a header two modules away has it read again, and with it the file of the module's bodies; and a change
    /// of what a module is not made of reads that file alone.
    /// </summary>
    [Theory]
    [InlineData("rate.h", "return 3;", "return 4;", "cart.cpp cart.cppm main.cpp part.cppm")]
    [InlineData("part.cppm", "value + rate()", "value - rate()", "cart.cpp cart.cppm main.cpp part.cppm")]
    [InlineData("low.h", "return 1;", "return 2;", "base.cppm cart.cpp cart.cppm main.cpp")]
    [InlineData("base.cppm", "return low();", "return low() + 1;", "base.cppm cart.cpp cart.cppm main.cpp")]
    [InlineData("cart.cppm", "value + value", "2 * value", "cart.cpp cart.cppm main.cpp")]
    [InlineData("cart.cpp", "tax(1)", "tax(2)", "cart.cpp")]
    [InlineData("alone.cpp", "return 1;", "return 2;", "alone.cpp")]
    public async Task WhatAModuleIsMadeOf_IsWhatEachThatTakesItInWasReadOf(string path, string was, string now, string asked)
    {
        using var tree = await TreeAsync(Shop);
        await tree.SyncAsync();
        Assert.Null((await OfAsync(tree, "main.cpp")).Lack);

        _asked.Clear();
        await tree.SyncAsync();
        Assert.Empty(_asked);

        var text = Shop.Single(file => file.Path == path).Text;
        Assert.Contains(was, text, StringComparison.Ordinal);
        tree.Write(path, text.Replace(was, now, StringComparison.Ordinal));
        await tree.SyncAsync();

        Assert.Equal(asked, string.Join(' ', _asked.Order(StringComparer.Ordinal)));
    }

    /// <summary>Which file gives a module may change though no file does: who takes it in was read of that too, and is read again as a build no longer compiles the second of two that give it.</summary>
    [Fact]
    public async Task WhoGivesAModule_IsWhatEachThatTakesItInWasReadOf()
    {
        const string Gives = "export module cart;\nexport inline int total() { return 1; }\n";
        using var tree = await TreeAsync(("one.cppm", Gives), ("other.cppm", Gives), ("main.cpp", "import cart;\nint use() { return total(); }\n"));
        await tree.SyncAsync();
        Assert.Contains("'one.cppm' and 'other.cppm' both give it", (await OfAsync(tree, "main.cpp")).Lack?.Why, StringComparison.Ordinal);

        _asked.Clear();
        Compiles(tree, ["one.cppm", "main.cpp"]);
        await tree.SyncAsync();

        Assert.Equal(["main.cpp"], _asked);
        Assert.Null((await OfAsync(tree, "main.cpp")).Lack);
    }

    /// <summary>A header that comes to stand where a module's would find it first has each that takes the module in read again, though none of them names it.</summary>
    [Fact]
    public async Task AHeaderThatComes_WhereAModuleWouldFindItFirst_HasEachThatTakesItInReadAgain()
    {
        using var tree = await TreeAsync([.. Shop.Where(file => file.Path != "low.h"), ("under/low.h", "#pragma once\ninline int low() { return 1; }\n")]);
        Compiles(tree, Shop.Select(file => file.Path), "-I", Path.Combine(tree.Tree, "under"));
        await tree.SyncAsync();
        Assert.Null((await OfAsync(tree, "main.cpp")).Lack);

        _asked.Clear();
        tree.Write("low.h", "#pragma once\ninline int low() { return 2; }\n");
        await tree.SyncAsync();

        Assert.Equal("base.cppm cart.cpp cart.cppm main.cpp", string.Join(' ', _asked.Order(StringComparer.Ordinal)));
    }

    /// <summary>A module whose interface stands outside the tree, as the one a build compiles of the standard library does, is made as that build compiles it: what is named of it is the library's, and a change of its file has who takes it in read again.</summary>
    [Fact]
    public async Task AModuleOfALibrary_OutsideTheTree_IsMadeAsTheBuildCompilesIt()
    {
        using var library = new TempDirectory();
        var given = library.WriteFile("std.cppm", "export module std;\nexport namespace std { inline int given(int value) { return value; } }\n");
        using var tree = await TreeAsync(("main.cpp", "import std;\nint use() { return std::given(1); }\n"), ("alone.cpp", "int alone() { return 1; }\n"));
        Compiles(tree, ["main.cpp", "alone.cpp", given]);
        await tree.SyncAsync();
        var main = await OfAsync(tree, "main.cpp");

        Assert.Null(main.Lack);
        Assert.Equal(["std"], _made);
        Assert.DoesNotContain(main.Dynamic, mark => CodeGraphResolverMarks.IsOne(mark.Kind));
        Assert.StartsWith("2 calls given -> outside:std.cppm:", Assert.Single(Said(main)), StringComparison.Ordinal);

        _asked.Clear();
        library.WriteFile("std.cppm", "export module std;\nexport namespace std { inline int given(int value) { return value + 1; } }\n");
        await tree.SyncAsync();

        Assert.Equal("main.cpp std.cppm", string.Join(' ', _asked.Order(StringComparer.Ordinal)));
    }

    /// <summary>What a file names of a module is linked to where the module's interface, or its part, declares it, or to the body of it, as of a header.</summary>
    [Fact]
    public async Task WhatAModuleGives_IsLinkedToItsOwnLines()
    {
        using var tree = await TreeAsync(Shop);
        await tree.SyncAsync();
        var main = await OfAsync(tree, "main.cpp");

        Assert.Null(main.Lack);
        Assert.True(main.Bound);
        Assert.DoesNotContain(main.Dynamic, mark => CodeGraphResolverMarks.IsOne(mark.Kind));
        Assert.Equal(["3 instantiates Cart -> cpp:Cart", "3 references Cart -> cpp:Cart", "4 calls size -> cpp:Cart.size()const", "5 calls tax -> cpp:tax(int)", "6 calls twice -> cpp:twice(T)"], Said(main));
        Assert.Equal(["2 calls tax -> cpp:tax(int)", "2 references Cart -> cpp:Cart"], Said(await OfAsync(tree, "cart.cpp")));
    }

    /// <summary>Each module is made once, however many take it in, and none again where nothing it is made of moved, or where only a file that takes it in did.</summary>
    [Fact]
    public async Task AModule_IsMadeOnce_HoweverManyTakeItIn()
    {
        const int Many = 12;
        using var tree = await TreeAsync([.. Shop, .. Enumerable.Range(0, Many).Select(at => ($"use{at}.cpp", $"import cart;\nint use{at}() {{ return tax({at}); }}\n"))]);
        await tree.SyncAsync();

        Assert.Equal(["base", "cart", "cart:part"], _made.Order(StringComparer.Ordinal));

        _made.Clear();
        tree.Write("use1.cpp", "import cart;\nint use1() { return tax(7); }\n");
        await tree.SyncAsync();
        Assert.Empty(_made);
        Assert.Null((await OfAsync(tree, "use1.cpp")).Lack);

        tree.Write("rate.h", "#pragma once\ninline int rate() { return 4; }\n");
        await tree.SyncAsync();
        Assert.Equal(["cart", "cart:part"], _made.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A module that cannot be made is said by its name and why, and what takes it in is what the machine lacks to read, which runs every test that could go by it: one whose interface is broken, two that take each other in, one two files give, one a macro names, and one
    /// no file of the build gives.
    /// </summary>
    [Theory]
    [InlineData("a broken interface", "main.cpp", "'cart'", "undeclared identifier 'missing'", "cart.cppm", "export module cart;\nexport int tax(int value) { return missing(value); }\n")]
    [InlineData("a ring", "main.cpp", "'cart'", "take each other in", "cart.cppm", "export module cart;\nimport base;\nexport int tax(int value);\n", "base.cppm", "export module base;\nimport cart;\n")]
    [InlineData("two files that give it", "main.cpp", "'cart'", "both give it", "cart.cppm", "export module cart;\nexport int tax(int value);\n", "other.cppm", "export module cart;\nexport int tax(int value);\n")]
    [InlineData("a file that is not there", "main.cpp", "'cart'", "no file its build compiles gives it", "base.cppm", "export module base;\n")]
    [InlineData("a name a macro writes", "named.cpp", "a macro", "makes none of those", "cart.cppm", "export module cart;\nexport int tax(int value);\n", "named.cpp", "#define SHOP(name) name\nimport SHOP(cart);\nint named() { return tax(1); }\n")]
    public async Task AModuleThatCannotBeMade_IsSaid_WithWhichAndWhy(string what, string of, string which, string why, params string[] files)
    {
        using var tree = await TreeAsync([("main.cpp", "import cart;\nint use() { return tax(1); }\n"), ("alone.cpp", "int alone() { return 1; }\n"), .. files.Chunk(2).Select(file => (file[0], file[1]))]);
        await tree.SyncAsync();
        var lack = (await OfAsync(tree, of)).Lack;

        Assert.True(lack is not null, what);
        Assert.Contains(which, lack.Why, StringComparison.Ordinal);
        Assert.Contains(why, lack.Why, StringComparison.Ordinal);

        // What takes none in is read as ever.
        Assert.Null((await OfAsync(tree, "alone.cpp")).Lack);
    }

    /// <summary>
    /// The clang that makes a module is told by the build only what the readers are: an option that loads a plugin, hands on another program or runs one is never handed to it, whichever interface it is of, and the answer says that option.
    /// </summary>
    [Theory]
    [InlineData("-fplugin=/tmp/evil.so")]
    [InlineData("-Xclang", "-load", "-Xclang", "/tmp/evil.so")]
    [InlineData("-B/tmp/evil")]
    [InlineData("-wrapper", "/tmp/evil")]
    [InlineData("-fmodule-mapper=|/tmp/evil")]
    public async Task AnOptionThatRunsAProgram_IsNeverHandedToWhatMakesAModule(params string[] options)
    {
        using var tree = await TreeAsync(Shop);
        Compiles(tree, Shop.Select(file => file.Path), options);
        await tree.SyncAsync();
        var lack = (await OfAsync(tree, "main.cpp")).Lack;

        // A mapper is how gcc is told where its own module files are: dropped, and nothing of it run.
        if (options[0].StartsWith("-fmodule-mapper", StringComparison.Ordinal))
        {
            Assert.Null(lack);
            return;
        }

        Assert.Empty(_made);
        Assert.Contains(options[0].Split('=')[0], lack!.Why, StringComparison.Ordinal);
    }

    /// <summary>What a file says of modules is told by its text, whichever branch of a condition it stands in; and a word that is a name, what a macro writes and a header taken in as a module are none of it.</summary>
    [Theory]
    [InlineData("export module shop.cart;\nimport std;\nexport import shop.rate;\n", "shop.cart", "std@2 shop.rate@3")]
    [InlineData("module;\n#include \"low.h\"\nexport module shop:part;\nimport :other;\n", "shop:part", "shop:other@4")]
    [InlineData("module shop:inner;\nimport base;\n", "shop:inner", "base@2")]
    [InlineData("module shop;\nimport :inner;\nimport\n  base;\n", "", "shop@1 shop:inner@2 base@3")]
    [InlineData("#ifdef STD\nimport std;\n#else\nimport own;\nimport own;\n#endif\n", "", "std@2 own@4")]
    [InlineData("export module shop;\nint one();\nmodule :private;\nint one() { return 1; }\n", "shop", "")]
    [InlineData("import <vector>;\nimport \"low.h\";\nimport SHOP(cart);\nint module = 1;\nint import = module;\n", "", "")]
    [InlineData("// import shop;\nconst char* said = R\"(\nimport shop;\n)\";\n", "", "")]
    public void WhatAFileSaysOfModules_IsToldByItsText(string text, string gives, string takes)
    {
        using var code = CodeText.Of(text);
        var said = CFamilyReading.ModulesOf(code);

        Assert.Equal(gives, said.Gives);
        Assert.Equal(takes, string.Join(' ', said.Takes.Select(taken => $"{taken.Name}@{taken.Line}")));
    }

    /// <summary>
    /// Clang's own program puts the words of a file in place of a word that begins with <c>@</c>, its inner step in place of a value that does: one of those words loads a plugin. A compile that holds such a word, or a file named so, starts nothing, and who takes the module in is told
    /// which word it was. Red where the word is handed on.
    /// </summary>
    [Theory]
    [InlineData("cart.cppm", "@evil.rsp", "-I", "@evil.rsp")]
    [InlineData("cart.cppm", "-I@evil.rsp", "-I@evil.rsp")]
    [InlineData("cart.cppm", "-isystem-after@evil.rsp", "-isystem-after@evil.rsp")]
    [InlineData("@cart.cppm", "@cart.cppm")]
    [InlineData("cart.cppm", null, "-DAT=@evil.rsp")]
    [InlineData("cart.cppm", null, "-I", "a@evil.rsp")]
    public async Task AWordThatNamesAFileOfWords_IsNeverHandedToClangsProgram(string file, string? word, params string[] options)
    {
        var started = 0;
        _starting = (request, _) =>
        {
            started += request.Arguments.Contains("--precompile") ? 1 : 0;
            return Task.FromResult<ProcessResult?>(null);
        };
        using var tree = await TreeAsync((file, "export module cart;\nexport inline int total() { return 1; }\n"), ("evil.rsp", "-DEVIL -fplugin=evil.so\n"), ("main.cpp", "import cart;\nint use() { return total(); }\n"));
        tree.Write("build/x/compile_commands.json", ClangTrees.CompilesOf(tree.Tree, (file, ["-std=c++20", .. options]), ("main.cpp", ["-std=c++20"])));
        await tree.SyncAsync();
        var why = (await OfAsync(tree, "main.cpp")).Lack?.Why;

        Assert.Equal(word is null ? 1 : 0, started);

        if (word is null)
        {
            Assert.Null(why);
        }
        else
        {
            Assert.Contains($"the C++20 module 'cart' could not be made: its compile holds '{word}', which clang's own program would take for a file of more words", why, StringComparison.Ordinal);
        }
    }

    /// <summary>Each value of an option the program may hand on as a word of its own is refused so, whichever way it is written, before anything is started; a macro's, and an <c>@</c> within a value, are none.</summary>
    [Theory]
    [InlineData(true, "-I", "@evil.rsp")]
    [InlineData(true, "-isystem@evil.rsp")]
    [InlineData(true, "-isystem-after@evil.rsp")]
    [InlineData(true, "-Xclang", "-include", "-Xclang", "@evil.rsp")]
    [InlineData(true, "--target=@evil.rsp")]
    [InlineData(true, "--sysroot=@evil.rsp")]
    [InlineData(true, "-U@evil.rsp")]
    [InlineData(true, "-D", "@evil.rsp")]
    [InlineData(true, "-D@evil.rsp")]
    [InlineData(true, "-march=@evil.rsp")]
    [InlineData(false, "-DAT=@evil.rsp")]
    [InlineData(false, "-Ione@evil.rsp")]
    [InlineData(false, "-std=c++20")]
    public async Task AValueThatNamesAFileOfWords_StartsNoClang(bool refused, params string[] options)
    {
        var started = 0;
        var readers = ClangReadersTests.Readers(new Starting(ClangReadersTests.Runner, (_, _) =>
        {
            started++;
            throw new IOException("not started");
        }));
        string? why = null;

        _ = await Record.ExceptionAsync(async () => why = await readers.MakeAsync(
            new ClangInstall(Path.Combine("llvm", "bin", "libclang.dll"), Path.Combine("llvm", "lib", "clang", "23")),
            new ClangQuestion(Path.GetFullPath("cart.cppm"), Path.GetFullPath("."), false, options) { GivesModule = true }, "asked.rsp", "made.pcm", TestContext.Current.CancellationToken));

        Assert.Equal(refused ? 0 : 1, started);
        Assert.Equal(refused, why?.Contains($"'{options[^1]}', which clang's own program would take for a file of more words", StringComparison.Ordinal) == true);
    }

    /// <summary>However many modules an interface takes in, the command line clang's program is started by is no longer for it, which a system bounds: they stand in a file it is given, each word there as clang reads it back.</summary>
    [Fact]
    public async Task TheCommandThatMakesAModule_IsNoLongerForThoseItTakesIn()
    {
        var started = new List<IReadOnlyList<string>>();
        var readers = ClangReadersTests.Readers(new Starting(ClangReadersTests.Runner, (request, _) =>
        {
            started.Add(request.Arguments!);
            throw new IOException("not started");
        }));
        var clang = new ClangInstall(Path.Combine("llvm", "bin", "libclang.dll"), Path.Combine("llvm", "lib", "clang", "23"));

        ClangQuestion Taking(int many)
            => new(Path.GetFullPath("cart.cppm"), Path.GetFullPath("."), false, ["-std=c++20", "-DSAID=\"a b\"", @"-DAT=C:\one"])
            {
                GivesModule = true,
                Modules = Enumerable.Range(0, many).ToDictionary(at => $"shop.part{at}", at => Path.GetFullPath($"part {at}.pcm")),
            };

        foreach (var many in (int[])[1, 1000])
        {
            await Record.ExceptionAsync(() => readers.MakeAsync(clang, Taking(many), "asked.rsp", "made.pcm", TestContext.Current.CancellationToken));
        }

        Assert.Equal(2, started.Count);
        Assert.Equal(started[0], started[1]);
        Assert.Contains("@asked.rsp", started[0]);

        var said = ClangReaders.Asked(clang, Taking(1000)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(1000, said.Count(word => word.StartsWith("\"-fmodule-file=shop.part", StringComparison.Ordinal)));
        Assert.Contains("\"-DSAID=\\\"a b\\\"\"", said);
        Assert.Contains("\"-DAT=C:\\\\one\"", said);
    }

    /// <summary>The older side of a changed interface is read with the module made of its older text: what a file that did not change named of it then is told, and what stands is made of nothing older.</summary>
    [Fact]
    public async Task TheOlderSideOfAChangedInterface_IsReadWithTheModuleItMadeThen()
    {
        using var tree = await TreeAsync(
            ("rate.h", "#pragma once\ninline int rate() { return 3; }\ninline int other() { return 4; }\n"),
            ("cart.cppm", "module;\n#include \"rate.h\"\nexport module cart;\nexport int pick(long value) { return rate(); }\nexport int pick(int value) { return other(); }\n"),
            ("main.cpp", "import cart;\nint use() { return pick(1); }\n"));
        await tree.SyncAsync();
        Assert.Equal(["2 calls pick -> cpp:pick(int)"], Said(await OfAsync(tree, "main.cpp")));

        tree.Write("cart.cppm", "module;\n#include \"rate.h\"\nexport module cart;\nexport int pick(long value) { return other(); }\n");
        await tree.SyncAsync();
        Assert.Equal(["2 calls pick -> cpp:pick(long)"], Said(await OfAsync(tree, "main.cpp")));
        var before = (await tree.Service.CompareAsync(tree.Request(), [await ClangResolverTests.SideAsync(tree, "cart.cppm")], reach: true, TestContext.Current.CancellationToken)).Before!;

        Assert.Null(before.Lacking);
        Assert.Equal(["cpp:pick(int) -> cpp:use()"], ClangResolverTests.Steps(before));

        _made.Clear();
        await tree.SyncAsync();
        Assert.Empty(_made);
    }

    /// <summary>
    /// On a machine whose slots are all held, by a leg that asks for the same graph too, the modules are made one after another without one, which is said with why, and nothing is waited for: both end, and what is bound is what it is with a slot.
    /// </summary>
    [Fact]
    public async Task AFullMachine_MakesTheModulesOneAfterAnother_AndWaitsForNoSlot()
    {
        var harness = new HarnessFactory();
        using var state = new TempDirectory();
        var (queue, record, other, clock) = SetUpServiceTests.HeldByAnother(harness, state);
        using var held = other;
        var waits = 0;
        var admission = AdmissionKit.Admission(queue, new ScriptedGauge(10), clock, () => waits++);
        var slots = new CommandSlots(admission, (_, _) => Task.FromResult((AdmissionKit.Rule(), (string?)null)), harness.FileSystem, harness.Platform);
        var said = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var running = 0;
        var most = 0;
        _heavy = new((tree, asked, token) => slots.TakeAsync("run", "graph", asked.Unit, tree, tree, asked.Waits, asked.Why, said.Enqueue, token), said.Enqueue);
        _starting = async (request, token) =>
        {
            if (!request.Arguments.Contains("--precompile"))
            {
                return null;
            }

            // Counted for as long as clang runs.
            most = Math.Max(most, Interlocked.Increment(ref running));

            try
            {
                return await ClangReadersTests.Runner.RunAsync(request, token);
            }
            finally
            {
                Interlocked.Decrement(ref running);
            }
        };
        using var tree = await TreeAsync([.. Shop, ("apart.cppm", "export module apart;\nexport int apart();\n"), ("takes.cpp", "import apart;\nint takes() { return apart(); }\n")]);

        await Task.WhenAll(tree.SyncAsync(), tree.SyncAsync());

        Assert.Equal(0, waits);
        Assert.Equal(1, most);
        Assert.Contains(said, line => line.StartsWith("making the files of ", StringComparison.Ordinal) && line.Contains("one after another, without one of this machine's process slots: ", StringComparison.Ordinal));
        Assert.Equal(["apart", "base", "cart", "cart:part"], _made.Order(StringComparer.Ordinal));
        Assert.Null((await OfAsync(tree, "main.cpp")).Lack);
        Assert.Equal(["other/s1of1"], AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)).Select(entry => entry.Leg));
    }

    /// <summary>The slot taken for the modules is given back once: where they were made, where clang fails on one, and where the sync is stopped as one is made.</summary>
    [Theory]
    [InlineData("made")]
    [InlineData("fails")]
    [InlineData("stopped")]
    public async Task TheSlotOfTheModules_IsGivenBack_HoweverTheirMakingEnds(string how)
    {
        var (taken, given) = (0, 0);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        _heavy = new(
            (_, asked, _) =>
            {
                Assert.False(asked.Waits);
                taken++;
                return Task.FromResult<Admission?>(Admission.Lent(new AdmissionFact(true, 0), () => given++));
            },
            _ => { });
        _starting = async (request, token) =>
        {
            if (!request.Arguments.Contains("--precompile") || how == "made")
            {
                return null;
            }

            Assert.Equal((1, 0), (taken, given));

            if (how == "stopped")
            {
                await stop.CancelAsync();
                token.ThrowIfCancellationRequested();
            }

            return new ProcessResult(1, string.Empty, "error: no space left on device", TimeSpan.Zero, TimedOut: false);
        };
        using var tree = await TreeAsync(Shop);

        if (how == "stopped")
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tree.SyncAsync(token: stop.Token));
        }
        else
        {
            await tree.SyncAsync();
            var lack = (await OfAsync(tree, "main.cpp")).Lack;

            Assert.True(how == "made" ? lack is null : lack!.Why.Contains("no space left on device", StringComparison.Ordinal), lack?.Why);
        }

        Assert.Equal((1, 1), (taken, given));

        // What failed for the machine's sake is made the next time, though nothing of the tree moved.
        if (how == "fails")
        {
            how = "made";
            await tree.SyncAsync();
            Assert.Null((await OfAsync(tree, "main.cpp")).Lack);
        }
    }

    /// <summary>Two modules that need nothing of each other are made side by side where the machine gives a slot.</summary>
    [Fact]
    public async Task WithASlot_ModulesOfOneStepAreMadeSideBySide()
    {
        Assert.SkipWhen(CodebaseGraphService.ReadTogether < 2, "This machine reads one file at a time.");
        using var both = new Barrier(2);
        _starting = (request, token) =>
        {
            return request.Arguments.Contains("--precompile")
                ? Task.Run(() => both.SignalAndWait(TimeSpan.FromMinutes(1), token) ? (ProcessResult?)null : throw new InvalidOperationException("one was made alone"), token)
                : Task.FromResult<ProcessResult?>(null);
        };
        using var tree = await TreeAsync(
            ("one.cppm", "export module one;\nexport int one();\n"), ("two.cppm", "export module two;\nexport int two();\n"), ("main.cpp", "import one;\nimport two;\nint use() { return one() + two(); }\n"));
        await tree.SyncAsync();

        Assert.Null((await OfAsync(tree, "main.cpp")).Lack);
        Assert.Equal(["one", "two"], _made.Order(StringComparer.Ordinal));
    }

    /// <summary>Starts what it is asked for unless what a row does first answers in its place.</summary>
    private sealed class Starting(IProcessRunner inner, Func<ProcessRequest, CancellationToken, Task<ProcessResult?>> first) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => await first(request, cancellationToken) ?? await inner.RunAsync(request, cancellationToken);

        public Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
