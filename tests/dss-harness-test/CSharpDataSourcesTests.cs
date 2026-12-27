using DssHarness.Core.Codebase.Languages;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>The finder of what a test framework finds by a name (<see cref="CSharpDataSources"/>).</summary>
public sealed class CSharpDataSourcesTests
{
    /// <summary>
    /// The classes of a compilation are gone through once, and only as one of them asks what they decide: of a class built on nothing, or on one of its own
    /// compilation, nothing they hold does, and a bind of a few files goes through no other. Red where they are gone through before one asks, or again.
    /// </summary>
    [Fact]
    public void TheClassesOfACompilation_AreGoneThroughOnce_AndOnlyWhereAClassAtItsEdgeAsks()
    {
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var lib = CSharpCompilation.Create("Lib", [CSharpSyntaxTree.ParseText("public class Shared { }", cancellationToken: TestContext.Current.CancellationToken)], [core]);
        var tests = CSharpCompilation.Create(
            "Tests",
            [CSharpSyntaxTree.ParseText("public class Alone { } public class Edge : Shared { } public class Under : Edge { }", cancellationToken: TestContext.Current.CancellationToken)],
            [core, lib.ToMetadataReference()]);
        INamedTypeSymbol[] declared = [.. new[] { "Alone", "Edge", "Under" }.Select(name => tests.GetTypeByMetadataName(name)!)];
        var gone = new List<Compilation>();
        var sources = new CSharpDataSources(Declared, _ => true, new CSharpBases([tests.Assembly]));

        Assert.Empty(sources.Across(tests, declared[0]));
        Assert.Empty(sources.Across(tests, declared[2]));
        Assert.Empty(gone);

        Assert.Empty(sources.Across(tests, declared[1]));
        Assert.Empty(sources.Across(tests, declared[1]));
        Assert.Equal([tests], gone);

        IEnumerable<INamedTypeSymbol> Declared(Compilation of)
        {
            gone.Add(of);
            return declared;
        }
    }
}
