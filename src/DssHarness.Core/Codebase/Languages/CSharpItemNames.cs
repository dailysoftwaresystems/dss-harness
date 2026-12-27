using System.Text;
using System.Text.Json;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Json;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// An item type a task's <c>Output</c> names through a value of its build's - a property's (<c>ItemName="$(Kind)"</c>), an
/// item's metadata (<c>ItemName="%(Shipping.Kind)"</c>, as the SDK's <c>ResolveProjectReferences</c> names the type a project
/// reference's <c>OutputItemType</c> says) - is no name its preprocessed project lists (the C# resolver's <c>CSharpProjects.Preprocessed</c>):
/// it is asked by each name its build's own answer makes of it (<see cref="Told"/>) - each property's value, and each value
/// an item of the type it names holds of that metadata, as the design-time build holds them when its <c>Compile</c> ends -
/// never by a name the tool guesses; and one its answer makes no name of - a property function, an item list, an item's
/// metadata of no type, which the items its task batches give - is said untold, with why.
/// </summary>
internal static class CSharpItemNames
{
    /// <summary>
    /// Whether <paramref name="name"/> is made through a value of its build's - a property's, an item list's or an item's
    /// metadata - which MSBuild makes as it runs, so it is not seen whole in the text: the one rule of it, by which an
    /// <c>ItemName</c> and a key of the assembly's metadata (<see cref="MsbuildMetadata"/>) are each read; an item list's and an
    /// item's metadata by their own (<see cref="MsbuildItems.ItemMade"/>).
    /// </summary>
    /// <param name="name">A name or a path as its project writes it.</param>
    public static bool Computed(string name) => name.Contains("$(", StringComparison.Ordinal) || MsbuildItems.ItemMade(name);

    /// <summary>
    /// The properties <paramref name="names"/> read, each once, its case ignored, in order - what the design-time build is
    /// asked the values of beside its items - read once each, linear in their text.
    /// </summary>
    /// <param name="names">Each name made through a value of the build's (<see cref="Computed"/>).</param>
    public static IReadOnlyList<string> Properties(IReadOnlyList<string> names)
    {
        var properties = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in names.SelectMany(name => Parse(name).Parts))
        {
            Work.Step();

            if (part.Property is { } property && seen.Add(property))
            {
                properties.Add(property);
            }
        }

        return properties;
    }

    /// <summary>
    /// The item types whose items' metadata <paramref name="name"/> reads - asked of the design-time build beside the types its
    /// preprocessed project lists, so their items say the values - none where its answer makes no name of it.
    /// </summary>
    /// <param name="name">A name made through a value of the build's (<see cref="Computed"/>).</param>
    public static IEnumerable<string> ItemsRead(string name) => Parse(name).Parts.Select(part => part.Item).OfType<string>();

    /// <summary>
    /// The item types <paramref name="names"/> make, as the design-time build's answer gives their values: each property's
    /// value as <paramref name="properties"/> says it (empty where it says none, as the build tool reads a property nothing
    /// sets), and, where a name reads items' metadata, one name for each item of each type it reads the metadata of in
    /// <paramref name="items"/> - that item's value of each it reads of its own type, empty of another's, as the build batches
    /// its task - each once, its case ignored, in order, an empty one none (its <c>Output</c>'s condition keeps it); and each
    /// name its answer makes no type of, with why, once. The work is a step for each property and type the answer gives, and
    /// one for each part of each name for each item of a type it reads: linear in the items of each.
    /// </summary>
    /// <param name="names">Each name made through a value of the build's (<see cref="Computed"/>).</param>
    /// <param name="properties">The build's answer's properties.</param>
    /// <param name="items">The build's answer's items, by their types.</param>
    public static (IReadOnlyList<string> Named, IReadOnlyList<string> Untold) Told(IReadOnlyList<string> names, JsonPart properties, JsonPart items)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lists = new Dictionary<string, JsonPart>(StringComparer.OrdinalIgnoreCase);

        foreach (var property in properties.ValueKind == JsonValueKind.Object ? properties.EnumerateObject() : Enumerable.Empty<JsonMember>())
        {
            Work.Step();

            if (property.Value.ValueKind == JsonValueKind.String)
            {
                values.TryAdd(property.Name, property.Value.GetString()!);
            }
        }

        foreach (var type in items.ValueKind == JsonValueKind.Object ? items.EnumerateObject() : Enumerable.Empty<JsonMember>())
        {
            Work.Step();

            if (type.Value.ValueKind == JsonValueKind.Array)
            {
                lists.TryAdd(type.Name, type.Value);
            }
        }

        var named = new List<string>();
        var once = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var untold = new List<string>();
        var said = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in names)
        {
            var parsed = Parse(name);

            if (parsed.Why is { } why)
            {
                Untell(name, why);
                continue;
            }

            var read = parsed.Parts.Select(part => part.Item).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            if (read.Count == 0)
            {
                Name(name, Make(parsed.Parts, null, default));
                continue;
            }

            foreach (var type in read)
            {
                foreach (var item in lists.TryGetValue(type, out var list) ? list.EnumerateArray() : Enumerable.Empty<JsonPart>())
                {
                    Name(name, Make(parsed.Parts, type, item));
                }
            }
        }

        return (named, untold);

        string Make(IReadOnlyList<Part> parts, string? type, JsonPart item)
        {
            var made = new StringBuilder();

            foreach (var part in parts)
            {
                Work.Step();
                made.Append(part.Text
                    ?? (part.Property is { } property ? values.GetValueOrDefault(property, string.Empty)
                        : string.Equals(part.Item, type, StringComparison.OrdinalIgnoreCase) ? Metadata(item, part.Metadata!)
                        : string.Empty));
            }

            return made.ToString();
        }

        void Name(string name, string made)
        {
            if (made.Length == 0)
            {
                return;
            }

            if (!CSharpFunctions.IsName(made))
            {
                Untell(name, $"its build makes '{made}' of it, which names no item type");
            }
            else if (once.Add(made))
            {
                named.Add(made);
            }
        }

        void Untell(string name, string why)
        {
            var entry = $"'{name}': {why}";

            if (said.Add(entry))
            {
                untold.Add(entry);
            }
        }
    }

    /// <summary>The value <paramref name="item"/> holds of the metadata <paramref name="name"/>, its case ignored (<see cref="MetadataOf"/>); empty where it holds none, as the build reads metadata an item lacks.</summary>
    private static string Metadata(JsonPart item, string name) => MetadataOf(item, name) ?? string.Empty;

    /// <summary>
    /// The metadata <paramref name="name"/> of <paramref name="item"/> in the build tool's answer, by its name in any case,
    /// as the build tool reads a metadata's name - the name as written first, then a step each metadata of the item; null
    /// where it has none. The one reader of an item's metadata in an answer, the names a value makes read by it too
    /// (<see cref="Told"/>), and the C# resolver's reading of each item the build tool lists.
    /// </summary>
    internal static string? MetadataOf(JsonPart item, string name)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (item.TryGetProperty(name, out var exact))
        {
            return exact.ValueKind == JsonValueKind.String ? exact.GetString() : null;
        }

        foreach (var metadata in item.EnumerateObject())
        {
            Work.Step();

            if (string.Equals(metadata.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return metadata.Value.ValueKind == JsonValueKind.String ? metadata.Value.GetString() : null;
            }
        }

        return null;
    }

    /// <summary>
    /// What <paramref name="name"/> is made of, in order - text, a property's value (<c>$(Name)</c>), an item's metadata of a
    /// type (<c>%(Type.Name)</c>), each <c>$(</c> read whole as the expander reads it (<see cref="CSharpFunctions.PropertyRead"/>:
    /// <c>$( Name )</c> no property at all, blank) - or why its build's answer makes no name of it: a property function, the
    /// registry, an item list, a metadata of no type. Read once, linear in its text.
    /// </summary>
    private static Parsed Parse(string name)
    {
        var parts = new List<Part>();

        // Its parts as the one scan of a value's reads them (CSharpFunctions.ValueParts).
        foreach (var (mark, inner) in CSharpFunctions.ValueParts(name))
        {
            if (mark == '\0')
            {
                parts.Add(new(inner, null, null, null));
                continue;
            }

            if (inner is null)
            {
                return new([], "a value it opens is never closed");
            }

            // A $( as the expander reads its text whole (CSharpFunctions.PropertyRead): a property's value, or blank.
            var dot = inner.IndexOf('.', StringComparison.Ordinal);
            var property = mark == '$' ? CSharpFunctions.PropertyRead(inner) : (CSharpPropertyRead?)null;
            Part? part = mark switch
            {
                '$' when property == CSharpPropertyRead.Value => new(null, inner, null, null),
                '$' when property == CSharpPropertyRead.Blank => new(string.Empty, null, null, null),
                '%' when dot > 0 && CSharpFunctions.IsName(inner[..dot]) && CSharpFunctions.IsName(inner[(dot + 1)..]) => new(null, null, inner[..dot], inner[(dot + 1)..]),
                _ => null,
            };

            if (part is null)
            {
                return new([], mark switch
                {
                    '$' when property == CSharpPropertyRead.Registry => "it reads the registry, whose value the build tool's answer does not give",
                    '$' => "it calls a property function, whose value the build tool's answer does not give",
                    '@' => "it names an item list, which makes no one name",
                    _ when CSharpFunctions.IsName(inner) => $"it names the metadata '{inner}' of no item type, which the items its task batches give",
                    _ => "it names an item's metadata in a form the build tool's answer does not give",
                });
            }

            parts.Add(part);
        }

        return new(parts, null);
    }

    /// <summary>What a name is made of, or why its build's answer makes none of it.</summary>
    private sealed record Parsed(IReadOnlyList<Part> Parts, string? Why);

    /// <summary>A part of a name: its text, a property whose value it is, or a metadata of an item type whose value it is.</summary>
    private sealed record Part(string? Text, string? Property, string? Item, string? Metadata);
}
