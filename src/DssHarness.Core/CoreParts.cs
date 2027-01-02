using System.Reflection;
using DssHarness.Core.Output;

namespace DssHarness.Core;

/// <summary>
/// The assemblies the core is made of: the core itself, and the codebase graph's C# language, compiled from the core's own
/// folder into an assembly of its own (<see cref="CSharp"/>) so that its code can be loaded again beside the compiler of the
/// SDK a project's build runs. The core names nothing of that part at build time - it is found here, by its name, as every
/// implementation of a contract the core is open to is found (<see cref="CoreImplementations{T}"/>): the one place the core
/// learns of it. Every front end and the tests carry it beside the core. A part that cannot be loaded - its file, or an
/// assembly it needs, is not there or cannot be read - is kept with why (<see cref="Unloaded"/>), never the end of every
/// command: the core's contracts are then found in the core alone, and what needs the part refuses, naming it.
/// </summary>
public static class CoreParts
{
    /// <summary>The name of the C# part's assembly.</summary>
    public const string CSharp = "DssHarness.CSharp";

    /// <summary>The parts as this process loaded them, once.</summary>
    private static readonly (IReadOnlyList<Assembly> All, IReadOnlyList<CorePartUnloaded> Unloaded) Loaded = Load([CSharp], name => Assembly.Load(new AssemblyName(name)));

    /// <summary>The core and each of its parts that loaded, in that order: what the one scan of the core reads.</summary>
    public static IReadOnlyList<Assembly> All => Loaded.All;

    /// <summary>The namespace of the codebase graph's contracts, below which every contract a part answers is.</summary>
    private const string Answered = "DssHarness.Core.Codebase";

    /// <summary>
    /// Where the implementations of <paramref name="contract"/> are looked for: the core, and each of its parts for a contract of the
    /// codebase graph's alone, which is what the parts are of. No part is loaded to look in it for any other, for loading the C# part
    /// loads its compiler with it, which most commands never use.
    /// </summary>
    /// <param name="contract">The contract.</param>
    internal static IReadOnlyList<Assembly> For(Type contract)
        => contract.Namespace is { } its && (its == Answered || its.StartsWith(Answered + ".", StringComparison.Ordinal)) ? All : [typeof(CoreParts).Assembly];

    /// <summary>Each part that could not be loaded, with why; none where every part loaded.</summary>
    public static IReadOnlyList<CorePartUnloaded> Unloaded => Loaded.Unloaded;

    /// <summary>
    /// The core and each of <paramref name="parts"/> that <paramref name="load"/> loads whole - its types each read - in that
    /// order, and each that it cannot, with why: its file or an assembly it needs not there, not loadable or no assembly
    /// (<see cref="FileNotFoundException"/>, <see cref="FileLoadException"/>, <see cref="BadImageFormatException"/>), or a type
    /// of it that cannot be loaded (<see cref="ReflectionTypeLoadException"/>, each cause it holds said).
    /// </summary>
    /// <param name="parts">The parts' assembly names.</param>
    /// <param name="load">Loads a part by its name.</param>
    internal static (IReadOnlyList<Assembly> All, IReadOnlyList<CorePartUnloaded> Unloaded) Load(IReadOnlyList<string> parts, Func<string, Assembly> load)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(load);

        var all = new List<Assembly> { typeof(CoreParts).Assembly };
        var unloaded = new List<CorePartUnloaded>();

        foreach (var part in parts)
        {
            try
            {
                var assembly = load(part);
                _ = assembly.GetTypes();
                all.Add(assembly);
            }
            catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException or ReflectionTypeLoadException)
            {
                unloaded.Add(new CorePartUnloaded(Path.Combine(AppContext.BaseDirectory, part + ".dll"), CauseOf(ex)));
            }
        }

        return (all, unloaded);
    }

    /// <summary>What kept a part from loading, in its own words: each distinct cause a type load gave, else the exception's.</summary>
    private static string CauseOf(Exception ex)
        => ex is ReflectionTypeLoadException { LoaderExceptions: { Length: > 0 } causes }
            ? ReportText.Apart(causes.OfType<Exception>().Select(cause => cause.Message.TrimEnd('.')).Distinct(StringComparer.Ordinal))
            : ex.Message.TrimEnd('.');
}

/// <summary>A part of the core that could not be loaded (<see cref="CoreParts.Unloaded"/>).</summary>
/// <param name="File">The part's file, where the tool's own files are.</param>
/// <param name="Why">Why it could not be loaded.</param>
public sealed record CorePartUnloaded(string File, string Why);
