using System.Text.Json;
using System.Text.Json.Serialization;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// Reads and writes the names a runner prints before a test's own (<see cref="AffectedTest.Groups"/>), a
/// <see langword="null"/> item among them where code makes a name: what that one member declares, and the one list of a
/// record that holds a null item on purpose. Every other list refuses one (<see cref="Configuration.NonNullListConverter"/>),
/// so a lost value is never read in as a name nobody wrote; here a null is the graph's own word for "code makes it".
/// </summary>
internal sealed class AffectedNamesConverter : JsonConverter<IReadOnlyList<string?>>
{
    /// <inheritdoc />
    public override IReadOnlyList<string?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException($"Expected an array of names, found {reader.TokenType}.");
        }

        var names = new List<string?>();

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.EndArray:
                    return names;

                case JsonTokenType.Null:
                    names.Add(null);
                    break;

                case JsonTokenType.String:
                    names.Add(reader.GetString());
                    break;

                default:
                    throw new JsonException($"Expected a name or null, found {reader.TokenType}.");
            }
        }

        throw new JsonException("The list of names is not closed.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, IReadOnlyList<string?> value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);

        writer.WriteStartArray();

        foreach (var name in value)
        {
            if (name is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteStringValue(name);
            }
        }

        writer.WriteEndArray();
    }
}
