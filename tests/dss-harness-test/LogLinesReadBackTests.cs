using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>
/// Every record the tool keeps as a line of a log is one it reads back: a type the serializer writes and cannot make again
/// fails only as a reader meets its line - a run resumed after a crash - and never as the line is written.
/// </summary>
public sealed partial class LogLinesReadBackTests
{
    private static readonly JsonSerializerOptions Options = JsonStateFile.LineOptions;

    /// <summary>
    /// The records read a line at a time: each a log of changes holds (<see cref="ILoggedLine{TFile}"/>), and each a source
    /// names where it reads a log, or a line, by the one set of options lines are written with. One a converter of its own
    /// reads whole, as an extract's, has no members to fill in here: its form is that converter's rows'.
    /// </summary>
    private static List<Type> Lines { get; } =
    [
        .. ArchitectureTests.CoreTypes
            .Where(type => type is { IsAbstract: false, IsInterface: false } && type.GetInterfaces().Any(held => held.IsGenericType && held.GetGenericTypeDefinition() == typeof(ILoggedLine<>)))
            .Concat(ArchitectureTests.SourcesUnderSrc()
                .SelectMany(source => source.Lines
                    .SelectMany(line => ReadAsLines().Matches(line))
                    .Select(read => read.Groups["type"].Value.Split('.')[^1])
                    .Distinct(StringComparer.Ordinal)
                    .SelectMany(name => Named(name, source.Lines))))
            .Distinct()
            .Where(type => Options.GetTypeInfo(type).Kind != JsonTypeInfoKind.None)
            .OrderBy(type => type.FullName, StringComparer.Ordinal),
    ];

    /// <summary>
    /// The type a source whose lines are <paramref name="lines"/> names <paramref name="name"/>: the one of the name; of
    /// several, the one within a type the source declares, or else within none.
    /// </summary>
    private static IEnumerable<Type> Named(string name, IReadOnlyList<string> lines)
    {
        var named = ArchitectureTests.CoreTypes.Where(type => type.Name == name && !type.IsGenericType).ToList();
        var own = named.Where(type => type.DeclaringType is { } within && lines.Any(line => Regex.IsMatch(line, $@"\b(?:class|record|struct) {Regex.Escape(within.Name)}\b", RegexOptions.CultureInvariant))).ToList();

        return named.Count < 2 ? named : own.Count > 0 ? own : named.Where(type => type.DeclaringType is null);
    }

    /// <summary>
    /// Each such record, every member of it filled in and at any depth of what it holds, is read from its line and written
    /// again as it was: no member is lost, and none is one its type cannot be made by. Red where a member the record is made
    /// by is one no line holds, as an outcome's printed lines were.
    /// </summary>
    [Fact]
    public void EveryRecordKeptAsALine_IsReadBackAsItWasWritten()
    {
        var wrong = new List<string>();

        foreach (var (type, sample) in Lines.SelectMany(type => Samples(type).Select(sample => (type, sample))))
        {
            try
            {
                var read = JsonSerializer.Deserialize(sample.ToJsonString(Options), type, Options);

                wrong.AddRange(Lost(sample, JsonSerializer.SerializeToNode(read, type, Options), type.Name));
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or ArgumentException)
            {
                wrong.Add($"{type.FullName}: {ex.Message} of {sample.ToJsonString(Options)}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
        Assert.Contains(typeof(DssHarness.Core.Runners.RunSegmentChange), Lines);
        Assert.Contains(typeof(DssHarness.Core.Execution.RunLogLine), Lines);
        Assert.Contains(typeof(DssHarness.Core.Agents.AgentEvent), Lines);
        Assert.Contains(typeof(EntryLogHead), Lines);
    }

    /// <summary>A line of <paramref name="type"/> with every member filled in; one for each record it may be, where it may be several.</summary>
    private static IEnumerable<JsonNode> Samples(Type type)
        => Options.GetTypeInfo(type).PolymorphismOptions is { } several
            ? several.DerivedTypes.Select(derived => Derived(several, derived, []))
            : [Object(Options.GetTypeInfo(type), [])];

    private static JsonObject Derived(JsonPolymorphismOptions several, JsonDerivedType derived, IReadOnlyList<Type> around)
    {
        var made = new JsonObject { [several.TypeDiscriminatorPropertyName] = JsonSerializer.SerializeToNode(derived.TypeDiscriminator) };

        foreach (var (name, value) in Object(Options.GetTypeInfo(derived.DerivedType), around).ToList())
        {
            made[name] = value?.DeepClone();
        }

        return made;
    }

    private static JsonObject Object(JsonTypeInfo info, IReadOnlyList<Type> around)
    {
        var made = new JsonObject();

        // A member read as well as written, by the serializer's own form of it: one of a form of its own is its converter's
        // rows', and is filled in here, as that converter writes it, only where the record cannot be made without it.
        foreach (var member in info.Properties.Where(member => member is { Get: not null, IsExtensionData: false } && (member.Set is not null || member.AssociatedParameter is not null)))
        {
            var value = member.CustomConverter is not { } own ? Sample(member.PropertyType, [.. around, info.Type])
                : member.AssociatedParameter is { HasDefaultValue: false } ? JsonSerializer.SerializeToNode(Plain(member.PropertyType), member.PropertyType, new JsonSerializerOptions(Options) { Converters = { own } })
                : null;

            if (value is not null)
            {
                made[member.Name] = value;
            }
        }

        return Taken(info, made) ? made : made.Select(member => Without(made, member.Key)).FirstOrDefault(less => Taken(info, less)) ?? made;
    }

    /// <summary>
    /// Whether the record's own rule takes these members together: one that says why it was not read or what newer form it is
    /// of, never both, is filled in with one of the two - each form of it is its own rows'.
    /// </summary>
    private static bool Taken(JsonTypeInfo info, JsonObject made)
    {
        try
        {
            _ = JsonSerializer.Deserialize(made.ToJsonString(Options), info);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            // What the row itself says, of the whole line.
            return true;
        }
    }

    private static JsonObject Without(JsonObject made, string member)
    {
        var less = (JsonObject)made.DeepClone();
        less.Remove(member);

        return less;
    }

    /// <summary>A value of <paramref name="type"/> that is none a write leaves out; null where the type holds itself, or is of a form its own converter alone knows.</summary>
    private static JsonNode? Sample(Type type, IReadOnlyList<Type> around)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        if (type.IsEnum)
        {
            return JsonSerializer.SerializeToNode(Enum.GetValues(type).Cast<object>().Last(), type, Options);
        }

        if (Plain(type) is { } plain)
        {
            return JsonSerializer.SerializeToNode(plain, Options);
        }

        var info = Options.GetTypeInfo(type);

        return info.Kind switch
        {
            JsonTypeInfoKind.Enumerable => Sample(info.ElementType!, around) is { } item ? new JsonArray(item) : new JsonArray(),
            JsonTypeInfoKind.Dictionary => info.KeyType == typeof(string) && Sample(info.ElementType!, around) is { } held ? new JsonObject { ["a"] = held } : new JsonObject(),
            JsonTypeInfoKind.Object when around.Contains(type) => null,
            JsonTypeInfoKind.Object when info.PolymorphismOptions is { DerivedTypes: [var first, ..] } several => around.Contains(first.DerivedType) ? null : Derived(several, first, [.. around, type]),
            JsonTypeInfoKind.Object => Object(info, around),
            _ => null,
        };
    }

    /// <summary>A value of <paramref name="type"/> where it is one a line holds as one plain value; null where it is not.</summary>
    private static object? Plain(Type type)
        => type == typeof(string) ? "a"
            : type == typeof(bool) ? true
            : type == typeof(double) ? 1.5
            : type == typeof(decimal) ? 1.5m
            : type == typeof(int) ? 1
            : type == typeof(long) ? 1L
            : type == typeof(DateTimeOffset) ? new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero)
            : type == typeof(DateTime) ? new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc)
            : type == typeof(TimeSpan) ? TimeSpan.FromSeconds(1.5)
            : type == typeof(JsonObject) || type == typeof(JsonNode) || type == typeof(JsonElement) ? new JsonObject { ["a"] = 1 }
            : type == typeof(JsonArray) ? new JsonArray(1)
            : null;

    /// <summary>What <paramref name="written"/> does not hold as <paramref name="sample"/> does, by where in the line it is.</summary>
    private static IEnumerable<string> Lost(JsonNode? sample, JsonNode? written, string at)
        => (sample, written) switch
        {
            (JsonObject from, JsonObject to) => from.SelectMany(member => Lost(member.Value, to[member.Key], $"{at}.{member.Key}")),
            (JsonArray from, JsonArray to) when from.Count == to.Count => from.Zip(to).SelectMany((pair, index) => Lost(pair.First, pair.Second, $"{at}[{index}]")),
            _ => JsonNode.DeepEquals(sample, written) ? [] : [$"{at}: '{sample?.ToJsonString()}' was written again as '{written?.ToJsonString()}'"],
        };

    [GeneratedRegex(@"\b(?:EachOfLog|ReadLog|EachOfOpenLog)<(?<type>[\w.]+)>|\bDeserialize<(?<type>[\w.]+)>\([^;]*\bLine(?:Options|Reading)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ReadAsLines();
}
