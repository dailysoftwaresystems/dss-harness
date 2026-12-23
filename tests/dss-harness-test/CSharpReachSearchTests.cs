using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>
/// The files a change has the compiler asked about again (<see cref="CSharpReach"/>) held to the compiler's own word: small projects made at random - types with their constructors, what they hold and require,
/// overloads told apart by constraints, functions, collections and extensions, and files that call them - one line of one file changed, and each other file bound before and after. One bound otherwise and not
/// asked is a miss, whatever C# rule brought it, so the next one is found by the machine and not by a reader.
/// </summary>
public sealed class CSharpReachSearchTests
{
    /// <summary>How many projects the row makes: 400, or as many as <c>REACH_SEARCH_PROJECTS</c> says, for a search run long.</summary>
    private static readonly int Projects = Told("REACH_SEARCH_PROJECTS") ?? 400;

    /// <summary>The seed of the first project, each after it the next one's: one of its own each run, or what <c>REACH_SEARCH_SEED</c> says, to make a project it printed again.</summary>
    private static readonly int? Seed = Told("REACH_SEARCH_SEED");

    private static readonly CSharpParseOptions Preview = new(LanguageVersion.Preview);

    private static readonly CSharpCompilationOptions Library = new(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true);

    private static readonly MetadataReference[] References = [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)];

    /// <summary>Of projects made at random, no file whose binding a change moved is left as it was.</summary>
    [Fact]
    public void AFileAChangeBindsOtherwise_IsAsked_WhateverTheProject()
    {
        var seed = Seed ?? Random.Shared.Next(1, 1_000_000_000);
        var moved = 0;
        var misses = new ConcurrentQueue<string>();

        Parallel.For(seed, seed + Projects, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken }, (at, loop) =>
        {
            var (miss, others) = Look(at);
            Interlocked.Add(ref moved, others);

            if (miss is not null)
            {
                misses.Enqueue(miss);
                loop.Stop();
            }
        });

        TestContext.Current.TestOutputHelper?.WriteLine($"seed {seed.ToString(CultureInfo.InvariantCulture)}, {Projects.ToString(CultureInfo.InvariantCulture)} projects, {moved.ToString(CultureInfo.InvariantCulture)} files bound otherwise");
        Assert.True(misses.IsEmpty, misses.TryPeek(out var first) ? first : null);

        // The search looks at something: a share of the changes binds another file otherwise.
        Assert.True(moved > Projects / 40, $"{moved} file(s) of {Projects} projects were bound otherwise: the search tells nothing, seed {seed}");
    }

    private static int? Told(string name) => int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.None, CultureInfo.InvariantCulture, out var told) ? told : null;

    /// <summary>What the project of <paramref name="seed"/> shows: its first file bound otherwise and not asked, said whole - null where none is -, and how many others its change bound otherwise.</summary>
    internal static (string? Miss, int Moved) Look(int seed)
    {
        var project = new Project(new Random(seed));
        var before = project.Texts();
        var path = project.Change();
        var after = project.Texts();

        if (before.GetValueOrDefault(path) == after.GetValueOrDefault(path))
        {
            return (null, 0);
        }

        var (otherwise, asked) = Judged(before, after, path, out var was, out var now);

        return asked is null || otherwise.Find(file => !asked.Contains(file)) is not { } missed ? (null, otherwise.Count)
            : (string.Join('\n', [
                $"'{missed}' is bound otherwise and is not asked, seed {seed.ToString(CultureInfo.InvariantCulture)}; it was: {string.Join(" | ", was[missed].Said.Except(now[missed].Said, StringComparer.Ordinal))}; it is: {string.Join(" | ", now[missed].Said.Except(was[missed].Said, StringComparer.Ordinal))}",
                $"{path} was: {before.GetValueOrDefault(path)}",
                $"{path} is: {after.GetValueOrDefault(path)}",
                .. after.Where(file => file.Key != path).Select(file => $"{file.Key}: {file.Value}")]), otherwise.Count);
    }

    /// <summary>How many files <see cref="Judged"/> was given beside those that moved, and how many of them were asked: what a search that asks every file would show.</summary>
    internal static (long Files, long Asked) Wide;

    /// <summary>
    /// The files the compiler binds otherwise once the file at <paramref name="path"/> is <paramref name="after"/>'s and not <paramref name="before"/>'s, that one apart, and those asked again for it: null where
    /// every one is, or where nothing is bound otherwise and none was looked for.
    /// </summary>
    private static (List<string> Otherwise, HashSet<string>? Asked) Judged(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after, string path, out Dictionary<string, Binding> was, out Dictionary<string, Binding> now)
    {
        var (one, two) = (Compiled(before), Compiled(after));
        var held = was = one.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(one, tree), StringComparer.Ordinal);
        now = two.SyntaxTrees.ToDictionary(tree => tree.FilePath, tree => Bound(two, tree), StringComparer.Ordinal);
        var otherwise = now.Where(file => file.Key != path && !file.Value.Said.SequenceEqual(held[file.Key].Said, StringComparer.Ordinal)).Select(file => file.Key).ToList();

        if (otherwise.Count == 0)
        {
            return (otherwise, null);
        }

        IReadOnlyList<CSharpReach.Seen> seen = [.. two.SyntaxTrees.Select(tree => new CSharpReach.Seen(tree.FilePath, Surface(tree)))];
        var paths = after.Keys.ToHashSet(StringComparer.Ordinal);
        var asked = new CSharpReach([new(path, was.GetValueOrDefault(path)?.Extract, Untold: false, [.. seen.Where(file => file.Path == path).Select(file => file.Surface)], after.ContainsKey(path) ? [Build] : [])])
            .Files([new CSharpCompiled("Made.csproj", "net10.0", two, [], [], null)], seen, paths, paths, file => held.GetValueOrDefault(file)?.Extract);
        Interlocked.Add(ref Wide.Files, paths.Count(file => file != path));
        Interlocked.Add(ref Wide.Asked, asked?.Count(file => file != path) ?? paths.Count(file => file != path));
        return (otherwise, asked);
    }

    /// <summary>
    /// What a type holds decides a call that writes no name of it, wherever the compiler asks that (<see cref="CSharpQuestions"/>): each way it does, by the case that showed it. The call takes another method, by
    /// the compiler's own word, in a file that is asked, and one that puts no such question is not.
    /// </summary>
    [Theory]
    [InlineData("a constructor, by a constraint on a type inferred",
        "public class One { public One() { } }", "public class One { public One(int size) { } }",
        "static class Makes { public static One Make() => null; } static class Takes { public static void Take<T>(T one) where T : new() { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("a member required, by the same",
        "public class One { }", "public class One { public required int Size { get; set; } }",
        "static class Makes { public static One Make() => null; } static class Takes { public static void Take<T>(T one) where T : new() { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("a member required of a type built on it, by the same",
        "public class One { }", "public class One { public required int Size { get; set; } }",
        "public class Two : One { } static class Makes { public static Two Make() => null; } static class Takes { public static void Take<T>(T one) where T : new() { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(Makes.Make());")]
    [InlineData("a member required of the base of a type written, by a constraint no parameter gives the type of",
        "public class One { }", "public class One { public required int Size { get; set; } }",
        "public class Two : One { } static class Takes { public static void Take(object one) { } public static void Take(int one) { } public static int Make<T>() where T : new() => 1; public static object Make<T>(int more = 0) => null; }",
        "Takes.Take(Takes.Make<Two>());")]
    [InlineData("a constructor, by a collection expression",
        "public class One : Two { public One(string name) { } }", "public class One : Two { public One(string name) { } public One() { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { public void Add(int one) { } System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Takes { public void Run(One one) { } } static class More { public static void Run(this Takes takes, Two two) { } }",
        "new Takes().Run([1, 2]);")]
    [InlineData("a constructor, by arguments listed for a collection",
        "public class One : Two { public One(string name) { } }", "public class One : Two { public One(string name) { } public One() { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { public void Add(int one) { } System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Takes { public void Run(params One one) { } } static class More { public static void Run(this Takes takes, int one, int two) { } }",
        "new Takes().Run(1, 2);", true)]
    [InlineData("what a collection is added to by, by the same",
        "public class One : Two { }", "public class One : Two { public void Add(int one) { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Takes { public void Run(params One one) { } } static class More { public static void Run(this Takes takes, int one, int two) { } }",
        "new Takes().Run(1, 2);", true)]
    [InlineData("what a collection is added to by, by arguments listed for a constructor no name is written of",
        "public class One : Two { }", "public class One : Two { public void Add(int one) { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Made { public Made(params One one) { } public Made(long one) { } } static class Takes { public static Made Held; }",
        "Takes.Held = new(1);", true)]
    [InlineData("what an extension adds to a collection by, by the same",
        "public static class One { public static void Add(this Two two, int one) { } }", "public static class One { }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Made { public Made(params Two one) { } public Made(long one) { } } static class Takes { public static Made Held; }",
        "Takes.Held = new(1);", true)]
    [InlineData("what an extension adds to a collection by, gone with its class",
        "public static class One { public static void Add(this Two two, int one) { } }", "",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Made { public Made(params Two one) { } public Made(long one) { } } static class Takes { public static Made Held; }",
        "Takes.Held = new(1);", true)]
    [InlineData("what an extension's block adds to a collection by, by the same",
        "public static class One { extension(Two two) { public void Add(int one) { } } }", "public static class One { extension(Two two) { } }",
        "public class Two : System.Collections.Generic.IEnumerable<int> { System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null; } class Made { public Made(params Two one) { } public Made(long one) { } } static class Takes { public static Made Held; }",
        "Takes.Held = new(1);", true)]
    [InlineData("a constructor, by an interpolated string a function gives",
        "[System.Runtime.CompilerServices.InterpolatedStringHandler] public class One { public One(int size, int holes, string more) { } public void AppendLiteral(string one) { } }",
        "[System.Runtime.CompilerServices.InterpolatedStringHandler] public class One { public One(int size, int holes) { } public void AppendLiteral(string one) { } }",
        "static class Takes { public static void Take(System.Func<One> one) { } public static void Take<T>(T one, int more = 0) { } }",
        "Takes.Take(() => $\"one\");")]
    [InlineData("a constructor, by a query's clause",
        "public class One : Two { public One() { } public One(string one) { } }", "public class One : Two { public One() { } public One(int one) { } }",
        "public class Two { public Two() { } public Two(int one) { } } class Bag { public Two Select(System.Func<int, Two> each) => null; public One Select(System.Func<int, One> each) => null; } static class Makes { public static Bag Make() => null; }",
        "_ = from one in Makes.Make() select new(1);")]
    [InlineData("a type come nearer than the one an extension's receiver was",
        "", "namespace App { public class Stream { } }",
        "public static class Other { public static int Twice(this object one) => 2; } namespace App { static class Near { extension(System.IO.Stream one) { public int Unread() => 1; } } } namespace App { using System.IO; static class Extending { extension(Stream one) { public int Twice() => 1; } } }",
        "_ = System.IO.File.OpenRead(\"one\").Twice();")]
    public void ACallDecidedByWhatATypeHolds_IsAskedAgain(string by, string before, string after, string rest, string call, bool wrong = false)
    {
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Rest.cs"] = rest,
            ["Uses.cs"] = $"namespace App {{ class Uses {{ void Go() {{ {call} }} }} }}",
            ["Others.cs"] = "class Others { object Go() => new Others(); }",
        };

        // The compiler refuses a list of arguments for a type no collection is made of where it is declared, and binds the calls of it all the same: so a tree between two edits stands.
        Assert.All(wrong ? [] : new[] { before, after }, moved => Assert.Empty(Compiled(Texts(moved)).GetDiagnostics(TestContext.Current.CancellationToken).Where(each => each.Severity == DiagnosticSeverity.Error)));

        var (otherwise, asked) = Judged(Texts(before), Texts(after), "Moved.cs", out _, out _);

        Assert.True(otherwise.Contains("Uses.cs", StringComparer.Ordinal), $"the compiler takes the same method: {by}");
        Assert.NotNull(asked);
        Assert.True(asked.Contains("Uses.cs"), $"the file is not asked: {by}");
        Assert.DoesNotContain("Others.cs", asked);
    }

    /// <summary>
    /// What a method no other file can call asks of a type is put by its own file alone: a private one of a type written in one part, and a function in code. A file that calls another of the name, and hands on a value
    /// of the type that moved, is asked where the method may be called there: where its type is written in parts.
    /// </summary>
    [Theory]
    [InlineData("class Uses", "private static", false)]
    [InlineData("partial class Uses", "private static", true)]
    [InlineData("class Uses", "internal static", true)]
    public void AQuestionOfAMethodNoOtherFileCalls_IsPutByItsFileAlone(string type, string method, bool others)
    {
        SortedDictionary<string, string> Texts(string moved) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = moved,
            ["Makes.cs"] = "static class Makes { public static One Make() => null; }",
            ["Uses.cs"] = $"{type} {{ void Go() {{ Take(Makes.Make()); }} {method} void Take<T>(T one) where T : new() {{ }} {method} void Take<T>(T one, int more = 0) {{ }} }}",
            ["Others.cs"] = "class Others { static void Take(object one) { } void Go() { Take(Makes.Make()); } }",
        };

        var (otherwise, asked) = Judged(Texts("public class One { public One() { } }"), Texts("public class One { public One(int size) { } }"), "Moved.cs", out _, out _);

        Assert.Equal(["Uses.cs"], otherwise);
        Assert.NotNull(asked);
        Assert.Contains("Uses.cs", asked);
        Assert.Equal(others, asked.Contains("Others.cs"));
    }

    /// <summary>
    /// A member of a static class that moved has the files that list arguments for a <c>params</c> collection asked where C# may take it for an extension's as it makes one, and by no other name a collection is made by.
    /// </summary>
    [Theory]
    [InlineData("Add", true)]
    [InlineData("GetEnumerator", true)]
    [InlineData("Create", false)]
    [InlineData("Count", false)]
    public void AMemberOfAStaticClass_IsTakenForAnExtensionsByTheNamesOneIsLookedUpBy(string name, bool lists)
    {
        SortedDictionary<string, string> Texts(string of) => new(StringComparer.Ordinal)
        {
            ["Moved.cs"] = $"static class One {{ public static int {name}({of} one) => 1; }}",
            ["Rest.cs"] = "public class Two : System.Collections.Generic.List<int> { } static class Listed { public static void Take(params Two one) { } }",
            ["Uses.cs"] = $"class Uses {{ int Go() => One.{name}(1); }}",
            ["Lists.cs"] = "class Lists { void Go() { Listed.Take(1); } }",
        };

        var (otherwise, asked) = Judged(Texts("int"), Texts("long"), "Moved.cs", out _, out _);

        Assert.Equal(["Uses.cs"], otherwise);
        Assert.NotNull(asked);
        Assert.Equal(lists, asked.Contains("Lists.cs"));
    }

    /// <summary>
    /// A library's method puts a question where code of the build may call it: one any may, and one internal to a library that lets the build see its own. No private one does, nor one of a private type; and one no parameter
    /// gives the type of asks it of a type written.
    /// </summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Made\")] ", true)]
    [InlineData("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Another\")] ", false)]
    public void AQuestionOfALibrarysMethod_IsPutWhereTheBuildMayCallIt(string seen, bool ours)
    {
        using var written = new MemoryStream();
        Assert.Empty(CSharpCompilation.Create("Library", [CSharpSyntaxTree.ParseText($$"""
            {{seen}}public class Open
            {
                public static void Any<T>(T one) where T : new() { }
                public static void Written<T>() where T : new() { }
                public static void Unasked<T>(T one) where T : struct { }
                protected static void Built<T>(System.Collections.Generic.List<T> one) where T : new() { }
                internal static void Ours<T>(T one) where T : new() { }
                private static void Hidden<T>(T one) where T : new() { }
                private class Within { public static void Deep<T>(T one) where T : new() { } }
            }
            class Closed { public static void Far<T>(T one) where T : new() { } public class Under<T> where T : new() { } }
            """, Preview, cancellationToken: TestContext.Current.CancellationToken)], References, Library).Emit(written, cancellationToken: TestContext.Current.CancellationToken).Diagnostics.Where(each => each.Severity == DiagnosticSeverity.Error));
        var library = MetadataReference.CreateFromImage(written.ToArray());

        // The runtime's own library puts some beside these.
        var named = CSharpLibraryQuestions.Of([Compiled(new Dictionary<string, string>()).AddReferences(library)]);
        var put = new[] { "Any", "Written", "Unasked", "Built", "Ours", "Hidden", "Deep", "Far", "Under" }.Where(named.ContainsKey).Select(name => (name, named[name]));

        Assert.Equal(
            [("Any", CSharpQuestions.New), ("Written", CSharpQuestions.NewOfWritten), ("Built", CSharpQuestions.New), .. ours ? new[] { ("Ours", CSharpQuestions.New), ("Far", CSharpQuestions.New), ("Under", CSharpQuestions.NewOfWritten) } : []],
            put);
    }

    /// <summary>Each question has what answers it, so none of the table is put and never answered.</summary>
    [Fact]
    public void EachQuestion_IsAnsweredByAKindOfDeclaration()
        => Assert.Equal(
            Enum.GetValues<CSharpQuestions>().Aggregate((all, one) => all | one),
            ExtractSurfaceKinds.All.SelectMany(kind => new[] { CSharpSurface.Constructor, "Add", "One" }.Select(name => CSharpQuestionsAsked.AnsweredBy(kind, name))).Aggregate((all, one) => all | one));

    private const string Build = "Made.csproj|net10.0";

    private static CSharpSurface Surface(SyntaxTree tree) => new((CompilationUnitSyntax)tree.GetRoot());

    private static CSharpCompilation Compiled(IReadOnlyDictionary<string, string> texts)
        => CSharpCompilation.Create("Made", texts.Select(file => CSharpSyntaxTree.ParseText(file.Value, Preview, file.Key)), References, Library);

    /// <summary>What <paramref name="tree"/> is bound to: each name, call and making of it, and the extract a graph holds of that - what each is bound to, and that one is bound to nothing.</summary>
    private static Binding Bound(CSharpCompilation compilation, SyntaxTree tree)
    {
        var model = compilation.GetSemanticModel(tree);
        var said = new List<string>();
        var targets = new HashSet<string>(StringComparer.Ordinal);
        var unbound = false;

        foreach (var node in tree.GetRoot().DescendantNodes().Where(node => node is SimpleNameSyntax { IsVar: false } or InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or QueryClauseSyntax or SelectClauseSyntax))
        {
            var symbol = node is QueryClauseSyntax clause ? model.GetQueryClauseInfo(clause).OperationInfo.Symbol : model.GetSymbolInfo(node).Symbol;

            if (symbol is null)
            {
                // A first clause asks nothing of its own.
                unbound |= node is not (QueryClauseSyntax or SelectClauseSyntax);
                said.Add($"{node.SpanStart} none");
                continue;
            }

            // A local and a parameter are the file's own.
            if (symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol or INamespaceSymbol or ITypeParameterSymbol)
            {
                continue;
            }

            var meant = symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced : symbol;
            var own = meant.OriginalDefinition.DeclaringSyntaxReferences;
            said.Add($"{node.SpanStart} {(own.Length > 0 ? meant.OriginalDefinition : meant).ToDisplayString()}");
            targets.UnionWith((own.Length > 0 ? own : meant is IMethodSymbol { ContainingType: { } made } ? made.OriginalDefinition.DeclaringSyntaxReferences : []).Select(at => IdOf(at.GetSyntax())));
        }

        var surface = Surface(tree);
        return new(said, new FileExtract([.. surface.Declarations.Select(one => one.At).Distinct().Select(at => new ExtractNode($"{tree.FilePath}@{at}", CodeNodeKinds.Member, "one", "one", 1, 1, "one") { At = at })])
        {
            Surface = new ExtractSurface([Build], surface.Rows),
            References = [.. targets.Select(target => new ExtractReference("here", CodeEdgeKinds.Uses, "one", 1) { Targets = [target] })],
            Dynamic = unbound ? [new ExtractDynamic(1, "bound to nothing", CodeGraphResolverMarks.Unbound)] : [],
        });

        // Where the row of the declaration begins: its own, a type's where its constructor is written with it or not at all.
        static string IdOf(SyntaxNode declared)
        {
            var at = declared is VariableDeclaratorSyntax or ParameterSyntax { Parent.Parent: RecordDeclarationSyntax } ? declared : declared.FirstAncestorOrSelf<MemberDeclarationSyntax>() ?? declared;
            return $"{declared.SyntaxTree.FilePath}@{at.SpanStart}";
        }
    }

    private sealed record Binding(IReadOnlyList<string> Said, FileExtract Extract);

    /// <summary>One file: what begins it, the lines a change adds, takes out or writes again, and what makes one.</summary>
    private sealed class Source(string head, string tail, Func<string> line)
    {
        public string Head { get; set; } = head;

        public List<string> Lines { get; } = [];

        public Func<string> Line => line;

        public string Text => $"{Head} {string.Join(" ", Lines)} {tail}";

        public Source With(int lines)
        {
            for (var at = 0; at < lines; at++)
            {
                Add(Line());
            }

            return this;
        }

        public void Add(string made)
        {
            if (!Lines.Contains(made, StringComparer.Ordinal))
            {
                Lines.Add(made);
            }
        }
    }

    /// <summary>A project made at random.</summary>
    private sealed class Project
    {
        private const string Loops = "System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() => null; System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null;";

        private static readonly string[] Types = ["A", "B", "C", "D"];

        private readonly Random _random;
        private readonly bool _meeting;
        private readonly SortedDictionary<string, Source> _files = new(StringComparer.Ordinal);

        public Project(Random random)
        {
            _random = random;

            if (random.Next(2) == 0)
            {
                _meeting = true;
                Meeting();
                return;
            }

            // One of few declarations leaves a file asked by what the change is met by alone, and not by another word it writes too.
            var few = random.Next(2) == 0;

            for (var at = 0; at < Types.Length; at++)
            {
                var (type, before) = (Types[at], Types[..at]);
                _files[$"{type}.cs"] = new Source(Head(type, before), "}", () => Member(type)).With(random.Next(1, few ? 3 : 5));
            }

            _files["H.cs"] = new Source("[System.Runtime.CompilerServices.InterpolatedStringHandler] public class H { public void AppendLiteral(string one) { } public void AppendFormatted(int one) { }", "}", () => $"public H(int one, int two{Of("", ", int more = 0", ", string on")}) {{ }}").With(1);
            _files["Global.cs"] = new Source($"global using G = {Of(Types)};", "class Unnamed { }", () => string.Empty);
            _files["Near.cs"] = new Source($"namespace N {{ public class {Of(Types)} {{ public int P; }} }}", "class Unseen { }", () => string.Empty);
            _files["Nearby.cs"] = new Source("namespace N { public static class Nearby {", "} }", Extending).With(few ? 0 : 2);
            _files["Makes.cs"] = new Source("public static class Makes {", "}", Making).With(few ? 2 : 5);
            _files["Takes.cs"] = new Source("public partial class Takes {", "}", Taking).With(few ? 2 : 5);
            _files["Part.cs"] = new Source($"public partial class Part : {Of(Types)} {{", "}", () => $"public Part(byte one, {Any()} two) {{ }}").With(1);
            _files["More.cs"] = new Source("public static class More {", "}", Extending).With(few ? random.Next(2) : 3);

            _files["Hands.cs"] = new Source("public partial class Part {", "}", () => $"public Part({Any()} on) : {Of("base", "base", "this")}({Given(0)}) {{ }}").With(1);

            for (var at = 0; at < 4; at++)
            {
                _files[$"Uses{at.ToString(CultureInfo.InvariantCulture)}.cs"] = new Source($"{(at == 0 ? "namespace N; " : "")}class Uses{at.ToString(CultureInfo.InvariantCulture)} {{ async System.Threading.Tasks.Task<object> Go() {{", $"return null; }} private static object Own<T>(T one) {Constraint()} => null; private static object Own({Of("object", "int", "params int[]")} one) => null; }}", Using).With(few ? 1 : random.Next(1, 3));
            }
        }

        public SortedDictionary<string, string> Texts() => new(_files.ToDictionary(file => file.Key, file => file.Value.Text), StringComparer.Ordinal);

        /// <summary>
        /// A project where what the change moves, a constructor or a member of <c>A</c> or a type of its name come nearer, meets a call that writes no name of it, and little else asks the calling file: what the compiler
        /// asks there of a type decides which of a few is taken.
        /// </summary>
        private void Meeting()
        {
            var loops = _random.Next(3) > 0;
            var on = _random.Next(3) > 0;
            _files["A.cs"] = new Source(_random.Next(4) == 0
                ? "[System.Runtime.CompilerServices.InterpolatedStringHandler] public class A { public void AppendLiteral(string one) { } public void AppendFormatted(int one) { }"
                : on ? "public class A : B {" : $"public {Of("class", "struct")} A {(loops ? ": System.Collections.Generic.IEnumerable<int>" : "")} {{ {(loops ? Loops : "")}", "}", Moving).With(_random.Next(0, 3));
            _files["Builds.cs"] = new Source("public static class Builds {", "}", () => $"public static B Make(System.ReadOnlySpan<{Of("int", "string")}> one) => null;").With(1);
            _files["B.cs"] = new Source($"{Of("", "", "[System.Runtime.CompilerServices.CollectionBuilder(typeof(Builds), \"Make\")] ")}public class B {(loops ? ": System.Collections.Generic.IEnumerable<int>" : "")} {{ {(loops ? Loops : "")} public B() {{ }} public B(int one) {{ }}", "}", () => $"public void Add({Of("int", "string")} one) {{ }}").With(_random.Next(0, 2));
            _files["C.cs"] = new Source(on && _random.Next(2) == 0 ? "public class C : A {" : "public class C {", "}", () => Of("public C(params A one) { }", "public C(long one) { }", "public C(object one) { }", "public C() { }")).With(_random.Next(0, 3));
            _files["Makes.cs"] = new Source("public class Bag { public B Select(System.Func<int, B> each) => null; public A Select(System.Func<int, A> each) => default; } public static class Makes { public static A Make0() => default; public static B Make1() => default; public static C Make2() => default; public static Bag Bag; public static C Held;", "}", () => string.Empty);
            _files["Takes.cs"] = new Source("public class Takes { public static int Made<T>() where T : new() => 1; public static object Made<T>(int more = 0) => null; public static Takes On;", "}", () => $"public {Of("static ", "")}{Of("int", "object")} Take{Asking()}").With(_random.Next(1, 4));
            _files["More.cs"] = new Source("public static class More { public static object Go(this object on, int more = 0) => null;", "}", () => $"public static object Take(this Takes on, {Of("B one", "object one", "int one, int two", "int one", "System.Func<B> one", "System.Func<object> one")}) => null;").With(_random.Next(0, 3));
            _files["Adds.cs"] = new Source("public static class Adds {", "}", () => Of($"public static void Add(this {Of("A", "B", "B")} on, {Of("int", "string")} one) {{ }}", $"extension({Of("A", "B", "B")} on) {{ public void Add({Of("int", "string")} one) {{ }} }}")).With(_random.Next(0, 2));
            _files["Near.cs"] = new Source(string.Empty, "class Unseen { }", () => string.Empty);
            _files["Nearby.cs"] = new Source("using System; namespace N { public static class Nearby {", "} }", () => Of($"extension({Of("A", "OperatingSystem", "OperatingSystem")} on) {{ public int Go() => 1; }}", $"public static int Go(this {Of("A", "OperatingSystem")} on) => 1;", $"extension(System.Collections.Generic.List<{Of("A", "B")}> on) {{ public int Go() => 1; }}")).With(1);

            for (var at = 0; at < 2; at++)
            {
                _files[$"Uses{at.ToString(CultureInfo.InvariantCulture)}.cs"] = new Source($"{(at == 0 ? "namespace N; " : "")}class Uses{at.ToString(CultureInfo.InvariantCulture)} {{ void Go() {{", "} }", () => _random.Next(6) switch
                {
                    0 => $"{Of("Makes.Make0()", "Makes.Make1()", "System.Environment.OSVersion", "System.Environment.OSVersion")}.Go();",
                    1 => $"_ = from one in Makes.Bag select {Of("new(1)", "new(\"\")", "new()", "$\"one\"", "[1]")};",
                    2 => $"Makes.Held = new({Of("1", "", "\"\"")});",
                    3 => $"Takes.On.Take(Takes.Made<{Of("B", "C")}>());",
                    _ => $"{Of("Takes", "Takes.On")}.Take({Of("[1, 2]", "[1]", "[]", "[\"\"]", "Makes.Make0()", "Makes.Make0()", "Makes.Make2()", "() => new()", "() => new(1)", "() => new(\"\")", "() => $\"one\"", "() => [1]", "1", "1, 2", "\"\"")});",
                }).With(1);
            }

            string Moving() => Of("public A() { }", "public A() { }", "public A(int one) { }", "public A(string one) { }", "public A(int one, int two) { }", "public A(int one, int two, string on) { }", "public required int R { get; set; }", $"public void Add({Of("int", "string")} one) {{ }}", "private string _held;", "private string _held;", "private int _kept;");

            string Asking() => Of("(A one) => default;", "(B one) => default;", "(params A one) => default;", "(params B one) => default;", "(System.Func<A> one) => default;", "(System.Func<B> one) => default;", "(object one) => default;", "(int one) => default;",
                "<T>(T one) where T : new() => default;", $"<T>(T one) where T : {Of("unmanaged", "class", "struct")} => default;", "<T>(T one, int more = 0) => default;", "<T>(System.Func<T> one, int more = 0) => default;");
        }

        /// <summary>Changes one line of one file no call is in, or its head, or whether it is there; answers its path.</summary>
        public string Change()
        {
            var path = _meeting ? Of("A.cs", "A.cs", "A.cs", "A.cs", "Adds.cs", "Builds.cs", "Near.cs") : Of(_random.Next(4) > 0 ? [.. Types.Select(type => $"{type}.cs"), "H.cs"] : ["Makes.cs", "Takes.cs", "More.cs", "Global.cs", "Near.cs", "Nearby.cs"]);
            var file = _files[path];

            if (path == "Global.cs")
            {
                file.Head = $"global using G = {Of(Types)};";
            }
            else if (path == "Near.cs")
            {
                file.Head = file.Head.Length > 0 && _random.Next(2) == 0 ? string.Empty : $"namespace N {{ public class {(_meeting && _random.Next(2) == 0 ? "OperatingSystem" : Of(Types))} {{ public int P; }} }}";
            }
            else if (path == "Adds.cs" && _random.Next(4) == 0)
            {
                file.Head = "public static class Gone {";
            }
            else if (_meeting && path == "A.cs" && _random.Next(6) == 0)
            {
                // The same type as another kind: a structure that is built on another is refused, and bound all the same.
                file.Head = file.Head.Contains("class A", StringComparison.Ordinal) ? file.Head.Replace("class A", "struct A", StringComparison.Ordinal) : file.Head.Replace("struct A", "class A", StringComparison.Ordinal);
            }
            else if (Types.Contains(path[..^3], StringComparer.Ordinal) && !_meeting && _random.Next(12) == 0)
            {
                // A type gone, or one of its name built otherwise.
                file.Head = _random.Next(3) == 0 ? "public class Gone {" : Head(path[..1], Types[..Array.IndexOf(Types, path[..1])]);
            }
            else if (file.Lines.Count > 0 && _random.Next(3) > 0)
            {
                var at = _random.Next(file.Lines.Count);

                if (_random.Next(3) == 0)
                {
                    file.Lines.RemoveAt(at);
                }
                else
                {
                    file.Lines[at] = file.Line();
                }
            }
            else
            {
                file.Add(file.Line());
            }

            return path;
        }

        private string Of(params string[] those) => those[_random.Next(those.Length)];

        private string Type() => _random.Next(25) == 0 ? "H" : Of("A", "B", "C", "D", "A", "B", "C", "D", "G");

        /// <summary>What a member may be of.</summary>
        private string Any() => _random.Next(3) == 0 ? Of("int", "string", "object", "long") : _random.Next(5) == 0 ? $"{Of("System.Collections.Generic.List<", "System.Func<", "System.Func<int, ")}{Type()}>" : Type();

        private string Head(string type, string[] before)
        {
            var kind = Of("class", "class", "class", "struct", "struct", "record", "record struct");
            var list = _random.Next(3) == 0;
            var on = kind == "class" && before.Length > 0 && _random.Next(2) == 0 ? Of(before) : null;
            string[] bases = [.. new[] { on, list ? "System.Collections.Generic.IEnumerable<int>" : null }.OfType<string>()];
            return $"public {kind} {type} {(bases.Length > 0 ? ": " + string.Join(", ", bases) : "")} {{ {(list ? Loops : "")}";
        }

        private string Member(string type) => _random.Next(32) switch
        {
            0 or 1 => $"public {type}() {{ }}",
            2 or 3 => $"public {type}(int one) {{ }}",
            4 or 5 => $"public {type}(string one) {{ }}",
            6 => $"public {type}(out {Type()} one) {{ one = default; }}",
            7 => $"public {type}({Of("System.Action<", "System.Func<")}{Type()}> one) {{ }}",
            8 => $"public {type}(params {Type()} one) {{ }}",
            9 or 10 => $"public new {Any()} P {{ get; set; }}",
            11 => $"public {Any()} Q {{ get; set; }}",
            12 => $"public required {Of("int", "string")} {Of("Q", "R")} {{ get; set; }}",
            13 => $"private {Any()} _held;",
            14 => $"public void Add({Of("int", "string", "object")} one) {{ }}",
            15 => $"public {Any()} Select(System.Func<int, {Type()}> each) => default;",
            16 => $"public {Any()} Select(System.Func<int, {Any()}> each, int more = 0) => default;",
            17 => $"public {Any()} Run({Parameter()} one) => default;",
            18 => $"public int this[{Any()} at] => 0;",
            20 => $"public void Deconstruct(out {Any()} one, out {Any()} two) => throw null;",
            21 => $"public System.Collections.Generic.List<{Type()}>.Enumerator GetEnumerator() => default;",
            22 => $"public System.Runtime.CompilerServices.TaskAwaiter<{Type()}> GetAwaiter() => default;",
            23 => "public void Dispose() { }",
            24 => $"public static {Type()} operator +({type} one, {Any()} two) => default;",
            25 => $"public {Any()} Where(System.Func<{Any()}, bool> each) => default;",
            26 => $"public {Any()} Go({Any()} one{Rest()}) => default;",
            27 => $"public static {Any()} Take({Parameter()} one) => default;",
            28 => $"private {type}({Of("int", "string", "")}{Of(" one", " two")}) {{ }}".Replace("( one)", "()", StringComparison.Ordinal).Replace("( two)", "()", StringComparison.Ordinal),
            29 => $"public {type}(in {Any()} one, int two = 0) {{ }}",
            30 => $"public event System.Action<{Type()}> Heard;",
            31 => $"public class Inner {{ public {Any()} P {{ get; set; }} }}",
            _ => _random.Next(4) == 0 ? $"public static implicit operator int({type} one) => 0;" : $"public {Any()} Held;",
        };

        private string Making()
        {
            var at = _random.Next(3).ToString(CultureInfo.InvariantCulture);
            return _random.Next(6) switch
            {
                0 or 1 => $"public static {Type()} Make{at}() => default;",
                2 => $"public static {Any()} Value{at};",
                3 => $"public static void Out{at}(out {Type()} one) => one = default;",
                4 => $"public static System.Func<{Type()}> Func{at};",
                _ => $"public static Takes Takes{at};",
            };
        }

        /// <summary>What a method may be given.</summary>
        private string Parameter() => _random.Next(9) switch
        {
            0 or 1 => $"System.Func<{Type()}>",
            2 => $"System.Func<int, {Type()}>",
            3 => $"System.Action<{Type()}>",
            4 => $"params {Type()}",
            5 => "H",
            6 => Of("object", "string", "int"),
            _ => Any(),
        };

        private string Rest() => Of("", "", ", int more = 0", ", string more = null", ", params int[] more");

        private string Taking()
            => _random.Next(3) == 0
                ? $"public static {Any()} {Of("Take", "Run")}<T>({Of("T", "T", "System.Func<T>", "System.Collections.Generic.List<T>")} one{Rest()}) {Constraint()} => default;"
                : Parameter() is var given && given.StartsWith("params", StringComparison.Ordinal) ? $"public static {Any()} {Of("Take", "Run")}({given} one) => default;"
                : $"public {Of("static ", "static ", "")}{Any()} {Of("Take", "Run")}({given} one{Rest()}) => default;";

        private string Constraint() => Of("", "where T : new()", "where T : new()", "where T : unmanaged", "where T : unmanaged", "where T : class", "where T : struct", "where T : notnull");

        private string Extending() => _random.Next(5) switch
        {
            0 => $"public static {Any()} {Of("Take", "Run", "Go")}(this {Of("Takes", "object", Type())} on, {Any()} one) => default;",
            1 => $"public static {Any()} {Of("Take", "Run", "Go")}<T>(this T on, int one = 0) {Constraint()} => default;",
            3 => $"public static {Any()} {Of("Select", "Where", "GetEnumerator", "GetAwaiter", "Add", "Deconstruct")}<T>(this T on{Of("", $", {Any()} one", $", System.Func<int, {Any()}> each", $", out {Any()} one, out {Any()} two")}) {Constraint()} => throw null;",
            2 => $"extension({Of("Takes", "object", Type())} on) {{ public {Any()} {Of("Take", "Run", "Go")}({Any()} one) => default; }}",
            _ => $"extension<T>(T on) {Constraint()} {{ public {Any()} {Of("Take", "Run", "Go")}(int one = 0) => default; }}",
        };

        private string Value()
        {
            var at = _random.Next(3).ToString(CultureInfo.InvariantCulture);
            return Of($"Makes.Make{at}()", $"Makes.Make{at}()", $"Makes.Value{at}", $"Makes.Func{at}()", $"Makes.Make{at}().P", $"Makes.Value{at}.Held");
        }

        private string Given(int deep) => _random.Next(deep > 0 ? 14 : 8) switch
        {
            0 or 1 => Value(),
            2 => Of("new()", "new(1)", "new(\"\")", "new(1) { P = 1 }"),
            3 => Of("new() { P = 1 }", "new() { P = \"\" }", "new() { Q = 1 }", "new() { P = new() }"),
            4 => Of("[1, 2]", "[]", "[\"\"]"),
            5 => Of("1", "\"\"", "default"),
            6 => "$\"{1}\"",
            7 => $"Takes.{Of("Take", "Run")}({Value()})",
            8 or 9 => $"() => {Given(deep - 1)}",
            10 => $"one => {Given(deep - 1)}",
            11 => $"(int one) => {Given(deep - 1)}",
            12 => Of("one => one.P", "one => Takes.Take(one)", "one => one.Go()", "one => one with { }", "one => one with { P = new() }", "one => one[1]", "one => one + 1", "Takes.Take", "Makes.Make0", $"(true ? {Given(0)} : {Given(0)})", $"(1 switch {{ 1 => {Given(0)}, _ => {Given(0)} }})", $"({Given(0)}, {Given(0)})", "one => { foreach (var each in one) return each; return default; }", "one => { var (left, right) = one; return left; }", "async one => await one", "one => { using (one) return 1; }"),
            _ => $"delegate {{ return {Given(0)}; }}",
        };

        private string Using() => _random.Next(20) switch
        {
            0 or 1 or 2 => $"Takes.{Of("Take", "Run")}({Given(2)});",
            3 => $"new Takes().{Of("Take", "Run")}({Given(2)});",
            4 => $"{Value()}.{Of("Take", "Run", "Go")}({Of("", "1", Given(1))});",
            5 => $"{{ Makes.Out{_random.Next(3).ToString(CultureInfo.InvariantCulture)}(out var given); Takes.{Of("Take", "Run")}(given); }}",
            6 => $"_ = from one in {Value()} select {Given(1)};",
            8 => $"foreach (var each in {Value()}) Takes.Take(each);",
            9 => $"{{ var (left, right) = {Value()}; Takes.Take(left); }}",
            10 => $"Takes.Run(await {Value()});",
            11 => $"{{ using var held = {Value()}; }}",
            12 => $"Takes.Take({Value()} + {Of(Value(), "1")});",
            13 => $"_ = from one in {Value()} where one != null select {Given(1)};",
            14 => $"{Type()} said{_random.Next(1000).ToString(CultureInfo.InvariantCulture)} = {Given(1)};",
            15 => $"_ = {Value()} is {{ P: 1 }} or (_, 1) or [1, ..];",
            16 => $"Own({Given(1)});",
            18 => $"Makes.Value{_random.Next(3).ToString(CultureInfo.InvariantCulture)} = {Given(0)};",
            17 => $"{{ static object Near<T>(T one) {Constraint()} => null; Takes.Run(Near({Value()})); }}",
            7 => $"{{ var held = {Value()}; {Of("held.Go()", "Takes.Take(held)", "held.Run(1)")}; }}",
            _ => $"Takes.{Of("Take", "Run")}({Of("1, 2", "1", "\"\", 1")});",
        };
    }
}
