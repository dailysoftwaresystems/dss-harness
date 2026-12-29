using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>What a bind of C# by its compiler (<see cref="CSharpBinder"/>) holds of the code it binds while it binds a tree.</summary>
/// <remarks>Alone (<see cref="MemoryMeasured"/>): one row has everything collected as each file is read and as each is bound.</remarks>
[Collection(MemoryMeasured.Name)]
public sealed class CSharpBindMemoryTests
{
    /// <summary>
    /// A bind holds what the compiler bound of one file at a time, for each file it binds at once: as a file's model or text is made, none made
    /// for another file is alive, everything collected first. A semantic model keeps the bound code, the nullable analysis and the operations of
    /// each member it binds for as long as it lives, so one held for each file until the bind ended would hold the bound code of a whole repository
    /// at once, many times its source. Each is counted by itself, never the heap's bytes, of which a reading tells only what stood at that moment.
    /// Red where one file's model is kept past its reading or its binding (<see cref="CSharpReadSites.LetGo"/>), where a copy of its text is, where
    /// a function local to a lambda is, whose symbol holds the model, or where the constructors' values, which outlive the binding, are read off
    /// the binding's own. Counted are the models the binder makes itself; what reads a file of its own for one question makes its own, and binds what that asks alone.
    /// </summary>
    [Fact]
    public void ABindOfManyFiles_HoldsWhatTheCompilerBoundOfOneFileAtATime()
    {
        const int Count = 6;
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        Directory.CreateDirectory(root);
        var names = Enumerable.Range(0, Count).Select(at => $"F{at.ToString(CultureInfo.InvariantCulture)}.cs").ToList();

        for (var at = 0; at < Count; at++)
        {
            File.WriteAllText(Path.Combine(root, names[at]), Text(at));
        }

        var (compilation, bind) = Compiled(root, names);
        Assert.Empty(compilation.GetDeclarationDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var alive = new List<(string File, string What, WeakReference Made)>();
        var made = new List<string>();
        var held = new List<string>();

        var bound = bind((tree, one) =>
        {
            var (file, what) = (Path.GetFileName(tree.FilePath), one is SemanticModel ? "model" : "text");
            Look($"as the {what} of {file} is made", file);
            alive.Add((file, what, new WeakReference(one)));
            made.Add($"{file} {what}");
        });

        Look("once the bind ended", null);
        Assert.Equal(names, bound.Keys.Order(StringComparer.Ordinal));

        // Each file's heads are read by a model, and then each is bound of its text by another.
        Assert.Equal([.. names.Select(name => $"{name} model"), .. names.SelectMany(name => new[] { $"{name} text", $"{name} model" })], made.Where(one => names.Contains(one.Split(' ')[0])));
        Assert.Empty(held);

        // What of the files but the one named is still alive, everything collected first; what is gone is looked for no more.
        void Look(string when, string? but)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            alive.RemoveAll(one => !one.Made.IsAlive);
            held.AddRange(alive.Where(one => one.File != but).Select(one => $"{when}, the {one.What} of {one.File} is held"));
        }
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
        Assert.Equal(count, bind(null).Count);

        return (once, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>The compilation of the project of <paramref name="names"/> in <paramref name="root"/>, and what binds them one at a time: on this thread alone, so what a bind makes and holds of a file is told whatever the processors.</summary>
    private static (Compilation Compilation, Func<Action<SyntaxTree, object>?, IReadOnlyDictionary<string, FileExtract>> Bind) Compiled(string root, IReadOnlyList<string> names)
    {
        var compilations = new CSharpCompilations(CSharpTrees.Files, PathCase.In(CSharpTrees.Files, root), root, CSharpTrees.PlaceOf(root));
        var (_, compiled, assemblies) = CSharpTrees.Compile(compilations, root, [CSharpTrees.Project(Path.Combine(root, "Tree.csproj"), [CSharpTrees.Library("net10.0", names)])]);
        var cancellationToken = TestContext.Current.CancellationToken;
        return (Assert.Single(compiled).Compilation!, made => CSharpBinder.Bind(compiled, root, [.. names], assemblies, cancellationToken: cancellationToken, together: 1, made: made).Files);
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
            + CSharpTrees.Each(2, method => $"    public static int M{method.ToString(CultureInfo.InvariantCulture)}(int a)\n    {{\n        var b = a;\n"
                + CSharpTrees.Each(4, line => $"        b = b * {(line % 7) + 2} + a - (b / {(line % 5) + 3}) + (a > b ? a % {(line % 3) + 2} : b);\n")
                + "        System.Func<int, int> made = c =>\n        {\n            return Own(c);\n\n            int Own(int d) => d + a;\n        };\n        return made(b);\n    }\n")
            + "}\n";
}
