using System.Globalization;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Tests;

/// <summary>
/// What clang itself binds of C and C++, read by a real libclang in children of the built tool: each name to the one
/// declaration it is of, a name alike elsewhere to nothing of the other's, what clang does not bind said and never
/// guessed, and a file that ends clang left out alone. The library is the one <see cref="Variable"/> names, else the
/// installed one the product itself reads with (<see cref="ClangInstalls"/>).
/// </summary>
public sealed class ClangReadersTests
{
    /// <summary>The variable that names the libclang these rows read with: the machine's own, in no place a test looks for one by itself.</summary>
    internal const string Variable = "DSSHARNESS_TESTS_LIBCLANG";

    private const string Header = """
        #pragma once
        struct Shape { virtual ~Shape(); virtual int area() const = 0; int twice(int n) const; int twice(double n) const; };
        struct Square : Shape { int side; int area() const override; };
        namespace other { int helper(int); }
        int helper(int);
        #define CALL_HELPER(x) helper(x)
        template <class T> int measure(const T& t) { return t.area() + helper(1); }

        """;

    internal static readonly ProcessRunner Runner = new(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram);

    internal static async Task<ClangInstall> ClangAsync()
    {
        var (found, why) = await FoundAsync();
        Assert.SkipWhen(found is null, why ?? string.Empty);
        return found!;
    }

    /// <summary>The libclang the rows read with - the one the variable names, whatever it is -, or why there is none.</summary>
    internal static async Task<(ClangInstall? Clang, string? Why)> FoundAsync()
    {
        if (Environment.GetEnvironmentVariable(Variable) is not { Length: > 0 } library)
        {
            var (clang, why) = await InstalledAsync();
            return (clang, why is null ? null : $"{Variable} names no libclang, and {why}");
        }

        // lib/clang/<version> beside bin on Windows and beside the library elsewhere.
        var above = Path.GetDirectoryName(Path.GetDirectoryName(library))!;
        return (new(library, Assert.Single(Directory.GetDirectories(Path.Combine(above, "lib", "clang")))), null);
    }

    /// <summary>The clang this machine has installed, which is the one a command finds, whatever the rows are given; or, where it has none or one too old, what a command says of that.</summary>
    internal static async Task<(ClangInstall? Clang, string? Why)> InstalledAsync()
    {
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var platform = new HostPlatform();

        if (await new ClangInstalls(platform, files, new DeveloperEnvironmentProbe(platform, Runner, files)).FindAsync(TestContext.Current.CancellationToken) is not { } clang)
        {
            return (null, ClangInstalls.Missing(platform.Current));
        }

        return await Refused.GetOrAdd(clang.Library, _ => RefusalAsync(clang)) is { } why ? (null, why) : (clang, null);
    }

    /// <summary>Why each clang asked is not read with; null of one that is.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<string?>> Refused = new(StringComparer.Ordinal);

    /// <summary>What a child says that does not load the library of <paramref name="clang"/>; null where it does.</summary>
    private static async Task<string?> RefusalAsync(ClangInstall clang)
    {
        using var tree = new TempDirectory();
        return await Readers().RefusalAsync(clang, tree.Path, TestContext.Current.CancellationToken);
    }

    /// <summary>Skips a row that asks as Visual Studio's compiler is asked (<paramref name="cl"/>) where <paramref name="clang"/> reads no command line of that form, not even a file's alone, as Apple's does not.</summary>
    private static async Task SkipWhereNoneOfClAsync(ClangInstall clang, bool cl)
    {
        if (!cl)
        {
            return;
        }

        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", "int a;\n");
        var problem = Assert.Single((await ReadAsync(clang, tree, 1, new ClangQuestion(tree.Combine("a.cpp"), tree.Path, true, []))).Answers).Problem;
        Assert.SkipWhen(problem is not null, $"this clang reads no command line as Visual Studio's compiler takes one: {problem}.");
    }

    internal static ClangReaders Readers(IProcessRunner? runner = null) => new(runner ?? Runner, (TestHost.DotnetExecutable, ["exec", CliRunner.CliAssemblyPath]));

    private static async Task<(string? Clang, IReadOnlyList<ClangAnswer> Answers, string? Problem)> ReadAsync(TempDirectory tree, int children, params string[] files)
        => await ReadAsync(await ClangAsync(), tree, children, [.. files.Select(file => new ClangQuestion(tree.Combine(file), tree.Path, false, ["-std=c++20"]))]);

    /// <summary>What each of <paramref name="questions"/> came to, in their order; every file below the tree one of the graph's.</summary>
    private static async Task<(string? Clang, IReadOnlyList<ClangAnswer> Answers, string? Problem)> ReadAsync(ClangInstall clang, TempDirectory tree, int children, params ClangQuestion[] questions)
    {
        var answers = new SortedDictionary<int, ClangAnswer>();
        var readings = await Readers().ReadAsync(clang, tree.Path, questions, null, answers.Add, children, TestContext.Current.CancellationToken);
        return (readings.Clang, [.. answers.Values], readings.Problem);
    }

    /// <summary>Each link of <paramref name="unit"/> made in <paramref name="file"/>, as line, kind and the place of what it is bound to.</summary>
    private static IReadOnlyList<string> Links(ClangUnit unit, string file)
        => [.. unit.Links
            .Where(link => Path.GetFileName(unit.Files[link.File]) == file)
            .OrderBy(link => link.Line).ThenBy(link => link.Column).ThenBy(link => link.Kind).ThenBy(link => unit.Symbols[link.Symbol].Id, StringComparer.Ordinal)
            .Select(link => $"{link.Line} {link.Kind} {Path.GetFileName(unit.Files[unit.Symbols[link.Symbol].File])}:{unit.Symbols[link.Symbol].Line} {unit.Symbols[link.Symbol].Name}")];

    /// <summary>What each place of <paramref name="unit"/> comes to through the instances it uses, as <see cref="Links"/> says a call.</summary>
    private static IEnumerable<string> Reached(ClangUnit unit)
        => unit.Uses.SelectMany(use => Components.Of([use.Instance], at => unit.Instances[at].Next).SelectMany(set => set).SelectMany(at => unit.Instances[at].Runs)
            .Select(symbol => $"{use.Line} Call {Path.GetFileName(unit.Files[unit.Symbols[symbol].File])}:{unit.Symbols[symbol].Line} {unit.Symbols[symbol].Name}"));

    /// <summary>
    /// A call is bound to the overload it is of and not the other, one through a base to the base's method as a dispatched
    /// one, one a macro writes to what the macro calls, and one of a name alike in a namespace to that namespace's.
    /// </summary>
    [Fact]
    public async Task ACall_IsBoundToTheOneDeclarationItIsOf()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("shape.h", Header);
        tree.WriteFile("main.cpp", """
            #include "shape.h"
            int use(const Shape& s) {
              s.area();
              s.twice(3);
              CALL_HELPER(4);
              return other::helper(5);
            }
            """);

        var readings = await ReadAsync(tree, 1, "main.cpp");

        Assert.Null(readings.Problem);
        var answer = Assert.Single(readings.Answers);
        Assert.Null(answer.Problem);
        Assert.Equal(
            [
                "2 Use shape.h:2 Shape", "3 DispatchedCall shape.h:2 area", "4 Call shape.h:2 twice", "5 Call shape.h:5 helper", "5 Macro shape.h:6 CALL_HELPER",
                "6 Call shape.h:4 helper",
            ],
            Links(answer.Unit!, "main.cpp"));
        Assert.Equal("c:@S@Shape@F@twice#I#1", Assert.Single(answer.Unit!.Links.Where(link => link.Line == 4 && Path.GetFileName(answer.Unit.Files[link.File]) == "main.cpp")
            .Select(link => answer.Unit.Symbols[link.Symbol].Id)));
    }

    /// <summary>
    /// A class says the one it is built on, and its method the one it overrides; a call on a value of a
    /// template parameter's type is bound to nothing, and said so - and what else the template's body names is bound though
    /// no code uses the template, for Visual Studio's target too, where clang leaves such a body unread by itself.
    /// </summary>
    [Theory]
    [InlineData(false, "-std=c++17")]
    [InlineData(false, "-std=c++17", "--target=x86_64-pc-windows-msvc")]
    [InlineData(true, "/std:c++17", "--target=x86_64-pc-windows-msvc")]
    public async Task AnOverrideAndABase_AreSaid_AndADependentCall_IsBoundToNothing(bool cl, params string[] options)
    {
        using var tree = new TempDirectory();
        tree.WriteFile("shape.h", Header);
        tree.WriteFile("main.cpp", "#include \"shape.h\"\n");

        var clang = await ClangAsync();
        await SkipWhereNoneOfClAsync(clang, cl);
        var answer = Assert.Single((await ReadAsync(clang, tree, 1, new ClangQuestion(tree.Combine("main.cpp"), tree.Path, cl, options))).Answers);
        Assert.Null(answer.Problem);
        var unit = answer.Unit!;

        Assert.Equal(["3 Override shape.h:2 area", "3 Base shape.h:2 Shape", "7 Call shape.h:5 helper"], Links(unit, "shape.h"));
        Assert.Equal([7], unit.Unbound.Select(place => place.Line).Distinct());
    }

    /// <summary>A declaration in a header and its body in another unit bear one name, so they are joined by clang's own and by no other's.</summary>
    [Fact]
    public async Task ABodyInAnotherUnit_BearsItsDeclarationsName()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("shape.h", Header);
        tree.WriteFile("shape.cpp", "#include \"shape.h\"\nint helper(int x) { return x; }\nint other::helper(int x) { return -x; }\n");
        tree.WriteFile("main.cpp", "#include \"shape.h\"\nint main() { return helper(1); }\n");

        var answers = (await ReadAsync(tree, 2, "shape.cpp", "main.cpp")).Answers;
        var bodies = answers[0].Unit!;
        var caller = answers[1].Unit!;
        var called = Assert.Single(caller.Links, link => link.Kind == ClangLinkKind.Call && Path.GetFileName(caller.Files[link.File]) == "main.cpp");
        var defined = Assert.Single(bodies.Declarations, declaration => declaration.Defines && bodies.Symbols[declaration.Symbol].Id == caller.Symbols[called.Symbol].Id);

        Assert.Equal(("shape.cpp", 2), (Path.GetFileName(bodies.Files[defined.File]), defined.Line));
    }

    /// <summary>Two functions only their own files see, alike in name, in files alike in name: each is its own, though clang writes both the same.</summary>
    [Fact]
    public async Task StaticFunctionsAlike_OfFilesAlikeInName_AreTwo()
    {
        using var tree = new TempDirectory();

        foreach (var directory in new[] { "a", "b" })
        {
            Directory.CreateDirectory(tree.Combine(directory));
            tree.WriteFile(Path.Combine(directory, "util.cpp"), "static int same(int x) { return x; }\nint run_" + directory + "() { return same(1); }\n");
        }

        var ids = (await ReadAsync(tree, 1, Path.Combine("a", "util.cpp"), Path.Combine("b", "util.cpp"))).Answers
            .Select(answer => answer.Unit!)
            .Select(unit => unit.Symbols[Assert.Single(unit.Links, link => link.Kind == ClangLinkKind.Call).Symbol].Id)
            .ToList();

        Assert.Equal([$"c:util.cpp@F@same#I#@{tree.Combine("a", "util.cpp")}", $"c:util.cpp@F@same#I#@{tree.Combine("b", "util.cpp")}"], ids);
    }

    /// <summary>
    /// What a value runs that no word of the code says is linked where the value is made: the constructor and the destructor of a
    /// base and of a field, any number of types down, and the field's own initializer; of a constructor code writes, those it
    /// names no way to make; of one taken over by a <c>using</c>, the base's of its parameters; of a copy, what copies.
    /// </summary>
    [Fact]
    public async Task WhatMakingAValueRuns_IsLinkedThoughNoWordSaysIt()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            int one();
            struct Base { Base(); Base(int); Base(const Base&); ~Base(); };
            struct Middle : Base { };
            struct Last { Middle held; int count = one(); };
            struct Written : Base { Middle held; Written(); Written(int n) : Base(n) {} };
            Written::Written() {}
            struct Taking : Base { using Base::Base; };
            void none() { Last value; }
            void takes() { Taking value(1); }
            void copies(const Last& other) { Last value = other; }
            """);

        var unit = Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!;
        var links = Links(unit, "a.cpp");

        IReadOnlyList<string> On(int line) => [.. links.Where(link => link.StartsWith($"{line} Call", StringComparison.Ordinal) || link.EndsWith(" count", StringComparison.Ordinal) && link.StartsWith($"{line} ", StringComparison.Ordinal)).Distinct().Order(StringComparer.Ordinal)];

        Assert.Equal(["8 Call a.cpp:2 Base", "8 Call a.cpp:2 ~Base", "8 Call a.cpp:4 Last", "8 Use a.cpp:4 count"], On(8));
        Assert.Equal(["2", "2"], unit.Links.Where(link => link.Line is 8 or 10 && link.Kind == ClangLinkKind.Call && unit.Symbols[link.Symbol] is { Name: "Base" }).Select(link => $"{unit.Symbols[link.Symbol].Line}"));
        Assert.Equal(2, unit.Links.Where(link => link.Line is 8 or 10 && link.Kind == ClangLinkKind.Call && unit.Symbols[link.Symbol] is { Name: "Base" }).Select(link => link.Symbol).Distinct().Count());
        Assert.Equal(["6 Call a.cpp:2 Base"], On(6));
        Assert.Contains("5 Call a.cpp:2 Base", On(5));
        Assert.Equal(["9 Call a.cpp:2 Base", "9 Call a.cpp:2 ~Base", "9 Call a.cpp:7 Base"], On(9));
        Assert.Empty(unit.Unbound);
    }

    /// <summary>
    /// What an instance of a template has is what the template writes: its member's template, its field, its enumerator and its
    /// alias, a template of an alias or of a variable, a concept - each bound to where it is written - and a specialization
    /// code writes is its own, which names the template it is of.
    /// </summary>
    [Fact]
    public async Task AnInstancesMembers_AreItsTemplates_AndASpecialization_IsItsOwn()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            template <class T> struct Stack {
              T size;
              enum Kind { Small };
              using Item = T;
              template <class U> void put() {}
            };
            template <> struct Stack<char> {
              int own;
            };
            template <class T> using Pile = Stack<T>;
            template <class T> constexpr int width = 1;
            template <class T> concept Any = true;
            void uses() {
              Stack<int> s;
              s.put<long>();
              s.size = 1;
              int kind = Stack<int>::Small;
              Stack<int>::Item item;
              Pile<int> pile;
              int wide = width<int>;
              Stack<char> c;
              c.own = 1;
            }
            template <Any T> void needs(T) {}
            """);

        var links = Links(Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!, "a.cpp");

        Assert.Superset(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "15 Call a.cpp:5 put", "16 Use a.cpp:2 size", "17 Use a.cpp:3 Small", "18 Use a.cpp:4 Item", "19 Use a.cpp:10 Pile", "20 Use a.cpp:11 width",
                "21 Use a.cpp:7 Stack", "22 Use a.cpp:8 own", "24 Use a.cpp:12 Any",
            },
            links.ToHashSet(StringComparer.Ordinal));
        Assert.DoesNotContain("22 Use a.cpp:2 size", links);

        // What is made of the specialization is none of its template's, and the specialization none of it either.
        Assert.DoesNotContain(links, link => link is "21 Use a.cpp:1 Stack" || link.StartsWith("7 ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A place that uses an instance of a template is linked to what that instance runs of the tree's own code, however many instances of a library's on: a
    /// template declared before it is written, a class's, one that leads back to itself, a constructor braces run, what a class overrides a library calls it
    /// by. A specialization code writes is not gone into for what the template runs, and nothing is linked that another instance runs.
    /// </summary>
    [Fact]
    public async Task WhatAnInstanceRuns_IsLinkedWhereTheInstanceIsUsed()
    {
        using var library = new TempDirectory();
        library.WriteFile("library.h", """
            #pragma once
            template <class T> bool before(const T& a, const T& b);
            template <class T> void turn(T* all, int count, bool first);
            template <class T> void again(T* all, int count) { if (count > 1) turn(all, count - 1, false); }
            template <class T> void turn(T* all, int count, bool first) { if (before(all[0], all[1])) again(all, count); }
            template <class T> void sort(T* all, int count) { turn(all, count, true); }
            template <class T> bool before(const T& a, const T& b) { return a < b; }
            template <class T> struct Kept { T* one; template <class V> bool holds(const V& other) { return *one == other; } };
            template <class T> struct Set : Kept<T> { bool has(const T& other) { return this->holds(other); } };
            template <class T> T made() { return T{1}; }
            struct Job { virtual void run() = 0; virtual ~Job(); };
            template <class T> struct Of : Job { void run() override { T::work(); } };
            void start(Job*);
            template <class T> void later() { start(new Of<T>); }
            template <class T> int size() { return T::size(); }
            """);
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            #include <library.h>
            struct Cart { Cart(int);
              bool operator<(const Cart&) const;
              bool operator==(const Cart&) const;
              static void work();
              static int size();
            };
            struct Coin { Coin(int); bool operator<(const Coin&) const; bool operator==(const Coin&) const; static void work(); static int size(); };
            template <> int size<Cart>() { return 1; }
            void sorts(Cart* all) { sort(all, 3); }
            bool holds(Set<Cart>& all, const Cart& one) { return all.has(one); }
            void makes() { made<Cart>(); }
            void starts() { later<Cart>(); }
            int sizes() { return size<Cart>(); }
            void others(Coin* all, Set<Coin>& set) { sort(all, 3); set.has(all[0]); made<Coin>(); later<Coin>(); size<Coin>(); }
            """);

        var clang = await ClangAsync();
        var unit = Assert.Single((await ReadAsync(clang, tree, 1, new ClangQuestion(tree.Combine("a.cpp"), tree.Path, false, ["-std=c++20", "-isystem", library.Path]))).Answers).Unit!;
        Assert.Equal(
            [
                "10 Call a.cpp:3 operator<", "11 Call a.cpp:4 operator==", "12 Call a.cpp:2 Cart", "13 Call a.cpp:5 work", "14 Call a.cpp:9 size",
                "15 Call a.cpp:8 Coin", "15 Call a.cpp:8 operator<", "15 Call a.cpp:8 operator==", "15 Call a.cpp:8 size", "15 Call a.cpp:8 work",
            ],
            Links(unit, "a.cpp").Where(link => link.Contains(" Call a.cpp:", StringComparison.Ordinal)).Concat(Reached(unit)).Distinct().Order(StringComparer.Ordinal));
        Assert.Empty(unit.Unbound);
    }

    /// <summary>
    /// Each name in the body of an instance is one of the library's, the instance's own, the template's to say or linked, and one of none of these is told by
    /// its name: nothing is passed over. Two instances given two values of a class, which clang gives no names, are two.
    /// </summary>
    [Fact]
    public async Task WhatAnInstanceMeans_IsLinked_OrToldByItsName()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            struct Pile { int all[2]; };
            int* begin(Pile&);
            int* end(Pile&);
            struct Cart { static constexpr int limit = 3; enum { most = 4 }; using Item = Pile; int size; };
            struct At { static constexpr int limit = 9; int value; constexpr At(int from) : value(from) { } };
            template <class T> int takes(T& cart) { typename T::Item one; cart.size = T::most; auto twice = [](int n) { return n + n; }; return twice(T::limit) + sizeof(one); }
            template <class T> int sums(T& of) { int all = 0; for (int one : of) all += one; return all; }
            template <At at, class T> int given() { return T::limit + at.value; }
            int uses(Cart& cart) { return takes(cart); }
            int loops(Pile& pile) { return sums(pile); }
            int first() { return given<At(1), Cart>(); }
            int second() { return given<At(2), At>(); }
            """);

        var unit = Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!;

        Assert.Equal(
            ["11 limit@4", "12 limit@5", "9 Item@4", "9 limit@4", "9 most@4", "9 size@4"],
            unit.Uses.SelectMany(use => unit.Instances[use.Instance].Runs.Select(run => $"{use.Line} {unit.Symbols[run].Name}@{unit.Symbols[run].Line}")).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(["10 begin", "10 end", "10 operator!=", "10 operator++", "10 operator=="], unit.Uses.SelectMany(use => unit.Instances[use.Instance].Open.Select(name => $"{use.Line} {name}")).Distinct().Order(StringComparer.Ordinal));
        Assert.Contains("11 Call a.cpp:8 given", Links(unit, "a.cpp"));
    }

    /// <summary>
    /// What an instance runs is said of it once: a place more that uses it costs one row however much it runs, and what it runs costs the same however many
    /// places use it; two instances under one place are two, and one that calls itself through another ends.
    /// </summary>
    [Fact]
    public async Task WhatAnInstanceRuns_IsSaidOnce_HoweverManyPlacesUseIt()
    {
        var one = await Rows(places: 10, functions: 20, types: 1);

        Assert.Equal(10, await Rows(20, 20, 1) - one);
        Assert.Equal(20, await Rows(10, 40, 1) - one);
        Assert.Equal(await Rows(10, 40, 1) - one + 10, await Rows(20, 40, 1) - one);
        Assert.Equal(2 * one, await Rows(10, 20, 2));

        async Task<int> Rows(int places, int functions, int types)
        {
            using var tree = new TempDirectory();
            var all = Enumerable.Range(0, functions).Select(at => at.ToString(CultureInfo.InvariantCulture)).ToList();
            var of = Enumerable.Range(0, types).Select(at => at.ToString(CultureInfo.InvariantCulture)).ToList();
            tree.WriteFile("a.cpp", string.Join('\n', (string[])[
                "template <class T> void back(int left);",
                $"template <class T> void runs(int left) {{ T value; {string.Concat(all.Select(at => $"value.f{at}(); "))}if (left > 0) back<T>(left - 1); }}",
                "template <class T> void back(int left) { runs<T>(left); }",
                .. of.Select(type => $"struct Type{type} {{ {string.Concat(all.Select(at => $"void f{at}(); "))}}};"),
                .. Enumerable.Range(0, places).Select(at => $"void place{at.ToString(CultureInfo.InvariantCulture)}() {{ {string.Concat(of.Select(type => $"runs<Type{type}>(1); "))}}}")]) + "\n");

            var unit = Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!;
            return unit.Uses.Count + unit.Instances.Sum(instance => instance.Runs.Count + instance.Next.Count);
        }
    }

    /// <summary>A name of a template where what is declared has a type clang has yet to find - an auto in a template - is read, and ends.</summary>
    [Fact]
    public async Task AnAutoInATemplate_IsRead()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            template <class T> struct Hash { T held; };
            template <> struct Hash<char> { };
            template <class T> auto made() { auto all = Hash<T>{}; auto* one = new Hash<T>; auto& other = all; const Hash<T>* two = one; return all; }
            auto given = made<int>();
            """);

        var links = Links(Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!, "a.cpp");

        Assert.Contains("3 Use a.cpp:1 Hash", links);
        Assert.Contains("4 Call a.cpp:3 made", links);
    }

    /// <summary>
    /// A place clang's library gives no name of its own is linked all the same: what a conversion no word asks for is run on, and a member of a template's class named by
    /// the template's parameter, which clang's index finds in the template.
    /// </summary>
    [Fact]
    public async Task WhatNoWordOfClangsWalkNames_IsLinked()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            struct Res { explicit operator bool() const; };
            struct Held { Res result;
              bool shown() const { bool one(result); return one; } };
            template <class T> struct Gives { using Item = T; };
            template <class T> struct Keeps { using Kept = typename Gives<T>::Item; };
            """);

        var links = Links(Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!, "a.cpp");

        Assert.Contains("3 Call a.cpp:1 operator bool", links);
        Assert.Contains("3 Use a.cpp:2 result", links);
        Assert.Contains("5 Use a.cpp:4 Item", links);
    }

    /// <summary>Clang makes no instance of a concept: each word of it that it names nothing at is marked by its name, and none of what it names or of a comment; so is one of a template's head, whatever a member names its parameter.</summary>
    [Fact]
    public async Task AConceptsWords_AreMarkedByTheirNames()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            template <class T> struct Traits { using type = T; };
            template <class T> concept Wide = T::limit > 3 && /* room */ sizeof(typename Traits<T>::type) > 2;
            template <class T> concept Sized = requires(const T& of) {
              of.size(); };
            template <class T> requires Wide<T> int shown(const T& of) { return of.shown; }
            template <class T, int N = sizeof(begin(T()))> struct Holds { void go(int begin); };
            """);

        var unit = Assert.Single((await ReadAsync(await ClangAsync(), tree, 1, new ClangQuestion(tree.Combine("a.cpp"), tree.Path, false, ["-std=c++20"]))).Answers).Unit!;

        Assert.Equal(["2 limit", "4 size", "6 begin"], unit.Unbound.Where(place => place.Name.Length > 0).Select(place => $"{place.Line} {place.Name}"));
    }

    /// <summary>A loop over a value that may change runs the <c>begin</c> of one that may not where a requirement keeps the other from being called.</summary>
    [Fact]
    public async Task ALoop_IsLinkedToTheBeginItsRangeMayCall()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            struct Pile { int all[2]; };
            template <class T> struct Shelf { T held;
              int* begin() requires (sizeof(T) > 99) { return held.all; }
              const int* begin() const { return held.all; }
              const int* end() const { return held.all + 2; } };
            int sum() { Shelf<Pile> shelf{}; int all = 0;
              for (int one : shelf) all += one;
              return all; }
            """);

        var unit = Assert.Single((await ReadAsync(await ClangAsync(), tree, 1, new ClangQuestion(tree.Combine("a.cpp"), tree.Path, false, ["-std=c++20"]))).Answers).Unit!;
        var links = Links(unit, "a.cpp");

        Assert.Contains("7 Call a.cpp:4 begin", links);
        Assert.DoesNotContain("7 Call a.cpp:3 begin", links);
    }

    /// <summary>
    /// What the compiler is asked to write runs is linked: an assignment's, a copy or a move as it is one, those of its fields; a comparison's,
    /// theirs. Braces that make a value run what makes the bases and fields they leave out. What a lambda does is the code it is written
    /// in: a call of it is neither a link nor a doubt. A template asked for an instance declares none.
    /// </summary>
    [Fact]
    public async Task WhatTheCompilerIsAskedToWrite_IsLinkedToWhatItRuns()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            struct Store { Store();
              Store& operator=(const Store&);
              Store& operator=(Store&&);
              bool operator==(const Store&) const;
            };
            struct Cart { Store held;
              Cart& operator=(const Cart&) = default;
              Cart& operator=(Cart&&) = default;
              bool operator==(const Cart&) const = default;
            };
            bool alike(const Cart& a, const Cart& b) { return a == b; }
            struct Base { Base(); };
            struct Middle : Base { int size; };
            void braces() { Middle value{}; }
            int calls() { auto twice = [](int n) { return n + n; }; return twice(1); }
            template <class T> struct Of { };
            template struct Of<int>;
            """);

        var unit = Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!;
        var links = Links(unit, "a.cpp");

        Assert.Superset(
            new HashSet<string>(StringComparer.Ordinal) { "7 Call a.cpp:2 operator=", "8 Call a.cpp:3 operator=", "9 Call a.cpp:4 operator==", "11 Call a.cpp:9 operator==", "14 Call a.cpp:12 Base" },
            links.ToHashSet(StringComparer.Ordinal));
        Assert.DoesNotContain("7 Call a.cpp:3 operator=", links);
        Assert.DoesNotContain("8 Call a.cpp:2 operator=", links);
        Assert.DoesNotContain(links, link => link.StartsWith("15 ", StringComparison.Ordinal) || link.StartsWith("17 ", StringComparison.Ordinal));
        Assert.DoesNotContain(unit.Declarations, declaration => declaration.Line == 17);
        Assert.Empty(unit.Unbound);
    }

    /// <summary>
    /// Every type a declaration or an expression names, wherever it stands in it, is a link from there: a type, and a specialization code writes
    /// of a template, which is not the template. What only another template's parameters say is linked to the template and marked.
    /// </summary>
    [Fact]
    public async Task EveryTypeNamed_IsLinkedWhereverItStands()
    {
        string[] places =
        [
            "struct Built0 : Repo<$> { };",
            "struct Built1 : Repo<Repo<$>> { };",
            "$ made();",
            "void taken($ one);",
            "void taken(const $* one);",
            "extern $ table[3];",
            "extern Repo<void($)> calls;",
            "extern Repo<$ (*)(int)> gives;",
            "typedef $ Named;",
            "using Other = Repo<$>;",
            "struct Holds { Repo<$> held; };",
            "void body() { check<$>(); }",
            "auto fresh = new $();",
            "Repo<$> brought = Repo<$>();",
            "auto cast = static_cast<$*>(nullptr);",
            "extern Two<Repo<$>, Repo<$>> twice;",
            "int size = sizeof($);",
            "bool small = is_small<$>;",
        ];
        const string Head = """
            struct Order { };
            template <class T> struct Hash { static int of(); };
            template <> struct Hash<char> { static int of(); typedef int type; };
            template <class T> struct Repo { };
            template <class T> void check();
            template <class T> constexpr bool is_small = false;
            template <class T> using Pile = Hash<T>;
            template <class A, class B> struct Two { };

            """;
        using var tree = new TempDirectory();
        tree.WriteFile("plain.cpp", Head + string.Join("\n", places.Select(place => place.Replace("$", "Order", StringComparison.Ordinal))));
        tree.WriteFile("special.cpp", Head + string.Join("\n", [.. places.Select(place => place.Replace("$", "Hash<char>", StringComparison.Ordinal)), "Pile<char> pile;", "extern const Pile<char>* piled;", "typedef Pile<char> Piles;", "struct Twice : Repo<Repo<Hash<char>>> { };", "int own = Hash<char>::of();", "Hash<char>::type typed;", "template <class T> int within() { return Hash<T>::of(); }", "int unsaid = sizeof(Pile<char>);"]));

        var read = await ReadAsync(tree, 1, "plain.cpp", "special.cpp");
        var plain = Links(read.Answers[0].Unit!, "plain.cpp");
        var special = Links(read.Answers[1].Unit!, "special.cpp");
        var after = 9 + places.Length;

        Assert.Equal([], Enumerable.Range(9, places.Length).Where(line => !plain.Contains($"{line} Use plain.cpp:1 Order")).Select(line => plain.Where(link => link.StartsWith($"{line} ", StringComparison.Ordinal))));
        Assert.Equal([], Enumerable.Range(9, places.Length + 6).Where(line => !special.Contains($"{line} Use special.cpp:3 Hash")).Select(line => special.Where(link => link.StartsWith($"{line} ", StringComparison.Ordinal))));
        Assert.Equal([$"{after + 6} Use special.cpp:2 Hash"], special.Where(link => link.EndsWith(" Use special.cpp:2 Hash", StringComparison.Ordinal) && !link.StartsWith("7 ", StringComparison.Ordinal)));
        Assert.Contains(read.Answers[1].Unit!.Unbound, place => place.Line == after + 6 && place is { Kind: ClangUnboundKind.Specialized });
        Assert.Contains(read.Answers[1].Unit!.Unbound, place => place.Line == after + 7 && place is { Kind: ClangUnboundKind.Specialized });
        Assert.DoesNotContain(read.Answers[1].Unit!.Unbound, place => place.Line < after + 6 && place.Kind == ClangUnboundKind.Specialized && place.Line != 7);
    }

    /// <summary>A place that names a specialized template thousands of times has its type gone through once: with each looked for anew this would not end.</summary>
    [Fact]
    public async Task ATypeOfThousandsOfArguments_IsGoneThroughOnce()
    {
        const int Arguments = 4000;
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", $"""
            template <int N> struct Box {"{ };"}
            template <> struct Box<1> {"{ };"}
            template <class... T> struct Of;
            extern Of<{string.Join(", ", Enumerable.Range(0, Arguments).Select(at => $"Box<{at}>"))}> all;
            """);

        var links = Links(Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!, "a.cpp");

        Assert.Contains("4 Use a.cpp:1 Box", links);
        Assert.Contains("4 Use a.cpp:2 Box", links);
    }

    /// <summary>
    /// Braces make each part they leave out by its constructor of no argument: the parts before and after one named, those after a part whose own
    /// braces are left out, those of braces within braces and of an array's items. One given to a part makes nothing else. The items an array has past its
    /// braces' are made of the class its declaration names, which is linked to what making one runs.
    /// </summary>
    [Fact]
    public async Task BracesAreLinkedToWhatMakesThePartsTheyLeaveOut()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            struct Store { Store(); Store(int size); };
            struct Config { Store store; int port; };
            struct Point { int x, y; };
            struct Quad { Point at; Store store; };
            struct Outer { Config inner; int size; };
            Config named{.port = 1};
            Quad flat{1, 2};
            Config all[] = {{}, {}};
            Outer deep{{}, 1};
            Config given{Store(3), 1};
            Quad whole{{1, 2}, Store(3)};
            Config some[3] = {{Store(3), 1}};
            Config none[1] = {{Store(3), 1}};
            """);

        var links = Links(Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!, "a.cpp");
        var unit = Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!;
        var fresh = unit.Symbols.Select((symbol, at) => (symbol, at)).Single(one => one.symbol.Id.EndsWith("@F@Store#", StringComparison.Ordinal)).at;

        Assert.Equal([6, 7, 8, 9], unit.Links.Where(link => link.Symbol == fresh && link.Line > 5).Select(link => link.Line).Distinct().Order());
        Assert.Contains("10 Call a.cpp:1 Store", links);
    }

    /// <summary>
    /// Braces within braces that a class with constructors is given are linked to the constructor they are the arguments of, at whatever depth and through a
    /// library's class: clang's own choice, by the types given, of a list, of no argument.
    /// </summary>
    [Fact]
    public async Task BracesWithinBraces_AreLinkedToTheConstructorTheyAreGivenTo()
    {
        using var tree = new TempDirectory();
        using var system = new TempDirectory();
        system.WriteFile("list.h", """
            namespace std { template <class E> class initializer_list { const E* begin; __SIZE_TYPE__ size; }; }
            template <class A, class B> struct pair { A a; B b; pair(const A&, const B&); };
            """);
        tree.WriteFile("a.cpp", """
            #include <list.h>
            struct Money { Money();
              explicit Money(int);
              Money(int, const char*);
              Money(double, const char*);
              Money(long, long, long = 0);
            };
            struct Config { Money held; int port; };
            struct Many { Many(std::initializer_list<Money>); };
            struct Holder { Holder(Money, int); };
            Config a{{}, 1};
            Config b{{1, "e"}, 1};
            Money table[] = {{1, "e"}, {2.0, "f"}, {}};
            Config rows[] = {{{1, "e"}, 1}, {{3L, 4L}, 2}};
            Many many{{1, "e"}, {2.0, "f"}};
            Holder deep[] = {{{1, "e"}, 1}};
            Config wide{{1.5f, "d"}, 1};
            pair<Money, int> library[] = {{{1, "e"}, 1}};
            """);

        var unit = Assert.Single((await ReadAsync(await ClangAsync(), tree, 1, [new ClangQuestion(tree.Combine("a.cpp"), tree.Path, false, ["-std=c++20", "-isystem", system.Path])])).Answers).Unit!;
        var made = unit.Links.Where(link => link.Line > 10 && link.Kind == ClangLinkKind.Call && unit.Symbols[link.Symbol].Name == "Money").Select(link => $"{link.Line}: {unit.Symbols[link.Symbol].Line}").Distinct().Order(StringComparer.Ordinal);

        Assert.Equal(["11: 2", "12: 4", "13: 2", "13: 4", "13: 5", "14: 4", "14: 6", "15: 4", "15: 5", "16: 4", "17: 5", "18: 4"], made);
        Assert.Contains("16 Call a.cpp:10 Holder", Links(unit, "a.cpp"));
        Assert.Empty(unit.Unbound);
    }

    /// <summary>
    /// An item of braces that is no value of the class it makes is what a constructor of it is given; one that takes a list goes before another, and with
    /// no item is made by where the class has none of no argument.
    /// </summary>
    [Fact]
    public async Task AnItemOfAnotherType_IsWhatAConstructorIsGiven_AndOneOfAListGoesFirst()
    {
        using var tree = new TempDirectory();
        using var system = new TempDirectory();
        system.WriteFile("list.h", "namespace std { template <class E> class initializer_list { const E* begin; __SIZE_TYPE__ size; }; }\n");
        tree.WriteFile("a.cpp", """
            #include <list.h>
            struct Name {
              Name(const char*);
              Name(int);
            };
            struct Config { Name name; int port; };
            struct Bag { Bag(int);
              Bag(std::initializer_list<long>);
            };
            struct Only { Only(std::initializer_list<Name>); };
            Config c{3, 1};
            Config d{"eur", 1};
            Name names[] = {1, "e"};
            Bag bags[] = {{1}};
            Bag longs[] = {{1L, 2L}};
            Only only[] = {{}, {1, "e"}};
            Name given(1);
            Config e{given, 1};
            """);

        var unit = Assert.Single((await ReadAsync(await ClangAsync(), tree, 1, [new ClangQuestion(tree.Combine("a.cpp"), tree.Path, false, ["-std=c++20", "-isystem", system.Path])])).Answers).Unit!;
        var made = unit.Links.Where(link => link.Line is > 10 and not 17 && link.Kind == ClangLinkKind.Call).Select(link => $"{link.Line}: {unit.Symbols[link.Symbol].Line}").Distinct().Order(StringComparer.Ordinal);

        Assert.Equal(["11: 4", "12: 3", "13: 3", "13: 4", "14: 8", "15: 8", "16: 10", "16: 3", "16: 4"], made);
        Assert.Empty(unit.Unbound);
    }

    /// <summary>A value taken over whose type writes how it is ended, or a field that may not change, is copied: what copies is linked, and not what takes over.</summary>
    [Fact]
    public async Task WhatCannotBeTakenOver_IsCopied()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            struct Store { Store();
              Store(const Store&);
              Store(Store&&);
              Store& operator=(const Store&);
              Store& operator=(Store&&);
            };
            struct Holder { Store held; ~Holder(); };
            struct Outer { Holder holder; };
            struct Fixed { const Store held; };
            struct Free { Store held; };
            template <class T> T&& over(T& value) { return static_cast<T&&>(value); }
            void one(Outer& from) { Outer to = over(from); }
            void two(Fixed& from) { Fixed to = over(from); }
            void three(Free& from) { Free to = over(from); }
            void four(Outer& from, Outer& to) { to = over(from); }
            """);

        var links = Links(Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!, "a.cpp");

        Assert.Equal(
            ["12 Call a.cpp:2 Store", "13 Call a.cpp:2 Store", "14 Call a.cpp:3 Store", "15 Call a.cpp:4 operator="],
            links.Where(link => link.Contains(" Call a.cpp:2 ", StringComparison.Ordinal) || link.Contains(" Call a.cpp:3 ", StringComparison.Ordinal) || link.Contains(" Call a.cpp:4 ", StringComparison.Ordinal) || link.Contains(" Call a.cpp:5 ", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>An instance asked for by a macro declares nothing, as one asked for by its own words.</summary>
    [Theory]
    [InlineData("#define MAKE(T) template struct Of<T>;", "MAKE(int)", false)]
    [InlineData("#define MAKE(T) extern template struct Of<T>;", "MAKE(int)", false)]
    [InlineData("#define MAKE(T) MADE(T)", "MAKE(int)", false)]
    [InlineData("#define MAKE(T) T", "MAKE(template struct Of<int>;)", false)]
    [InlineData("#define MAKE(T) template <> struct Of<T> { };", "MAKE(int)", true)]
    [InlineData("#define MAKE(T) T", "MAKE(template <> struct Of<int> { };)", true)]
    public async Task AnInstanceAMacroAsksFor_IsNoSpecialization(string macro, string used, bool declares)
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", $"template <class T> struct Of {{ }};\n#define MADE(T) template struct Of<T>;\n{macro}\n{used}\nOf<int> made;\n");

        var unit = Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!;

        Assert.Equal(declares, unit.Declarations.Any(declaration => declaration.Line == 4));
        Assert.Contains($"5 Use a.cpp:{(declares ? 4 : 1)} Of", Links(unit, "a.cpp"));
    }

    /// <summary>A class with nothing in it that a macro writes whole is declared, though what stands after the macro asks for an instance; and a macro that says how that is seen declares nothing.</summary>
    [Theory]
    [InlineData("#define MAKE struct Empty { };", true)]
    [InlineData("#define MAKE INNER", true)]
    [InlineData("#define MAKE SEEN", false)]
    public async Task AClassAMacroWritesWhole_IsDeclared_WhateverStandsAfterIt(string macro, bool declares)
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", $"template <class T> struct Of {{ }};\n#define INNER struct Empty {{ }};\n#define SEEN\n{macro}\nMAKE template struct Of<int>;\n");

        var unit = Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!;

        Assert.Equal(declares, unit.Declarations.Any(declaration => declaration.Line == 5));
    }

    /// <summary>
    /// What one macro writes beside another, or by the name of a third it is given, is each told by itself: an instance by its members, which are its template's, and a
    /// specialization by those code writes.
    /// </summary>
    [Theory]
    [InlineData("#define MAKE(T) template struct Of<T>; template <> struct Name<T> { int made; };", "MAKE(int)")]
    [InlineData("#define MAKE(T) template <> struct Name<T> { int made; }; template struct Of<T>;", "MAKE(int)")]
    [InlineData("#define EACH(X) X(int)", "EACH(ASKED) EACH(NAMED)")]
    [InlineData("#define SHOWN", "SHOWN template struct Of<int>; template <> struct Name<int> { int made; };")]
    [InlineData("#define SHOWN extern", "SHOWN template struct Of<int>; template <> struct Name<int> { int made; };")]
    public async Task AnInstanceAndASpecializationMacrosWrite_AreEachToldByWhatTheyHold(string macro, string used)
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", $"template <class T> struct Of {{ T held; int size() {{ return 1; }} }};\ntemplate <class T> struct Name {{ }};\n#define ASKED(T) template struct Of<T>;\n#define NAMED(T) template <> struct Name<T> {{ int made; }};\n{macro}\n{used}\nOf<int> one;\nName<int> two;\n");

        var unit = Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!;
        var links = Links(unit, "a.cpp");

        Assert.Equal(["Name", "made"], unit.Declarations.Where(declaration => declaration.Line == 6).Select(declaration => unit.Symbols[declaration.Symbol].Name).Order(StringComparer.Ordinal));
        Assert.Contains("7 Use a.cpp:1 Of", links);
        Assert.Contains("8 Use a.cpp:6 Name", links);
    }

    /// <summary>A clang whose library does not tell what is asked of it is told so with the version it says, and with what installs one that does, on each system by its own means.</summary>
    [Theory]
    [InlineData(PlatformId.Windows, "LLVM's own installer has it, and a Visual Studio whose component 'C++ Clang Compiler for Windows' is that new, as Visual Studio 2022's is not")]
    [InlineData(PlatformId.MacOs, "a newer Xcode or its Command Line Tools have it; Apple numbers its clang otherwise, so the one there is asked what it tells, and not judged by its number")]
    [InlineData(PlatformId.Linux, "a distribution's libclang package of that version has it, as Ubuntu's libclang1-21 beside libclang-common-21-dev: clang 18, Ubuntu 24.04's own, is too old")]
    public void AClangTooOld_IsToldSo_WithWhatInstallsANewerOne(PlatformId system, string installs)
        => Assert.Equal(
            "it is too old: it says it is 'clang version 18.1.3', and does not tell what an instance of a template holds, without which a test would be missed in silence. "
                + $"C and C++ are read with clang 21 or a later one: {installs}",
            ClangLibrary.TooOld("clang version 18.1.3", system));

    /// <summary>
    /// A loop over a range calls the range's own <c>begin</c> and <c>end</c>, a constant one's where it is constant, and its iterator's
    /// operators; where one is no member its line is marked. A structured binding names each field it takes.
    /// </summary>
    [Fact]
    public async Task ALoopOverARange_CallsWhatItsTypeSays_AndABindingNamesTheFields()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", """
            struct At { int operator*() const; At& operator++(); bool operator!=(const At&) const; };
            struct Bag {
              At begin(); At end();
              At begin() const;
              At end() const;
            };
            struct Free { };
            At begin(const Free&);
            At end(const Free&);
            struct Pair { int first; int second; };
            void goes(const Bag& bag) { for (int one : bag) { (void)one; } }
            void finds(const Free& free) { for (int one : free) { (void)one; } }
            void takes(const Pair& pair) { auto [a, b] = pair; }
            void plain() { int all[2] = { 1, 2 }; for (int one : all) { (void)one; } }
            """);

        var unit = Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Unit!;
        var links = Links(unit, "a.cpp");

        Assert.Equal(["11 Call a.cpp:1 operator!=", "11 Call a.cpp:1 operator*", "11 Call a.cpp:1 operator++", "11 Call a.cpp:4 begin", "11 Call a.cpp:5 end"], links.Where(link => link.StartsWith("11 Call", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(["13 Use a.cpp:10 first", "13 Use a.cpp:10 second"], links.Where(link => link.StartsWith("13 Use a.cpp:10 ", StringComparison.Ordinal) && !link.EndsWith("Pair", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal([(12, ClangUnboundKind.Range)], unit.Unbound.Select(place => (place.Line, place.Kind)).Distinct());
    }

    /// <summary>
    /// An error in a header outside the tree, none of whose notes names the tree, is not the unit's own: the headers are made for
    /// another clang. One in what the tree's code asks of such a header's template is, and so is a header no clang finds, which is named.
    /// </summary>
    [Fact]
    public async Task AnErrorOfAHeaderOutsideTheTree_IsNotTheUnitsOwn_UnlessTheTreeAskedForIt()
    {
        using var tree = new TempDirectory();
        using var system = new TempDirectory();
        system.WriteFile("newer.h", "#error this header needs a newer clang\n");
        system.WriteFile("strict.h", "template <class T> void only(T) { static_assert(sizeof(T) == 1, \"one byte\"); }\n");
        tree.WriteFile("a.cpp", "#include <newer.h>\n");
        tree.WriteFile("b.cpp", "#include <strict.h>\nvoid b() { only(1L); }\n");
        tree.WriteFile("c.cpp", "#include \"sub/nowhere.h\"\n");
        string[] options = ["-std=c++20", "-isystem", system.Path];

        var answers = (await ReadAsync(await ClangAsync(), tree, 1, [.. new[] { "a.cpp", "b.cpp", "c.cpp" }.Select(file => new ClangQuestion(tree.Combine(file), tree.Path, false, options))])).Answers;

        Assert.Equal([ClangFailure.Lacking, ClangFailure.Own, ClangFailure.Own], answers.Select(answer => answer.Failure));
        Assert.Equal(["sub/nowhere.h"], answers[2].Missing);
    }

    /// <summary>A file is one of the graph's however an <c>#include</c> spells it: by a link on the way, and in another letter case where the system finds it so.</summary>
    [Fact]
    public async Task AFile_IsOneHoweverItIsSpelt()
    {
        using var tree = new TempDirectory();
        tree.WriteFile(Path.Combine("inc", "shop.h"), "int price();\n");
        var other = File.Exists(tree.Combine("inc", "SHOP.H")) ? "INC/SHOP.H" : "inc/../inc/./shop.h";
        tree.WriteFile("a.cpp", $"#include \"{other}\"\nint a() {{ return price(); }}\n");
        var answers = new List<ClangAnswer>();

        _ = await Readers().ReadAsync(
            await ClangAsync(), tree.Path, [new(tree.Combine("a.cpp"), tree.Path, false, [])], ["a.cpp", "inc/shop.h"], (_, answer) => answers.Add(answer), 1, TestContext.Current.CancellationToken);

        Assert.Equal(["a.cpp", "inc/shop.h"], Assert.Single(answers).Unit!.Trees.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A file clang finds an error in is left out whole, with clang's first words and how many more it had; one that ends
    /// clang is left out by itself, asked for once; and every file beside them, before and after, is read.
    /// </summary>
    [Fact]
    public async Task AFileClangRefuses_AndOneThatEndsIt_AreLeftOut_AndTheRestAreRead()
    {
        using var tree = new TempDirectory();
        tree.WriteFile("first.cpp", "int first() { return 1; }\n");
        tree.WriteFile("bad.cpp", "int f(int);\nint bad() { f(1); missing(2); gone(3); return f(3); }\n");
        tree.WriteFile("crash.cpp", "#pragma clang __debug crash\n");
        tree.WriteFile("last.cpp", "int last() { return 1; }\n");

        var answers = (await ReadAsync(tree, 1, "first.cpp", "bad.cpp", "crash.cpp", "last.cpp")).Answers;

        Assert.Equal([true, false, false, true], answers.Select(answer => answer.Unit is not null));
        Assert.Equal($"{tree.Combine("bad.cpp")}:2: error: use of undeclared identifier 'missing' (and 1 more)", answers[1].Problem);
        Assert.Equal("clang crashed reading it", answers[2].Problem);
        Assert.Equal([ClangFailure.Own, ClangFailure.Unanswered], [answers[1].Failure, answers[2].Failure]);
        Assert.Equal(["last"], answers[3].Unit!.Symbols.Select(symbol => symbol.Name));
    }

    /// <summary>
    /// The let-through list is the only way an option comes to clang: a file of options in the directory a build compiles in,
    /// named as clang names one it takes by itself, is not read, nor is a variable clang takes options of.
    /// </summary>
    [Fact]
    public async Task AFileOfOptionsInTheBuildsDirectory_IsNotRead()
    {
        using var tree = new TempDirectory();

        foreach (var name in new[] { "clang", "clang++", "clang-cl" })
        {
            tree.WriteFile(name + ".cfg", "-DFROM_A_FILE");
        }

        tree.WriteFile("a.cpp", "#ifdef FROM_A_FILE\n#error it was read\n#endif\nint a;\n");

        Assert.Null(Assert.Single((await ReadAsync(tree, 1, "a.cpp")).Answers).Problem);
        Assert.Equal(
            ["CL", "_CL_", "CCC_OVERRIDE_OPTIONS", "CCC_ADD_ARGS", "CLANG_CONFIG_FILE_SYSTEM_DIR", "CLANG_CONFIG_FILE_USER_DIR", "CPATH", "C_INCLUDE_PATH", "CPLUS_INCLUDE_PATH", "INCLUDE", "EXTERNAL_INCLUDE", "SDKROOT"],
            ClangReaders.Options);
    }

    /// <summary>
    /// A build's list of compiles an agent's work may have written names its compiler by a path, and clang takes options of a
    /// file beside the program it is named as, options that load code among them: that file is not read, for clang is never
    /// named by that path.
    /// </summary>
    [Theory]
    [InlineData("clang++")]
    [InlineData("clang")]
    [InlineData("clang-cl")]
    public async Task AFileOfOptionsBesideTheProgramACompileNames_IsNotRead(string program)
    {
        using var tree = new TempDirectory();
        tree.WriteFile(Path.Combine("tools", program + ".cfg"), "-DFROM_A_FILE");
        tree.WriteFile("a.cpp", "#ifdef FROM_A_FILE\n#error it was read\n#endif\nint a;\n");
        var json = System.Text.Json.JsonSerializer.Serialize(new[] { new { directory = tree.Path, file = "a.cpp", arguments = new[] { tree.Combine("tools", program), "a.cpp" } } });

        var compile = Assert.Single(ClangCompiles.Read(json, tree.Path, OperatingSystem.IsWindows(), _ => null).Compiles);
        var clang = await ClangAsync();
        await SkipWhereNoneOfClAsync(clang, compile.Cl);
        var readings = await ReadAsync(clang, tree, 1, compile.Question().Question!);

        Assert.Null(Assert.Single(readings.Answers).Problem);
    }

    /// <summary>The hidden command answers for a language that has such a child alone, and says so of any other, and of a child not told what it needs.</summary>
    [Theory]
    [InlineData("none", "no language 'none' is read in a process of its own")]
    [InlineData("cpp", "it takes the library to load, the folder of clang's own headers and the root of the tree")]
    public void AChildAskedWrongly_SaysWhy(string language, string why)
    {
        using var output = new MemoryStream();
        using var error = new StringWriter();

        Assert.Equal((int)HarnessExit.UsageError, CodeGraphReadingChildren.Run(language, [], TextReader.Null, output, error));
        Assert.Equal(why, error.ToString().TrimEnd());
        Assert.Equal(0, output.Length);
    }

    /// <summary>
    /// What a build's compiler only warns of, and clang by itself takes for an error, leaves no file unread: a function of C no declaration says, as gcc before 14 builds it, and a value narrowed in
    /// braces. What no compiler makes sense of does.
    /// </summary>
    [Theory]
    [InlineData("a.c", "int use(void) { return undeclared(1); }\n", "-std=gnu11", true)]
    [InlineData("a.c", "int *use(int x) { return x; }\n", "-std=gnu11", true)]
    [InlineData("a.cpp", "int use(long long x) { int all[] = { x }; return all[0]; }\n", "-std=c++17", true)]
    [InlineData("a.cpp", "int use() { return undeclared(1); }\n", "-std=c++17", false)]
    public async Task WhatABuildsCompilerWarnsOf_LeavesNoFileUnread(string name, string text, string standard, bool isRead)
    {
        using var tree = new TempDirectory();
        tree.WriteFile(name, text);

        var answer = Assert.Single((await ReadAsync(await ClangAsync(), tree, 1, new ClangQuestion(tree.Combine(name), tree.Path, false, [standard]))).Answers);

        Assert.Equal(isRead, answer.Problem is null);
    }

    /// <summary>
    /// A file a MinGW's gcc builds is read with that MinGW's own headers, and none of Visual Studio's beside it, which a clang
    /// made for Visual Studio reads by itself, its answer no different to look at.
    /// </summary>
    [Fact]
    public async Task AFileAMinGwBuilds_IsReadWithItsOwnHeaders()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a MinGW is Windows'.");
        var gcc = Runner.Locate("g++").Path;
        Assert.SkipWhen(gcc is null, "no g++ is on the PATH.");

        // <root>/lib/gcc/<target>/<version>/libgcc.a, as CMake says the directory it is in.
        var said = await Runner.RunAsync(new ProcessRequest { FileName = gcc!, Arguments = ["-print-libgcc-file-name"] }, TestContext.Current.CancellationToken);
        var links = Path.GetDirectoryName(Path.GetFullPath(said.StandardOutput.Trim()))!;
        Assert.SkipUnless(links.Contains("mingw", StringComparison.Ordinal), "the g++ on the PATH is no MinGW's.");
        var root = Path.GetFullPath(Path.Combine(links, "..", "..", "..", ".."));
        var clang = await ClangAsync();
        using var tree = new TempDirectory();
        tree.WriteFile("a.cpp", "#include <vector>\nint count(const std::vector<int>& of) { return static_cast<int>(of.size()); }\n");
        var compile = ClangCompile.Of(new CMakeCompile("a", string.Empty, tree.Combine("a.cpp"), "CXX", new(gcc!, "GNU", false, [links]), ["-std=gnu++17"]), tree.Path);

        var answer = Assert.Single((await ReadAsync(clang, tree, 1, compile.Question().Question!)).Answers);

        Assert.Null(answer.Problem);
        Assert.Single(answer.Unit!.Files, file => Path.GetFileName(file) == "vector" && file.StartsWith(root, StringComparison.OrdinalIgnoreCase));
        Assert.All(answer.Unit.Files, file => Assert.True(
            new[] { root, tree.Path, clang.Resources }.Any(from => file.StartsWith(Path.GetFullPath(from), StringComparison.OrdinalIgnoreCase)), file));
    }

    /// <summary>
    /// A file whose code nests deeper than a thread's stack holds a walk of it, a call a level, is read whole: each of its calls is
    /// bound. Clang's own reading ends at a depth of its own, some thousands more, and leaves the file out as any that ends it.
    /// </summary>
    [Fact]
    public async Task AFileNestedFarDeep_IsReadWhole()
    {
        const int Calls = 5_000;
        using var tree = new TempDirectory();
        tree.WriteFile("deep.cpp", $"int one();\nint all() {{ return {string.Join(" + ", Enumerable.Repeat("one()", Calls))}; }}\n");

        var answer = Assert.Single((await ReadAsync(tree, 1, "deep.cpp")).Answers);

        Assert.Null(answer.Problem);
        Assert.Equal(Calls, answer.Unit!.Links.Count(link => link.Kind == ClangLinkKind.Call));
    }

    /// <summary>A library that does not load reads nothing, and says which and why, no child started for each file.</summary>
    [Fact]
    public async Task ALibraryThatDoesNotLoad_ReadsNothing_AndSaysWhich()
    {
        using var tree = new TempDirectory();
        var library = tree.Combine("libclang.none");

        var readings = await ReadAsync(new(library, tree.Path), tree, 1, new ClangQuestion(tree.Combine("a.c"), tree.Path, false, []));

        Assert.Null(readings.Clang);
        Assert.Empty(readings.Answers);
        Assert.StartsWith($"libclang '{library}' could not be used: ", readings.Problem, StringComparison.Ordinal);
    }
}
