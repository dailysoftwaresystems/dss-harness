using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What C# code finds or makes by reflection as it runs, as its compiler binds it (<see cref="CSharpBinder"/>): each call or
/// read of reflection's, each assembly handed to code outside the repository and each call of a library's scanner marked in the
/// declaration it is part of - said, and never followed: a change of what it may find chooses no test by it.
/// </summary>
public sealed class CSharpFindersTests
{
    private const string Path = "src/Finds.cs";

    /// <summary>
    /// What reflection finds or makes is marked where the compiler binds a call or a read to it, in the declaration the call is
    /// part of. A value made of a type argument, a member <c>nameof</c> names, an assembly only read or given to a generic as its
    /// item, a generic made, a type outside the repository's, and a member of another type that shares a name with reflection's
    /// are not marked.
    /// </summary>
    [Fact]
    public void WhatReflectionFindsOrMakes_IsMarkedInItsDeclaration()
    {
        const string All = "csharp:/Tree/Finds.All(Type,Assembly,object,IServiceProvider,Plugin,JsonElement)";
        var extract = Bound("""
            using System.Reflection;
            using System.Runtime.CompilerServices;
            using System.Text.Json;
            using Microsoft.Extensions.DependencyInjection;

            public class Plugin { }
            public sealed class Clock : Plugin { }

            class Finds
            {
                object?[] All(Type type, Assembly assembly, object value, IServiceProvider services, Plugin plugin, JsonElement json) =>
                [
                    Activator.CreateInstance(type),
                    ActivatorUtilities.GetServiceOrCreateInstance(services, typeof(Clock)),
                    assembly.CreateInstance("App.Cart"),
                    typeof(Finds).Assembly.CreateInstance("App.Cart"),
                    Type.GetType("App.Cart"),
                    assembly.GetType("App.Cart"),
                    value.GetType().GetField("count", BindingFlags.NonPublic),
                    plugin.GetType().GetMethods(),
                    typeof(Clock).GetTypeInfo().GetDeclaredMethod("Add"),
                    typeof(Clock).GetConstructor([typeof(int)]),
                    typeof(Plugin).Assembly.GetTypes(),
                    typeof(Clock).Assembly?.ExportedTypes,
                    Assembly.GetExecutingAssembly().DefinedTypes,
                    RuntimeHelpers.GetUninitializedObject(typeof(Clock)),
                    Attribute.GetCustomAttributes(typeof(Clock).Assembly),
                    Assembly.GetEntryAssembly()!.CreateInstance("App.Cart"),
                    Activator.CreateInstanceFrom("Shop.dll", "App.Cart"),
                    TypeExtensions.GetMethods(typeof(Clock)),
                    Activator.CreateInstance<Clock>(),
                    typeof(Clock).GetMethod(nameof(All)),
                    typeof(Clock).Assembly.Location,
                    typeof(Clock).MakeGenericType(typeof(int)),
                    typeof(Clock).GetType().GetMethods(),
                    typeof(int).GetMethods(),
                    AppDomain.CurrentDomain.GetAssemblies(),
                    json.GetProperty("name"),
                    new System.Resources.ResourceManager("Shop", typeof(Plugin).Assembly),
                    new List<Assembly>().Append(typeof(Plugin).Assembly),
                    AssemblyExtensions.GetTypes(typeof(Plugin).Assembly),
                ];
            }
            """);

        Assert.Equal(
            [
                "13 a type made by Activator.CreateInstance",
                "14 a type made by ActivatorUtilities.GetServiceOrCreateInstance",
                "15 a type made by Assembly.CreateInstance",
                "16 a type made by Assembly.CreateInstance",
                "17 a type named by a string to reflection (GetType)",
                "18 a type named by a string to reflection (GetType)",
                "19 a member named by a string to reflection (GetField)",
                "20 a type's members (GetMethods)",
                "21 a member named by a string to reflection (GetDeclaredMethod)",
                "22 a type's constructors (GetConstructor)",
                "23 an assembly's types (GetTypes)",
                "24 an assembly's types (ExportedTypes)",
                "25 an assembly's types (DefinedTypes)",
                "26 a type made by RuntimeHelpers.GetUninitializedObject",
                "27 an assembly handed on (Attribute.GetCustomAttributes)",
                "28 a type made by Assembly.CreateInstance",
                "29 a type made by Activator.CreateInstanceFrom",
                "30 a type's members (GetMethods)",
                "35 a type's members (GetMethods)",
                "39 an assembly handed on (new ResourceManager)",
                "41 an assembly's types (GetTypes)",
            ],
            Marks(extract));
        Assert.All(Reflecting(extract), mark => Assert.Equal((false, All), (mark.Unread, mark.Node?.Whole())));
        CodeGraphContract.Signed(new CSharpExtractor(), extract, Path);
    }

    /// <summary>
    /// A member whose name reflection's members share is reflection's only where the compiler binds it to one of them, never a
    /// JSON element's, nor a member of the code's own of that name.
    /// </summary>
    [Fact]
    public void AMemberWhoseNameReflectionShares_IsReflectionsOnlyWhereTheCompilerBindsItSo()
    {
        var extract = Bound("""
            using System.Reflection;
            using System.Text.Json;

            public class Clock { }

            class Finds
            {
                void All(JsonElement element, object value, Builder builder)
                {
                    element.GetProperty("name");
                    var described = typeof(Clock);
                    described.GetProperty("Name");
                    value.GetType().GetProperty("Name");
                    builder.GetType("cart");
                    builder.GetTypes();
                    builder.GetType().GetMethods();
                }
            }

            public sealed class Builder
            {
                public Type? GetType(string name) => null;

                public Type[] GetTypes() => [];
            }
            """);

        Assert.Equal(
            [
                "12 a member named by a string to reflection (GetProperty)",
                "13 a member named by a string to reflection (GetProperty)",
                "16 a type's members (GetMethods)",
            ],
            Marks(extract));
    }

    /// <summary>
    /// A file no build binds - one its compiler is not given, read by its syntax alone - marks nothing reflection finds or makes;
    /// the same file bound marks it.
    /// </summary>
    [Fact]
    public void AFileNoBuildBinds_MarksNothingReflectionFinds()
    {
        const string Text = "class Finds\n{\n    object All() => typeof(Finds).GetMethods();\n}\n";

        Assert.Empty(new CSharpExtractor().Extract(new CodeFileInput(Path, Text)).Dynamic);
        Assert.Equal(["3 a type's members (GetMethods)"], Marks(Bound(Text)));
    }

    /// <summary>
    /// A library's scanner is the member each version of the library declares, where that version declares it: each call of one is
    /// marked, whatever it is given.
    /// </summary>
    [Fact]
    public void ALibrarysScanner_IsMarkedWhereTheCompilerBindsACallToIt()
    {
        var extract = Bound("""
            using System.Reflection;
            using AutoMapper;
            using FluentValidation;
            using MediatR;
            using Microsoft.Extensions.DependencyInjection;

            public sealed class Order { }

            class Startup
            {
                void All(IServiceCollection services, Assembly assembly, IMapperConfigurationExpression maps)
                {
                    services.AddValidatorsFromAssemblyContaining<Order>();
                    services.AddMediatR(assembly);
                    services.AddMediatR(configuration => configuration.RegisterServicesFromAssemblyContaining<Order>());
                    services.AddAutoMapper(typeof(Order));
                    maps.AddMaps("Shop");
                    services.Scan(scan => scan.FromAssemblyOf<Order>().AddClasses());
                    services.AddMediatR(configuration => { });
                }
            }
            """);

        Assert.Equal(
            [
                "13 types FluentValidation scans (ServiceCollectionExtensions.AddValidatorsFromAssemblyContaining)",
                "14 types MediatR scans (ServiceCollectionExtensions.AddMediatR)",
                "15 types MediatR scans (MediatRServiceConfiguration.RegisterServicesFromAssemblyContaining)",
                "16 types AutoMapper scans (ServiceCollectionExtensions.AddAutoMapper)",
                "17 types AutoMapper scans (IMapperConfigurationExpression.AddMaps)",
                "18 types Scrutor scans (IAssemblySelector.FromAssemblyOf)",
            ],
            Marks(extract));
    }

    /// <summary>
    /// A finder chooses no test: a type only code that lists an assembly's types may find is reached by none, and its change says
    /// the tests it did not reach - while a type the finder's own code names by <c>typeof</c> reaches it by that reference.
    /// </summary>
    [Fact]
    public void AFinder_ChoosesNoTest_AndATypeItsCodeNamesDoes()
    {
        var tree = AffectedTree.Bound(
            (Path, """
                public static class Plugins
                {
                    public static IEnumerable<Type> All()
                        => typeof(Plugins).Assembly.GetTypes().Where(type => type.IsAssignableTo(typeof(IPlugin)));
                }

                public interface IPlugin { }

                public sealed class Clock : IPlugin { }
                """),
            ("tests/PluginsTests.cs", "public class PluginsTests { [Fact] public void Lists() { _ = Plugins.All(); } }\n"));

        Assert.Empty(tree.Affected(Path, "csharp:/Tree/Clock").Tests);
        Assert.Equal(["csharp:/Tree/PluginsTests.Lists()"], AffectedTree.Named(tree.Affected(Path, "csharp:/Tree/IPlugin").Tests));
    }

    /// <summary>What C#'s resolver reads of <paramref name="text"/>, the file at <see cref="Path"/> bound by its compiler.</summary>
    private static FileExtract Bound(string text) => AffectedTree.BoundExtracts((Path, text))[Path];

    /// <summary>The marks of what finds declarations as it runs, in the order of their lines.</summary>
    private static List<ExtractDynamic> Reflecting(FileExtract extract)
        => [.. extract.Dynamic.Where(mark => mark.Kind == CSharpExtractor.Reflection).OrderBy(mark => mark.Line).ThenBy(mark => mark.Why, StringComparer.Ordinal)];

    /// <summary>Each mark of what finds declarations, a line each: its line and why.</summary>
    private static IReadOnlyList<string> Marks(FileExtract extract)
        => [.. Reflecting(extract).Select(mark => $"{mark.Line.ToString(CultureInfo.InvariantCulture)} {mark.Why}")];
}
