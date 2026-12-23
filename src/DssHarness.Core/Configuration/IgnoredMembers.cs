using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DssHarness.Core.Configuration;

/// <summary>
/// Takes every member marked <see cref="JsonIgnoreAttribute"/> out of what a reader knows of a type, so a key naming one is
/// refused like any other key nothing reads. A modifier of the options' contract (<see cref="Remove"/>), which every options
/// that refuse a member no type declares (<see cref="JsonUnmappedMemberHandling.Disallow"/>) add to their resolver.
/// </summary>
/// <remarks>
/// Left in, as the serializer leaves it, such a member is found by name and its value skipped:
/// <see cref="JsonUnmappedMemberHandling.Disallow"/> refuses only a key that finds no member, so the file loaded a key
/// nothing read. Measured on .NET 10, with a runner's phase declaring the outputs only a step's own directories can hold;
/// so too a record of state saying within itself what is kept beside it, which every earlier release refuses. Nothing is
/// written for such a member either way. One marked ignored on a condition alone - where it is null - is written
/// otherwise, and stays.
/// </remarks>
public static class IgnoredMembers
{
    /// <summary>The modifier: takes each member of <paramref name="typeInfo"/> never written out of its contract.</summary>
    /// <param name="typeInfo">What the serializer knows of one type.</param>
    public static void Remove(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        foreach (var property in typeInfo.Properties.Where(Ignored).ToList())
        {
            typeInfo.Properties.Remove(property);
        }
    }

    private static bool Ignored(JsonPropertyInfo property)
        => property.AttributeProvider?
            .GetCustomAttributes(typeof(JsonIgnoreAttribute), inherit: true)
            .OfType<JsonIgnoreAttribute>()
            .Any(attribute => attribute.Condition == JsonIgnoreCondition.Always) == true;
}
