using DssHarness.Core.Codebase.Languages;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>
/// Stand-ins of the libraries whose scanners C#'s resolver models (<see cref="CSharpLibraries.Scanners"/>) - FluentValidation's,
/// MediatR's, AutoMapper's and Scrutor's - which no build of the suite may fetch, and of MSTest 3.1.1's attributes whose rules it
/// reads (<see cref="CSharpLibraries.DataSources"/>), a framework's own code, in an assembly of their own (<see cref="TestFramework"/>;
/// xUnit v3's are the double's own package of it, <see cref="MsbuildDouble"/>): each member and each kind it registers declared
/// as its library declares it, by namespace, type, name, parameters, what it is built on and where it may be written, so the
/// documentation ids the models name are the ones the
/// compiler binds a use of the stand-in to - each read from the library's public source, of each version a model serves where
/// they differ (MediatR's <c>AddMediatR</c> of its version 11 on its own <c>ServiceCollectionExtensions</c>, its configuration of
/// version 12 on in the dependency injection's namespace), one assembly holding what the libraries declare in theirs. Compiled
/// once in memory, and given a project that references the package <see cref="Package"/> as that package's assembly by the
/// build tool's double.
/// </summary>
internal static class LibraryStandIns
{
    /// <summary>The package a project references the stand-ins by, which the build tool's double serves.</summary>
    public const string Package = "LibraryStandIns";

    private static readonly Lazy<byte[]> Image = new(Emit);

    /// <summary>The stand-ins' assembly, compiled once.</summary>
    public static byte[] Compiled() => Image.Value;

    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Reflection;
        using Microsoft.Extensions.DependencyInjection;

        namespace FluentValidation
        {
            public interface IValidator { }

            public interface IValidator<in T> : IValidator { }

            public abstract class AbstractValidator<T> : IValidator<T> { }

            public static class ServiceCollectionExtensions
            {
                public static IServiceCollection AddValidatorsFromAssemblyContaining<T>(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped) => services;

                public static IServiceCollection AddValidatorsFromAssemblyContaining(this IServiceCollection services, Type type, ServiceLifetime lifetime = ServiceLifetime.Scoped) => services;

                public static IServiceCollection AddValidatorsFromAssembly(this IServiceCollection services, Assembly assembly, ServiceLifetime lifetime = ServiceLifetime.Scoped) => services;

                public static IServiceCollection AddValidatorsFromAssemblies(this IServiceCollection services, IEnumerable<Assembly> assemblies, ServiceLifetime lifetime = ServiceLifetime.Scoped) => services;
            }
        }

        namespace MediatR
        {
            public interface IBaseRequest { }

            public interface IRequest<out TResponse> : IBaseRequest { }

            public interface IRequestHandler<in TRequest, TResponse> where TRequest : IRequest<TResponse> { }

            public interface INotification { }

            public interface INotificationHandler<in TNotification> where TNotification : INotification { }

            public static class ServiceCollectionExtensions
            {
                public static IServiceCollection AddMediatR(this IServiceCollection services, params Assembly[] assemblies) => services;

                public static IServiceCollection AddMediatR(this IServiceCollection services, params Type[] handlerAssemblyMarkerTypes) => services;
            }
        }

        namespace AutoMapper
        {
            public class Profile { }

            public interface IMapperConfigurationExpression
            {
                void AddMaps(params string[] assemblyNamesToScan);

                void AddMaps(params Type[] typesFromAssembliesContainingMappingDefinitions);
            }
        }

        namespace Scrutor
        {
            public interface IAssemblySelector
            {
                IImplementationTypeSelector FromCallingAssembly();

                IImplementationTypeSelector FromApplicationDependencies();

                IImplementationTypeSelector FromAssemblyOf<T>();

                IImplementationTypeSelector FromAssemblies(params Assembly[] assemblies);
            }

            public interface ITypeSourceSelector : IAssemblySelector { }

            public interface IImplementationTypeSelector : IAssemblySelector
            {
                IImplementationTypeSelector AddClasses();
            }
        }

        namespace Microsoft.Extensions.DependencyInjection
        {
            public class MediatRServiceConfiguration
            {
                public MediatRServiceConfiguration RegisterServicesFromAssemblyContaining<T>() => this;

                public MediatRServiceConfiguration RegisterServicesFromAssemblyContaining(Type type) => this;

                public MediatRServiceConfiguration RegisterServicesFromAssembly(Assembly assembly) => this;

                public MediatRServiceConfiguration RegisterServicesFromAssemblies(params Assembly[] assemblies) => this;
            }

            public static class ServiceCollectionExtensions
            {
                public static IServiceCollection AddMediatR(this IServiceCollection services, Action<MediatRServiceConfiguration> configuration) => services;

                public static IServiceCollection AddAutoMapper(this IServiceCollection services, params Type[] profileAssemblyMarkerTypes) => services;

                public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<AutoMapper.IMapperConfigurationExpression> configuration, params Assembly[] assemblies) => services;

                public static IServiceCollection Scan(this IServiceCollection services, Action<Scrutor.ITypeSourceSelector> action) => services;
            }
        }
        """;

    /// <summary>
    /// MSTest 3.1.1's attributes whose rules C#'s resolver reads, in an assembly of its own as MSTest's test framework declares
    /// them - of its name, and of the release the double stamps it with (<see cref="MsbuildDouble.Emit(string, string)"/>), so
    /// the rule a build that references it reads is the one read of that release (<see cref="CSharpLibraries.DataLines"/>).
    /// </summary>
    internal const string TestFrameworkSource = """
        using System;

        namespace Microsoft.VisualStudio.TestTools.UnitTesting
        {
            public enum DynamicDataSourceType
            {
                Property = 0,
                Method = 1,
            }

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
            public class TestClassAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
            public class TestMethodAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
            public class DataTestMethodAttribute : TestMethodAttribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public class DataRowAttribute : Attribute
            {
                public DataRowAttribute(object data1) { }

                public DataRowAttribute(object data1, params object[] moreData) { }
            }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
            public sealed class TestInitializeAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
            public sealed class AssemblyInitializeAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public sealed class DynamicDataAttribute : Attribute
            {
                public DynamicDataAttribute(string dynamicDataSourceName, DynamicDataSourceType dynamicDataSourceType = DynamicDataSourceType.Property) { }

                public DynamicDataAttribute(string dynamicDataSourceName, Type dynamicDataDeclaringType, DynamicDataSourceType dynamicDataSourceType = DynamicDataSourceType.Property) { }

                public string DynamicDataDisplayName { get; set; }

                public Type DynamicDataDisplayNameDeclaringType { get; set; }
            }
        }
        """;

    /// <summary>The name of MSTest's test framework's assembly, which the package <see cref="Package"/> holds besides the stand-ins'.</summary>
    public const string TestFramework = "Microsoft.VisualStudio.TestPlatform.TestFramework";

    private static readonly Lazy<byte[]> TestFrameworkImage = new(() => MsbuildDouble.Emit(TestFramework, TestFrameworkSource));

    /// <summary>MSTest's test framework's stand-in assembly, compiled once.</summary>
    public static byte[] CompiledTestFramework() => TestFrameworkImage.Value;

    /// <summary>The name of NUnit's framework's assembly.</summary>
    public const string NUnit = "nunit.framework";

    /// <summary>
    /// NUnit's attributes whose rules C#'s resolver reads - of a generic class, its fixture attribute, by the constructors it is
    /// made by and the <c>TypeArgs</c> it is given; its test, its case and its set-up attributes - in an assembly of its own as
    /// NUnit's framework declares them: what a row compiles against as code outside the repository, never served as a package.
    /// </summary>
    private const string NUnitSource = """
        using System;

        namespace NUnit.Framework
        {
            public abstract class NUnitAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
            public class TestFixtureAttribute : NUnitAttribute
            {
                public TestFixtureAttribute() : this(Array.Empty<object>()) { }

                public TestFixtureAttribute(params object[] arguments) { }

                public Type[] TypeArgs { get; set; }
            }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
            public class TestAttribute : NUnitAttribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
            public class TestCaseAttribute : NUnitAttribute
            {
                public TestCaseAttribute(params object[] arguments) { }

                public TestCaseAttribute(object arg) { }

                public TestCaseAttribute(object arg1, object arg2) { }

                public TestCaseAttribute(object arg1, object arg2, object arg3) { }
            }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
            public class SetUpAttribute : NUnitAttribute { }
        }
        """;

    private static readonly Lazy<byte[]> NUnitImage = new(() => MsbuildDouble.Emit(NUnit, NUnitSource));

    /// <summary>NUnit's framework's stand-in assembly, compiled once.</summary>
    public static byte[] CompiledNUnit() => NUnitImage.Value;

    /// <summary>The stand-ins' assembly, compiled against the framework's own assemblies and the dependency injection's.</summary>
    private static byte[] Emit()
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => System.IO.Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "mscorlib.dll" or "netstandard.dll"))
            .Append(typeof(Microsoft.Extensions.DependencyInjection.IServiceCollection).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "LibraryStandIns",
            [CSharpSyntaxTree.ParseText(Source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);

        return emitted.Success
            ? stream.ToArray()
            : throw new InvalidOperationException($"The library stand-ins do not compile: {string.Join("; ", emitted.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))}");
    }
}
