using DssHarness.Core.Codebase.Languages;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>
/// The unit a C# declaration is named under (<see cref="CSharpUnits"/>): its assembly's name alone, and where more than one of
/// the repository's projects builds that name, the project's file too, by its path from the root - each part closed so an
/// id's unit is read back whole whatever its project's path holds (<see cref="CSharpIds.AssemblyOf(string)"/>), and two
/// units one text only where they are one; and a symbol of either assembly of one name is named under its own project's
/// unit however a compilation that references it reads it (<see cref="CSharpBoundUnits"/>).
/// </summary>
public sealed class CSharpUnitsTests
{
    /// <summary>
    /// A unit is its assembly's name alone where one project builds it, and the name with the project's path where two do; an
    /// id under it gives it back whole - a project's path holding the separator or a percent sign among them, and a name after
    /// it holding a question mark of its own - and no two of the units are one text. Red where either part is written as it
    /// stands: the path's own separator ends the unit early, or a percent sign makes one unit's text another's.
    /// </summary>
    [Fact]
    public void AnIdsUnit_IsReadBackWhole_WhateverItsProjectsPathHolds_AndNoTwoUnitsAreOneText()
    {
        var units = new CSharpUnits(StringComparer.Ordinal);
        units.Add("/repo/a/Api.csproj", "a/Api.csproj", "Api");
        units.Add("/repo/b?c/Api.csproj", "b?c/Api.csproj", "Api");
        units.Add("/repo/b%3Fc/Api.csproj", "b%3Fc/Api.csproj", "Api");
        units.Add("/repo/shop/Shop.csproj", "shop/Shop.csproj", "Shop");

        var made = new[] { units.Of("Api", "/repo/a/Api.csproj"), units.Of("Api", "/repo/b?c/Api.csproj"), units.Of("Api", "/repo/b%3Fc/Api.csproj"), units.Of("Shop", "/repo/shop/Shop.csproj") };

        Assert.Equal(["Api?a/Api.csproj?", "Api?b%3Fc/Api.csproj?", "Api?b%253Fc/Api.csproj?", "Shop"], made);
        Assert.Equal(made, made.Select(unit => CSharpIds.AssemblyOf($"csharp:/{unit}/Api.Handler.Of(int?)")));
        Assert.Equal(["unit\0Api\0a/Api.csproj\0b%3Fc/Api.csproj\0b?c/Api.csproj"], units.Lines);
    }

    /// <summary>
    /// A compilation that reads an assembly of a shared name through a symbol of its own - the retargeting one its compiler
    /// makes where the two bind their references apart - names that assembly's declarations under its project's unit, as the
    /// assembly's own compilation names them; one of a name no other project builds, by its name alone. Red where only each
    /// compilation's own assembly is told its unit: the symbol the referencing compilation reads is named by its name alone.
    /// </summary>
    [Fact]
    public void AnAssemblyOfASharedName_ReadThroughAnotherCompilationsOwnSymbol_IsNamedUnderItsProjectsUnit()
    {
        var corlib = typeof(object).Assembly.Location;
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
        var orders = CSharpCompilation.Create("Api", [CSharpSyntaxTree.ParseText("namespace Api { public class Handler { } }", cancellationToken: TestContext.Current.CancellationToken)], [MetadataReference.CreateFromFile(corlib)], options);
        var billing = CSharpCompilation.Create("Api", [CSharpSyntaxTree.ParseText("namespace Api { public class Handler { } }", cancellationToken: TestContext.Current.CancellationToken)], [MetadataReference.CreateFromFile(corlib)], options);
        var toOrders = orders.ToMetadataReference();
        var tests = CSharpCompilation.Create("Tests", [CSharpSyntaxTree.ParseText("public class OrdersTests { public Api.Handler Made = new(); }", cancellationToken: TestContext.Current.CancellationToken)], [MetadataReference.CreateFromFile(corlib), toOrders], options);
        var read = (IAssemblySymbol)tests.GetAssemblyOrModuleSymbol(toOrders)!;

        // The row is of the symbol the referencing compilation reads the assembly as, apart from the assembly's own: each
        // compilation binds its own reading of the framework's assembly, so its compiler retargets the one it references.
        Assert.NotSame(orders.Assembly, read);

        var units = new CSharpUnits(StringComparer.Ordinal);
        units.Add("/repo/orders/Api.csproj", "orders/Api.csproj", "Api");
        units.Add("/repo/billing/Api.csproj", "billing/Api.csproj", "Api");
        units.Add("/repo/tests/Tests.csproj", "tests/Tests.csproj", "Tests");
        var bound = CSharpBoundUnits.Of(
            [
                new CSharpCompiled("/repo/orders/Api.csproj", "net10.0", orders, [], [], null),
                new CSharpCompiled("/repo/billing/Api.csproj", "net10.0", billing, [], [], null),
                new CSharpCompiled("/repo/tests/Tests.csproj", "net10.0", tests, [], [], null),
            ],
            units);

        Assert.Equal("Api?orders/Api.csproj?", bound.Of(read));
        Assert.Equal("Api?orders/Api.csproj?", bound.Of(orders.Assembly));
        Assert.Equal("Api?billing/Api.csproj?", bound.Of(billing.Assembly));
        Assert.Equal("Tests", bound.Of(tests.Assembly));
    }
}
