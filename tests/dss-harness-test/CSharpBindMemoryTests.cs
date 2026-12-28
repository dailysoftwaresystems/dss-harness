using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>What a bind of C# by its compiler (<see cref="CSharpBinder"/>) holds of the code it binds while it binds a tree.</summary>
/// <remarks>Measured alone (<see cref="MemoryMeasured"/>): the heap a bind is held to is the process's.</remarks>
[Collection(MemoryMeasured.Name)]
public sealed class CSharpBindMemoryTests
{
    /// <summary>
    /// A bind of a tree of many files holds what the compiler bound of one file at a time, for each file it binds at once: each file's semantic model - which
    /// keeps the bound code, the nullable analysis and the operations of each member it binds for as long as it lives - let go
    /// as the file's reading and its binding end (<see cref="CSharpReadSites.LetGo"/>), and what its type's constructors give,
    /// which outlives the binding, read with a model of that walk's own - so each file more of a tree adds to the most the bind
    /// holds a small part of what a model kept for it holds, never all of it: a model held for each file until the bind ended held the bound code
    /// of a whole repository at once, many times its source. Two sizes tell it: what a bind holds whatever the tree - the few
    /// files bound as it is at its most, the compiler's own caches, what the collector leaves for its next turn - is in both. Red where a file's model is kept past its reading or its binding, where a copy of its text is, where a function local to a lambda is,
    /// or the constructors' values are read off the binding's own.
    /// </summary>
    [Fact]
    public void ABindOfManyFiles_HoldsWhatTheCompilerBoundOfOneFileAtATime()
    {
        var (few, many) = (Measured(40), Measured(80));

        // Held a file at a time, each file more holds what the bind keeps of it alone - a small part of what its model holds;
        // held for each file, it holds that and more.
        Assert.True(
            (many.Most - few.Most) * 20 <= many.Whole - few.Whole,
            $"a bind of 40 files of {few.Syntax:N0} nodes and tokens held {few.Most:N0} bytes at its most, one of 80 of {many.Syntax:N0} held {many.Most:N0}: the 40 more add more than a twentieth of the {many.Whole - few.Whole:N0} that one model kept for each of them holds: {many.Where}");
    }

    /// <summary>
    /// The compiler binds the code of each file once a bind: a file's reading and its binding ask one model, and the pass before
    /// them, over what each file declares, asks none of its code (<see cref="CSharpExtractor.Heads"/>). Told by the bytes made,
    /// which are the same whatever else the machine does: what a bind makes for each file more, beside what one model asked of
    /// every expression of that file makes - a third more, for what the graph says of it. Red where the reading and the binding
    /// of a file each have the compiler bind it, which makes nearly twice as much.
    /// </summary>
    [Fact]
    public void ABind_HasTheCompilerBindEachFilesCodeOnce()
    {
        var (few, many) = (Made(2), Made(6));
        var (bind, once) = (many.Bind - few.Bind, many.Once - few.Once);

        Assert.True(bind * 5 < once * 8, $"a bind makes {bind:N0} bytes for 4 files more, where one model asked of all their code makes {once:N0}");
    }

    /// <summary>
    /// Of a tree of <paramref name="count"/> files, each line of whose code names one field by its name alone, which the file's
    /// reading asks the compiler of as its binding does, among much that neither says anything of: the bytes one model a file
    /// makes, asked of every expression, and those a bind makes.
    /// </summary>
    private static (long Once, long Bind) Made(int count)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        Directory.CreateDirectory(root);
        var names = Enumerable.Range(0, count).Select(at => $"F{at.ToString(CultureInfo.InvariantCulture)}.cs").ToList();

        for (var at = 0; at < count; at++)
        {
            File.WriteAllText(Path.Combine(root, names[at]), $"public static class F{at.ToString(CultureInfo.InvariantCulture)}\n{{\n    private static int Held = 3;\n"
                + CSharpTrees.Each(4, method => $"    public static int M{method.ToString(CultureInfo.InvariantCulture)}(int a)\n    {{\n        var b = a;\n"
                    + CSharpTrees.Each(40, _ => $"        b = Held{CSharpTrees.Each(40, term => $" + (a * {(term % 7) + 2})")};\n")
                    + "        return b;\n    }\n")
                + "}\n");
        }

        var (compilation, bind) = Compiled(root, names);
        Assert.Empty(compilation.GetDeclarationDiagnostics(cancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var before = GC.GetAllocatedBytesForCurrentThread();

        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);

            foreach (var expression in tree.GetRoot(cancellationToken).DescendantNodes().OfType<ExpressionSyntax>())
            {
                _ = model.GetSymbolInfo(expression, cancellationToken);
            }
        }

        var once = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(count, bind().Count);

        return (once, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>
    /// Of a tree of <paramref name="count"/> files: its nodes and tokens, what one model kept for each file holds, and what a bind
    /// of it holds at its most, with where.
    /// </summary>
    private static (long Syntax, long Whole, long Most, string Where) Measured(int count)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        Directory.CreateDirectory(root);
        var names = Enumerable.Range(0, count).Select(at => $"F{at.ToString(CultureInfo.InvariantCulture)}.cs").ToList();

        for (var at = 0; at < count; at++)
        {
            File.WriteAllText(Path.Combine(root, names[at]), Text(at));
        }

        var (compilation, bind) = Compiled(root, names);

        // What the compilation holds whoever binds it - every tree's syntax, every declaration's symbol - made before either
        // measure, so neither counts it.
        Assert.Empty(compilation.GetDeclarationDiagnostics(cancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        var syntax = compilation.SyntaxTrees.Sum(tree => tree.GetRoot(cancellationToken).DescendantNodesAndTokensAndSelf().Count());

        // What one model kept for each file holds once each is asked of every expression of its file.
        long whole;

        using (var heap = new HeapWatch())
        {
            var models = new List<SemanticModel>();

            foreach (var tree in compilation.SyntaxTrees)
            {
                var model = compilation.GetSemanticModel(tree);

                foreach (var expression in tree.GetRoot(cancellationToken).DescendantNodes().OfType<ExpressionSyntax>())
                {
                    _ = model.GetSymbolInfo(expression, cancellationToken);
                }

                models.Add(model);
            }

            whole = heap.Growth;
            GC.KeepAlive(models);
        }

        long most;
        IReadOnlyDictionary<string, FileExtract> bound;
        string where;

        using (var heap = new HeapWatch())
        {
            bound = bind();
            most = heap.Growth;
            where = heap.Where;
        }

        Assert.Equal(names.Order(StringComparer.Ordinal), bound.Keys.Order(StringComparer.Ordinal));

        return (syntax, whole, most, where);
    }

    /// <summary>The compilation of the project of <paramref name="names"/> in <paramref name="root"/>, and what binds them one at a time: on this thread alone, so what a bind makes and holds of a file is told whatever the processors.</summary>
    private static (Compilation Compilation, Func<IReadOnlyDictionary<string, FileExtract>> Bind) Compiled(string root, IReadOnlyList<string> names)
    {
        var compilations = new CSharpCompilations(CSharpTrees.Files, PathCase.In(CSharpTrees.Files, root), root, CSharpTrees.PlaceOf(root));
        var (_, compiled, assemblies) = CSharpTrees.Compile(compilations, root, [CSharpTrees.Project(Path.Combine(root, "Tree.csproj"), [CSharpTrees.Library("net10.0", names)])]);
        var cancellationToken = TestContext.Current.CancellationToken;
        return (Assert.Single(compiled).Compilation!, () => CSharpBinder.Bind(compiled, root, [.. names], assemblies, cancellationToken: cancellationToken, together: 1).Files);
    }

    /// <summary>
    /// The text of the file at <paramref name="at"/>: a class of methods whose code binds to much and names nothing of the
    /// repository's but a function local to a lambda, whose symbol holds the model that lambda is bound by, and a finder that reads off a member its static constructor gives - what a type's constructors give is
    /// kept past the binding that asks, and holds the model it is read of.
    /// </summary>
    private static string Text(int at)
        => $"public static class F{at.ToString(CultureInfo.InvariantCulture)}\n{{\n"
            + "    private static readonly System.Type Kept;\n"
            + $"    static F{at.ToString(CultureInfo.InvariantCulture)}() {{ Kept = typeof(F{at.ToString(CultureInfo.InvariantCulture)}); }}\n"
            + "    public static int Count() => Kept.GetMethods().Length;\n"
            + CSharpTrees.Each(8, method => $"    public static int M{method.ToString(CultureInfo.InvariantCulture)}(int a)\n    {{\n        var b = a;\n"
                + CSharpTrees.Each(120, line => $"        b = b * {(line % 7) + 2} + a - (b / {(line % 5) + 3}) + (a > b ? a % {(line % 3) + 2} : b);\n")
                + "        System.Func<int, int> made = c =>\n        {\n            return Own(c);\n\n            int Own(int d) => d + a;\n        };\n        return made(b);\n    }\n")
            + "}\n";
}
