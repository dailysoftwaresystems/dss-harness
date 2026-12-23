using Microsoft.CodeAnalysis;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The attributes of some attribute classes a class bears by its bases alone, as reflection gives them to a framework that asks
/// a type for its attributes with those it inherits (<c>GetCustomAttributes</c> with <c>inherit</c>) and as xUnit v3 walks
/// them itself (xunit.v3.common's <c>Xunit.Sdk.ReflectionExtensions.GetCustomAttributesDataWithInheritance</c>): each a base bears, the
/// nearest first, whose attribute class's AttributeUsage says Inherited, but none of a class whose usage allows no multiple
/// where the class itself, or a nearer base by one it gives on, already bears one of that very class - a closed generic
/// attribute class is a class of its own, as its runtime type is. The usage is read from the attribute class as its assembly
/// declares it - its own, else its nearest base's, as AttributeUsage is itself inherited, System.Attribute's at last - never
/// assumed of a framework; where no class of the chain says one, as of a class no assembly the compilation reads declares,
/// nothing says it is inherited, and none is. What each class gives the classes built on
/// it, and each attribute class's usage, is found once, from its base's, so a chain of any depth costs its length.
/// </summary>
/// <param name="classes">The attribute classes read, by the documentation ids of their definitions (<see cref="CSharpLibraries.IdOf"/>).</param>
public sealed class CSharpInheritedAttributes(IReadOnlySet<string> classes)
{
    /// <summary>Held while an answer is told or kept: the files of a bind that ask are read and bound side by side, and each answer is told once.</summary>
    private readonly Lock _telling = new();

    /// <summary>What each class gives the classes built on it, by its definition: its own inherited attributes, then its bases' it does not hide.</summary>
    private readonly Dictionary<INamedTypeSymbol, IReadOnlyList<AttributeData>> _given = new(SymbolEqualityComparer.Default);

    /// <summary>Each attribute class's usage, by its definition: whether a class built on one that bears it bears it, and whether one may be borne more than once.</summary>
    private readonly Dictionary<INamedTypeSymbol, (bool Inherited, bool Multiple)> _usages = new(SymbolEqualityComparer.Default);

    /// <summary>The attributes of the classes read that <paramref name="type"/> bears by its bases alone, the nearest's first.</summary>
    public IReadOnlyList<AttributeData> Of(INamedTypeSymbol type)
    {
        lock (_telling)
        {
            return Told(type);
        }
    }

    private IReadOnlyList<AttributeData> Told(INamedTypeSymbol type)
    {
        var inherited = Given(type.BaseType);

        if (inherited.Count == 0)
        {
            return [];
        }

        var own = new HashSet<INamedTypeSymbol>(Read(type).Select(data => data.AttributeClass!), SymbolEqualityComparer.Default);
        return [.. inherited.Where(data => Usage(data.AttributeClass!).Multiple || !own.Contains(data.AttributeClass!))];
    }

    /// <summary>What <paramref name="type"/> gives the classes built on it (<see cref="_given"/>); none of no type.</summary>
    private IReadOnlyList<AttributeData> Given(INamedTypeSymbol? type)
        => BaseChains.Folded<IReadOnlyList<AttributeData>>(type, _given, [], Gives, byDefinition: true);

    /// <summary>What the class <paramref name="type"/> gives the classes built on it, of what its base gives <paramref name="based"/>: its own inherited attributes, then those of its base's it does not hide.</summary>
    private IReadOnlyList<AttributeData> Gives(INamedTypeSymbol type, IReadOnlyList<AttributeData> based)
    {
        var mine = Read(type).Where(data => Usage(data.AttributeClass!).Inherited).ToList();

        if (mine.Count == 0)
        {
            return based;
        }

        var hiding = new HashSet<INamedTypeSymbol>(mine.Select(data => data.AttributeClass!), SymbolEqualityComparer.Default);
        return [.. mine, .. based.Where(data => Usage(data.AttributeClass!).Multiple || !hiding.Contains(data.AttributeClass!))];
    }

    /// <summary>The attributes of the classes read <paramref name="type"/> bears itself, on any of its parts.</summary>
    private IEnumerable<AttributeData> Read(INamedTypeSymbol type)
        => Work.Each(type.GetAttributes()).Where(data => data.AttributeClass is { } made && CSharpLibraries.IdOf(made) is { } id && classes.Contains(id));

    /// <summary>The usage of the attribute class <paramref name="attribute"/> (<see cref="_usages"/>), as its assembly declares it.</summary>
    private (bool Inherited, bool Multiple) Usage(INamedTypeSymbol attribute)
        => BaseChains.Folded(attribute, _usages, (Inherited: false, Multiple: false), Said, byDefinition: true);

    /// <summary>The usage the attribute class <paramref name="type"/> says, AttributeUsage's defaults where it leaves one out; where it says none, its base's, <paramref name="based"/>.</summary>
    private static (bool Inherited, bool Multiple) Said(INamedTypeSymbol type, (bool Inherited, bool Multiple) based)
    {
        if (Work.Each(type.GetAttributes()).FirstOrDefault(data => data.AttributeClass is { } made && CSharpLibraries.IdOf(made) == CSharpLibraries.AttributeUsageType) is not { } said)
        {
            return based;
        }

        var usage = (Inherited: true, Multiple: false);

        foreach (var (name, value) in said.NamedArguments)
        {
            usage = (name, value.Value) switch
            {
                (nameof(AttributeUsageAttribute.Inherited), bool inherited) => usage with { Inherited = inherited },
                (nameof(AttributeUsageAttribute.AllowMultiple), bool multiple) => usage with { Multiple = multiple },
                _ => usage,
            };
        }

        return usage;
    }
}
