using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// The compilers of the oldest SDKs C# is bound through, laid beside the suite as an SDK lays its own (the test project's <c>OlderCompiler</c>), so every machine
/// holds the part to them whichever SDKs it has.
/// </summary>
internal static class OlderCompilers
{
    /// <summary>The compiler SDK 8.0.1xx holds, and the one 9.0.3xx does.</summary>
    public static IReadOnlyList<string> Versions { get; } = ["4.8.0", "4.14.0"];

    /// <summary>The folder that stands for the SDK that holds the compiler <paramref name="version"/>.</summary>
    /// <param name="version">One of <see cref="Versions"/>.</param>
    public static string Sdk(string version) => Path.Combine(AppContext.BaseDirectory, "compilers", version);

    /// <summary>The folder that holds the compiler <paramref name="version"/>.</summary>
    /// <param name="version">One of <see cref="Versions"/>.</param>
    public static string Folder(string version) => CSharpCompilers.CompilerBelow(Path.Combine(Sdk(version), CSharpCompilers.Targets));
}

/// <summary>One compiler with this assembly and the part that binds loaded beside it, each once a process; every other assembly the process's own.</summary>
/// <param name="folder">The compiler's folder.</param>
internal sealed class BesideCompiler(string folder) : AssemblyLoadContext($"rows beside {folder}")
{
    private static readonly ConcurrentDictionary<string, BesideCompiler> Made = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, Lazy<Assembly>> _loaded = new(StringComparer.Ordinal);

    /// <summary><paramref name="type"/>, a class of this suite's, as it is beside the compiler at <paramref name="folder"/>.</summary>
    /// <param name="folder">The compiler's folder.</param>
    /// <param name="type">The class.</param>
    public static Type Of(string folder, Type type)
        => Made.GetOrAdd(folder, at => new BesideCompiler(at)).LoadFromAssemblyName(type.Assembly.GetName()).GetType(type.FullName!, throwOnError: true)!;

    protected override Assembly? Load(AssemblyName assemblyName)
        => assemblyName.Name switch
        {
            "Microsoft.CodeAnalysis" or "Microsoft.CodeAnalysis.CSharp" => At(folder, assemblyName.Name),
            { } name when name == typeof(CSharpBinder).Assembly.GetName().Name || name == typeof(BesideCompiler).Assembly.GetName().Name => At(AppContext.BaseDirectory, name),
            _ => null,
        };

    private Assembly At(string from, string name) => _loaded.GetOrAdd(name, one => new Lazy<Assembly>(() => LoadFromAssemblyPath(Path.Combine(from, one + ".dll")))).Value;
}
