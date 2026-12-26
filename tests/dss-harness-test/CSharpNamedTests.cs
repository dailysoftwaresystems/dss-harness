using System.Reflection;
using System.Text.Json;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>How the binder asks the compiler what a name is of (<see cref="CSharpBinder.Named"/>), and what the compiler it asks is told to do (<see cref="CSharpCompilations.OptionsOf"/>).</summary>
public sealed class CSharpNamedTests
{
    /// <summary>The kind that asks what came with C# 14, so of the compilers that read it alone (<see cref="Same"/>).</summary>
    private const string BlockMembers = "an extension block's members";

    /// <summary>Each kind of thing a body names or runs: what it is, the code, and whether the compiler finds an error in it.</summary>
    public static TheoryData<string, string, bool> Kinds { get; } = new()
    {
        { "an extension reduced on its receiver", "text.Kept(); text?.Kept()?.Kept(1); items.Where(item => item is not null).Select(item => item.Kept()).ToList();", false },
        { "an extension called on its class", "Extensions.Kept(text); Enumerable.ToList(items); Extensions.Kept<string?>(null);", false },
        { BlockMembers, "\"a\".Many(); (\"a\").Many(); _ = \"b\".Held; string.Made();", false },
        { "a delegate's value called", "Func<int, string?> local = a => null; local(1)?.Kept(); _held(2); Given()(3); Maybe?.Invoke(4); local.Invoke(5); this._held(6);", false },
        { "a method group made a delegate", "Func<string?, string?> one = Kept; Func<string?, string?> two = Extensions.Kept; Func<string?> three = text.Kept; Take(Kept); one += Kept;", false },
        { "a query's hidden calls", "var all = from item in items where item != null join other in items on item equals other into joined from each in joined.DefaultIfEmpty() let kept = each.Kept() orderby kept descending, item select new { item, kept }; _ = from item in new Queried() where true select item;", false },
        { "a collection's initializer", "_ = new List<string?> { text, null }; _ = new Dictionary<string, string?> { [\"a\"] = text }; _ = new Dictionary<string, string?> { { \"b\", null } }; _ = new Bag { 1, { 2, text } }; Bag spread = [.. new[] { 1 }, 2]; string?[] array = [text, .. items];", false },
        { "a deconstruction", "var (first, second) = new Pair(text, 1); (text, _) = new Pair(null, 2); foreach (var (one, two) in new[] { new Pair(text, 3) }) { one.Kept(); } _ = new Pair(text, 4) is (null, 5); var (key, value) = new KeyValuePair<string?, int>(text, 6);", false },
        { "an await and a foreach by their patterns", "var got = await new Waited(); got.Kept(); await foreach (var one in new Async()) { one.Kept(); } foreach (var each in new Walked()) { each.Kept(); } await using var held = new Closed(); using var closed = new Closed();", false },
        { "a generic whose type is inferred", "var made = Made(text); var both = Both(text, \"a\"); Made(made).Kept(); Made((text, both)); Made(new { text }); var chosen = text is null ? null : Made(items); Made(default(int?)); Taken(() => text); Taken(() => \"a\");", false },
        { "an operator, an index and a conversion", "var money = new Money(1) + new Money(2); money += 1; money++; int plain = (int)money; Money back = plain; _ = money[0] ?? money[^1]; if (money && back) { } _ = money == back; _ = $\"{money}{text}\"; _ = money with { };", false },
        { "a member through this, a base and a condition", "this.Of(1); base.Of(2); Of(3); Of(text); (this.Of)(4); int Local(string? a) => a?.Length ?? Of(a); Local(text); Finds.Of(text); global::Finds.Of(\"a\"); nameof(Local).Kept(); _ = Name?.Length; Name = text; Name ??= Made(text);", false },
        { "what the code runs as it finds it", "late.Kept(1); late.Name = text; Made(late); Of(late); Extensions.Kept(text, late); _ = new Pair(late, 1); foreach (var each in late) { each.Kept(); }", false },
        { "a function pointer", "unsafe { delegate*<string?, string?> pointer = &Kept; pointer(text)?.Kept(); }", false },
        { "a bind that fails", "Absent(1); text.Absent(); Of(); Of(1, 2, 3); items.Select(1); text.Kept(1, 2); Absent.Of(text); new Pair(); new Absent(text); Of(items).Kept(); items.First().Absent(); Ambiguous(null); Private.Hidden(); var (a, b, c) = new Pair(text, 1); string wrong = 1; int? less = text; Money paid = Of(items); paid = Of(); Pay(Of(1, 2)); Pay(Of(items)); Money Owed() => Of(items); Func<string?, int> counted = Of; Money told = counted(1); Money kept = text.Kept(1, 2, 3); paid = this.Of(items);", true },
    };

    /// <summary>What each kind of thing a body names is told as, by the compiler of the package the tool ships with (<see cref="Same"/>).</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void WhatABodyNames_IsToldAsABuildsOwnCompilerTellsIt(string kind, string code, bool fails)
        => Assert.SkipUnless(Same(kind, code, fails), $"Roslyn {Compiler} does not read C# 14's extension blocks.");

    /// <summary>
    /// And by the compiler of each SDK on the machine, which a bind of a repository runs through and which may be older than the
    /// package's: this test's own code, and the part that binds, loaded beside that compiler. Its output says each SDK asked, and
    /// of which a kind asks what its compiler does not read.
    /// </summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task WhatABodyNames_IsToldAsABuildsOwnCompilerTellsIt_ByEachSdksCompiler(string kind, string code, bool fails)
    {
        var machine = new HarnessFactory().ProcessRunner;
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");

        var listed = await machine.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["--list-sdks"] }, TestContext.Current.CancellationToken);
        var compilers = new CSharpCompilers(machine, CSharpTrees.Files, TestHost.System);
        var folders = HostProbes.ReadSdks(listed.StandardOutput).Select(sdk => compilers.Of(new DotnetSdk(sdk.Version, Path.Combine(sdk.Location, sdk.Version))))
            .Where(compiler => compiler.Make is not null).Select(compiler => compiler.Folder).ToList();
        var ran = 0;
        Assert.SkipUnless(folders.Count > 0, "No SDK on this machine holds a compiler the tool binds through.");

        foreach (var folder in folders)
        {
            // Said before it runs, so a row that fails says by which.
            TestContext.Current.TestOutputHelper?.WriteLine($"{kind}: {folder}");
            var same = BesideCompiler.Of(folder, typeof(CSharpNamedTests))
                .GetMethod(nameof(Same), BindingFlags.NonPublic | BindingFlags.Static)!;

            if ((bool)same.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [kind, code, fails], null)!)
            {
                ran++;
            }
            else
            {
                TestContext.Current.TestOutputHelper?.WriteLine("  not asked: its compiler does not read C# 14's extension blocks");
            }
        }

        Assert.SkipUnless(ran > 0, "No SDK on this machine holds a compiler that reads C# 14's extension blocks.");
    }

    /// <summary>Where each row writes its tree, one directory each.</summary>
    private static readonly string Trees = Path.Combine(TestHost.TemporaryRoot, "named-" + Guid.NewGuid().ToString("N")[..12]);

    /// <summary>
    /// The compilations every row's tree is made by, one for each compiler this code is loaded beside: each reads the
    /// framework's assemblies once for all rows, where a row of its own read all of them again. A row's sources and its
    /// build's command line are its own.
    /// </summary>
    private static readonly CSharpCompilations Compilations = Made();

    private static CSharpCompilations Made()
    {
        Directory.CreateDirectory(Trees);
        return new CSharpCompilations(CSharpTrees.Files, PathCase.In(CSharpTrees.Files, Trees), Trees, CSharpTrees.PlaceOf(Trees));
    }

    /// <summary>
    /// Asserts that each name in <paramref name="code"/>, in a file of a build that has nullable reference types, is told as the
    /// compiler tells the name itself, following each value for whether it may be null as a build does - its symbol, why none,
    /// and the candidates of one it cannot bind -, and that the whole extract is, to the byte, the one a compiler that follows
    /// them gives. A doubt says the compiler's first error at its place: here none is one of a value that may be null, though
    /// the build raises those warnings to errors; where one was, the error of the name itself is said in its place. False, and
    /// nothing asked, of the one kind that asks what a compiler before C# 14 does not read; every other is asked of each, beside
    /// an extension block where the compiler reads one.
    /// </summary>
    private static bool Same(string kind, string code, bool fails)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var blocks = !CSharpSyntaxTree.ParseText(Blocks, new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: cancellationToken).GetDiagnostics(cancellationToken).Any();

        // The compiler itself says whether it reads them, held to the first that does: no kind is left out of one that can be asked it.
        Assert.Equal(Compiler >= new Version(4, 14), blocks);

        if (kind == BlockMembers && !blocks)
        {
            return false;
        }

        using var temp = new TempDirectory(Trees, "tree-");
        var root = temp.Path;
        File.WriteAllText(Path.Combine(root, "Finds.cs"), $"{Usings}class Finds : Based\n{{\n{Members}\n    public async Task<object?> All(string? text, List<string?> items, dynamic late)\n    {{\n        await Task.Yield();\n        {code}\n        return null;\n    }}\n}}\n");
        File.WriteAllText(Path.Combine(root, "Others.cs"), Usings + Others);
        string[] names = blocks ? ["Finds.cs", "Others.cs", "Blocks.cs"] : ["Finds.cs", "Others.cs"];

        if (blocks)
        {
            File.WriteAllText(Path.Combine(root, "Blocks.cs"), Blocks);
        }

        var (_, compiled, assemblies) = CSharpTrees.Compile(Compilations, root, [CSharpTrees.Project(Path.Combine(root, "Tree.csproj"), [CSharpTrees.Library("net10.0", ["/nullable:enable", "/langversion:preview", "/unsafe", "/warnaserror:nullable", .. names])])]);
        var now = Assert.Single(compiled);
        var following = now with { Compilation = Following(now.Compilation!, cancellationToken) };

        Assert.True(fails == following.Compilation!.GetDiagnostics(cancellationToken).Any(said => said.DefaultSeverity == DiagnosticSeverity.Error), $"{kind}: {string.Join("; ", following.Compilation!.GetDiagnostics(cancellationToken).Where(said => said.DefaultSeverity == DiagnosticSeverity.Error))}");
        Assert.True(kind.Length > 0 && Extracts(following).SequenceEqual(Extracts(now), StringComparer.Ordinal), $"{kind}: the extracts differ:\n{string.Join('\n', Extracts(following))}\n{string.Join('\n', Extracts(now))}");

        foreach (var tree in following.Compilation.SyntaxTrees)
        {
            var other = now.Compilation!.SyntaxTrees.Single(one => one.FilePath == tree.FilePath);
            var (alone, asked, unfollowed) = (following.Compilation.GetSemanticModel(tree), following.Compilation.GetSemanticModel(tree), now.Compilation.GetSemanticModel(other));
            var (each, also) = (Names(tree), Names(other));
            Assert.Equal(each.Count, also.Count);

            foreach (var (name, same) in each.Zip(also))
            {
                var (said, told, unsaid) = (alone.GetSymbolInfo(name, cancellationToken), CSharpBinder.Named(asked, name), CSharpBinder.Named(unfollowed, same));

                Assert.Equal((said.Symbol, said.CandidateReason), (told.Symbol, told.CandidateReason));
                Assert.Equal(said.CandidateSymbols, told.CandidateSymbols, SymbolEqualityComparer.Default);
                Assert.Equal((IdOf(said.Symbol), said.CandidateReason), (IdOf(unsaid.Symbol), unsaid.CandidateReason));
                Assert.Equal(said.CandidateSymbols.Select(IdOf), unsaid.CandidateSymbols.Select(IdOf));
            }
        }

        return true;

        List<string> Extracts(CSharpCompiled build)
            => [.. CSharpBinder.Bind([build], root, [.. names], assemblies).Files.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => JsonSerializer.Serialize(file.Value, JsonStateFile.LineOptions))];

        List<SimpleNameSyntax> Names(SyntaxTree tree) => [.. tree.GetRoot(cancellationToken).DescendantNodes().OfType<SimpleNameSyntax>()];

        // A loop's variable over what is dynamic is of object where the compiler follows its values and of dynamic where it does
        // not: two names of one type, which no declaration of a repository is.
        static string? IdOf(ISymbol? symbol) => symbol is null or IDynamicTypeSymbol or INamedTypeSymbol { SpecialType: SpecialType.System_Object } ? symbol is null ? null : "object"
            : $"{symbol.Kind} {symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)} {symbol.ContainingSymbol?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}";
    }

    /// <summary><paramref name="compilation"/> with its sources parsed as its build has them: its compiler following each value for whether it may be null.</summary>
    private static CSharpCompilation Following(CSharpCompilation compilation, CancellationToken cancellationToken)
        => compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(compilation.SyntaxTrees.Select(tree =>
        {
            var options = (CSharpParseOptions)tree.Options;
            Assert.Equal("never", options.Features["run-nullable-analysis"]);
            return CSharpSyntaxTree.ParseText(tree.GetText(cancellationToken), options.WithFeatures([]), tree.FilePath, cancellationToken);
        }));

    private const string Usings = "using System;\nusing System.Collections;\nusing System.Collections.Generic;\nusing System.Linq;\nusing System.Runtime.CompilerServices;\nusing System.Threading;\nusing System.Threading.Tasks;\n\n";

    private const string Members = """
            private readonly Func<int, string?> _held = a => null;
            private Func<Func<int, string?>> Given => () => _held;
            private Func<int, string?>? Maybe { get; set; }
            private string? Name { get; set; }
            public static int Of(string? a) => a?.Length ?? 0;
            private static string? Kept(string? a) => a;
            private static T Made<T>(T a) => a;
            private static T Both<T>(T a, T b) => a ?? b;
            private static T Taken<T>(Func<T> a) => a();
            private static void Take(Func<string?, string?> a) => a(null);
            private static void Ambiguous(string? a) { }
            private static void Ambiguous(Bag? a) { }
            private static void Pay(Money a) { }
        """;

    /// <summary>The compiler this code is loaded beside.</summary>
    private static Version Compiler => typeof(CSharpCompilation).Assembly.GetName().Version!;

    /// <summary>What C# 14 alone reads, in a file of its own: the compiler of SDK 8, or of the first of 9, reads none of it.</summary>
    private const string Blocks = "static class Blocks\n{\n    extension(string value) { public int Many() => value.Length; public int Held => 1; public static string Made() => \"\"; }\n}\n";

    private const string Others = """
        class Based { public int Of(int a) => a; }

        class Private { private static void Hidden() { } }

        static class Extensions
        {
            public static T Kept<T>(this T value) => value;
            public static string? Kept(this string? value, int count) => value;
        }

        class Queried { public Queried Where(Func<string?, bool> a) => this; public Queried Select(Func<string?, string?> a) => this; }

        [CollectionBuilder(typeof(Bags), nameof(Bags.Of))]
        class Bag : IEnumerable<int>
        {
            public void Add(int a) { }
            public void Add(int a, string? b) { }
            public IEnumerator<int> GetEnumerator() => throw new NotSupportedException();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        static class Bags { public static Bag Of(ReadOnlySpan<int> items) => new(); }

        record Pair(string? First, int Second);

        class Waited
        {
            public Awaiter GetAwaiter() => new();
            public class Awaiter : INotifyCompletion { public bool IsCompleted => true; public string? GetResult() => null; public void OnCompleted(Action a) { } }
        }

        class Async
        {
            public Async GetAsyncEnumerator(CancellationToken token = default) => this;
            public string? Current => null;
            public ValueTask<bool> MoveNextAsync() => default;
        }

        class Walked { public Walked GetEnumerator() => this; public string? Current => null; public bool MoveNext() => false; }

        class Closed : IDisposable, IAsyncDisposable { public void Dispose() { } public ValueTask DisposeAsync() => default; }

        record Money(int Value)
        {
            public int Length => 1;
            public string? this[int at] => null;
            public static Money operator +(Money a, Money b) => a;
            public static Money operator ++(Money a) => a;
            public static Money operator &(Money a, Money b) => a;
            public static bool operator true(Money a) => true;
            public static bool operator false(Money a) => false;
            public static explicit operator int(Money a) => a.Value;
            public static implicit operator Money(int a) => new(a);
        }
        """;

    /// <summary>
    /// The compiler a bind asks follows no value for whether it may be null, whatever a build's command line says of it, and is
    /// told every other switch of that line as it stands.
    /// </summary>
    [Theory]
    [InlineData("/features:other")]
    [InlineData("/features:run-nullable-analysis=always")]
    [InlineData("/features:Run-Nullable-Analysis")]
    public void TheCompilerABindAsks_FollowsNoValueForNull_WhateverItsBuildSays(string more)
    {
        using var temp = new TempDirectory();
        var parsed = CSharpCompilations.Parse(["/nullable:enable", "/features:strict", more, "a.cs"], temp.Path);

        var options = CSharpCompilations.OptionsOf(parsed);

        Assert.Equal("never", options.Features["run-nullable-analysis"]);
        Assert.Equal("true", options.Features["strict"]);
        Assert.Equal(more == "/features:other" ? 3 : 2, options.Features.Count);
    }
}
