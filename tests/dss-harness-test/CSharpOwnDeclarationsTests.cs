using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>Which declaration of a project's own code what its code names is said of, where its compiler gives that no id of its own, or makes it itself.</summary>
public sealed class CSharpOwnDeclarationsTests
{
    private const string Core = "public static class Core { public static int Do() => 1; public static int More() => 2; }\n";

    /// <summary>
    /// A local function of generated code is the member it stands in, at any depth: a call of it is no edge to a member of its name,
    /// whose code it never runs, and what it calls is that member's own. Red where it is named by the id its compiler would give a member
    /// of its name.
    /// </summary>
    [Fact]
    public void ALocalFunctionOfGeneratedCode_IsTheMemberItStandsIn_NeverOneOfItsName()
    {
        using var temp = new TempDirectory();
        var (built, _) = CSharpTrees.Owning(
            temp.Combine("tree"),
            [("Made.g.cs", "public static class Made\n{\n    public static int Go() => Core.Do();\n    public static int A() { return Go(); static int Go() { return In(); static int In() => Core.More(); } }\n}\n")],
            ("Core.cs", Core))();
        var (going, called) = (CodeGraphGeneratedMember.Of("Tree", "M:Made.Go"), CodeGraphGeneratedMember.Of("Tree", "M:Made.A"));

        Assert.Equal(
            [(called, "csharp:/Tree/Core.More()"), (going, "csharp:/Tree/Core.Do()")],
            built.Edges!.Where(edge => edge.Kind == CodeEdgeKinds.Calls && (edge.From == going || edge.From == called)).Select(edge => (edge.From, edge.To)).Order());
        Assert.DoesNotContain(built.Edges!, edge => edge.To.EndsWith("M:Made.In", StringComparison.Ordinal) || edge.To == going && edge.From == called);
    }

    /// <summary>
    /// A delegate generated code declares, and each member its compiler makes of it, are its project's own as a type's are, so code
    /// that only invokes one comes to nothing, and nothing is said of it; one that calls the repository's besides says that alone.
    /// Red where such a delegate is taken for another project's, which leads on.
    /// </summary>
    [Fact]
    public void ADelegateGeneratedCodeDeclares_IsItsProjectsOwn_AndLeadsNowhere()
    {
        using var temp = new TempDirectory();

        ExtractBuilt Built(string name, string runs) => CSharpTrees.Owning(
            temp.Combine(name),
            [("Made.g.cs", $"public delegate void D();\npublic static class Made {{ public static void Run(D d) {{ d(); {runs} }} }}\n")],
            ("Core.cs", Core))().Built;

        var nothing = Built("nothing", "");
        Assert.Empty(nothing.Reaches);
        Assert.Null(nothing.Edges);
        Assert.Equal(["csharp:/Tree/Core.Do()"], Built("some", "Core.Do();").Edges!.Where(edge => edge.From == CodeGraphGeneratedMember.Of("Tree", "M:Made.Run(D)")).Select(edge => edge.To));
    }

    /// <summary>
    /// A type of many constructors, many initialized members and many interfaces, written or only a generator's, has what each constructor runs
    /// first said once, of the type's initialization: each constructor names that by one edge and that each member by one - and, of a
    /// generator's type, each interface it is built on -, so the edges held,
    /// and the work of binding them, are linear in the type - and each constructor still leads to what each initializer
    /// calls. Red where each constructor says each member, or each interface.
    /// </summary>
    /// <param name="generated">Whether only a generator wrote the type.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatManyConstructorsRunFirst_IsSaidOnce_OfTheirTypesInitialization(bool generated)
    {
        using var temp = new TempDirectory();

        string Many(int size) => $"public class Many : {string.Join(", ", Enumerable.Range(0, size).Select(at => $"IFace{at}"))}\n{{\n"
            + CSharpTrees.Each(size, at => $"    private readonly int _f{at} = Core.F{at}();\n")
            + CSharpTrees.Each(size, at => $"    public Many(P{at} given) {{ }}\n") + "}\n";

        Func<(ExtractBuilt Built, IReadOnlyDictionary<string, FileExtract> Files)> Bind(int size)
        {
            (string, string)[] written =
            [
                ("Core.cs", "public static class Core\n{\n" + CSharpTrees.Each(size, at => $"    public static int F{at}() => {at};\n") + "}\n" + CSharpTrees.Each(size, at => $"public sealed class P{at} {{ }}\npublic interface IFace{at} {{ }}\n")),
                ("Use.cs", "public static class Use { public static Many Run() => new Many(new P1()); }\n"),
            ];
            return generated
                ? CSharpTrees.Owning(temp.Combine($"g{size}"), [("Many.g.cs", Many(size))], written)
                : CSharpTrees.Owning(temp.Combine($"w{size}"), [("Other.g.cs", "public static class Other { }\n")], [.. written, ("Many.cs", Many(size))]);
        }

        LinearWork.Holds(size => { var bind = Bind(size); return () => bind(); }, 10, "binding many constructors over many initialized members");
        LinearWork.Grows(size => Bind(size)() is var (own, files) ? (own.Edges?.Count ?? 0) + files.Values.Sum(file => file.Edges?.Count ?? 0) : 0, 10, "the edges held of many constructors over many initialized members");

        var (built, extracts) = Bind(3)();
        var edges = (built.Edges ?? []).Concat(extracts.Values.SelectMany(file => file.Edges ?? [])).Where(edge => edge.Kind == CodeEdgeKinds.Calls).ToList();
        var first = CodeGraphGeneratedMember.Of("Tree", "T:Many.#init");
        string Made(string id) => generated ? CodeGraphGeneratedMember.Of("Tree", $"M:Many.{id}") : $"csharp:/Tree/Many.Many({id["#ctor(".Length..]}";
        string Field(int at) => generated ? CodeGraphGeneratedMember.Of("Tree", $"F:Many._f{at}") : $"csharp:/Tree/Many._f{at}";

        Assert.Equal(Enumerable.Range(0, 3).Select(at => Made($"#ctor(P{at})")), edges.Where(edge => edge.To == first).Select(edge => edge.From).Order(StringComparer.Ordinal));
        Assert.Equal(Enumerable.Range(0, 3).Select(Field), edges.Where(edge => edge.From == first).Select(edge => edge.To).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(edges, edge => edge.From != first && edge.To == Field(0));

        // What a generator's type is built on, its constructors are through the initialization each is built on; a written one's says it itself.
        Assert.Equal(
            generated ? Enumerable.Range(0, 3).SelectMany(at => new[] { $"{Made($"#ctor(P{at})")} {CodeEdgeKinds.Inherits} {first}", $"{first} {CodeEdgeKinds.Implements} csharp:/Tree/IFace{at}" }).Order(StringComparer.Ordinal) : [],
            (built.Edges ?? []).Where(edge => edge.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements && !edge.From.EndsWith("T:Many", StringComparison.Ordinal)).Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
    }
}
