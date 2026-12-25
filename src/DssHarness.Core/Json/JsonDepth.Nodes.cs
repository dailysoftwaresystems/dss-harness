using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DssHarness.Core.Json;

/// <summary>How a node is made of what a reader reads: bottom up, on the heap, in time linear in the text at any depth.</summary>
public static partial class JsonDepth
{
    /// <summary>
    /// How a document another program or a person wrote for a program of their own is read - a project's <c>package.json</c>, a
    /// runner's report: at any depth, the last member of a name an object writes twice standing, as JavaScript keeps it. Every
    /// other node is read with a name written twice refused, for nothing says which of the two its writer meant.
    /// </summary>
    public static JsonDocumentOptions LastStands => Document with { AllowDuplicateProperties = true };

    /// <summary>The value <paramref name="reader"/> stands on, as a node, the reader left on its last token: what a converter that reads one asks.</summary>
    /// <param name="reader">The reader, on the value's first token.</param>
    /// <exception cref="JsonException">It is no JSON, a string of it is no Unicode text, or an object of it writes a name twice.</exception>
    internal static JsonNode? NodeAt(ref Utf8JsonReader reader) => Made(ref reader, OwnOptions, lastStands: false);

    /// <summary>
    /// The value <paramref name="reader"/> stands on, as a node, the reader left on the value's last token. Two passes over its
    /// tokens, a counted step each: the first checks each, and lays every value that is no list or object one after another in
    /// one flat document, which .NET parses in time linear in its length; the second makes each list and object, and gives each
    /// node to its holder once everything under it is made, while the holder has no parent of its own yet - .NET looks up the
    /// parents of a holder for a cycle at each, which makes a document read from the top down cost the square of its depth.
    /// </summary>
    /// <param name="reader">The reader, on the value's first token; one that reads as deep as the value nests.</param>
    /// <param name="own">The options every node is given, so none asks its parent for them.</param>
    /// <param name="lastStands">Whether the last member of a name written twice stands (<see cref="LastStands"/>); refused otherwise.</param>
    /// <exception cref="JsonException">It is no JSON, a string of it is no Unicode text, or an object of it writes a name twice.</exception>
    private static JsonNode? Made(ref Utf8JsonReader reader, JsonNodeOptions own, bool lastStands)
    {
        // A copy reads the value first: the reader given still stands on its first token for the second pass.
        var values = ValuesOf(reader).EnumerateArray();

        // Each list and object begun and not ended, with the name it goes under where an object holds it.
        var open = new Stack<(JsonNode Holder, string? Name)>();
        string? name = null;

        while (true)
        {
            Work.Json();
            JsonNode? made;

            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    name = TextOf(ref reader)!;

                    if (!lastStands && ((JsonObject)open.Peek().Holder).ContainsKey(name))
                    {
                        throw new JsonNameTwiceException(name);
                    }

                    reader.Read();
                    continue;

                case JsonTokenType.StartObject or JsonTokenType.StartArray:
                    open.Push((reader.TokenType is JsonTokenType.StartObject ? new JsonObject(own) : new JsonArray(own), name));
                    reader.Read();
                    continue;

                case JsonTokenType.EndObject or JsonTokenType.EndArray:
                    (made, name) = open.Pop();
                    break;

                case JsonTokenType.Null:
                    made = null;
                    break;

                default:
                    values.MoveNext();
                    made = JsonValue.Create(values.Current, own);
                    break;
            }

            if (!open.TryPeek(out var under))
            {
                return made;
            }

            if (under.Holder is JsonObject members)
            {
                members[name!] = made;
            }
            else
            {
                ((JsonArray)under.Holder).Add(made);
            }

            reader.Read();
        }
    }

    /// <summary>
    /// Every text, number, true and false of the value <paramref name="reader"/> stands on, in the order they stand, each as it
    /// is written: one list, so all of them are held by one document one level deep, however deep the value nests. Each token
    /// of the value is checked as it is read.
    /// </summary>
    /// <param name="reader">A copy of the reader, on the value's first token.</param>
    /// <exception cref="JsonException">The value is no JSON, or a string of it is no Unicode text, whichever comes first.</exception>
    private static JsonElement ValuesOf(Utf8JsonReader reader)
    {
        var depth = reader.CurrentDepth;
        var flat = new ArrayBufferWriter<byte>();
        var opens = (byte)'[';

        while (true)
        {
            Work.Json();

            Checked(ref reader);

            if (reader.TokenType is JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False)
            {
                flat.Write([opens]);
                opens = (byte)',';

                // A string's token is told without its quotes, its escapes as they are written.
                ReadOnlySpan<byte> quote = reader.TokenType is JsonTokenType.String ? "\""u8 : [];
                flat.Write(quote);

                flat.Write(reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan);
                flat.Write(quote);
            }

            // A list or an object closes at the depth it opened at, and everything within stands deeper.
            if (reader.CurrentDepth == depth && reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
            {
                break;
            }

            reader.Read();
        }

        flat.Write(opens == '[' ? "[]"u8 : "]"u8);
        return JsonElement.Parse(flat.WrittenSpan);
    }

    /// <summary>
    /// <paramref name="node"/> read as the record <typeparamref name="T"/> is, as the serializer reads its text: written by
    /// <see cref="Write"/>, where the framework's own reading of a node writes it one call per level. What the record's shape
    /// does not hold is read past, or refused, as the options say, at any depth.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="node">The node; <see langword="null"/> for JSON's null.</param>
    /// <param name="options">The options the record is read with.</param>
    /// <exception cref="JsonException">The node is no such record.</exception>
    public static T? ReadAs<T>(this JsonNode? node, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var text = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(text, Writer))
        {
            Write(writer, node, options);
        }

        return JsonSerializer.Deserialize<T>(text.WrittenSpan, options);
    }

    /// <summary>
    /// <paramref name="value"/> as a node, as the serializer writes it: made by <see cref="ParseUtf8"/>, where the framework's
    /// own makes each node's children as they are first asked for, looking up every parent at each.
    /// </summary>
    /// <typeparam name="T">What <paramref name="value"/> is written as.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="options">The options it is written with; its node finds a name in any case where these do.</param>
    public static JsonNode? ToNode<T>(T value, JsonSerializerOptions options) => ToNode(value, typeof(T), options);

    /// <summary><paramref name="value"/> as a node (<see cref="ToNode{T}"/>), written as a <paramref name="type"/> is.</summary>
    /// <param name="value">The value.</param>
    /// <param name="type">What it is written as.</param>
    /// <param name="options">The options it is written with; its node finds a name in any case where these do.</param>
    public static JsonNode? ToNode(object? value, Type type, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return Node(JsonSerializer.SerializeToUtf8Bytes(value, type, options), LastStands, OwnOf(options));
    }

    /// <summary>
    /// The levels a text nests within which .NET's own node is taken: its own default depth. Such a node holds the text once and
    /// makes each list and object as it is first asked for, so what asks for a few members of a large text pays for those
    /// alone; its square of the depth is then at most this many looks a token, which is linear in the text.
    /// </summary>
    private const int Shallow = 64;

    /// <summary>
    /// The node the UTF-8 JSON <paramref name="utf8Json"/> is, whole: nothing stands after its one value. Every token is checked
    /// first; a text that nests no deeper than <see cref="Shallow"/> is then .NET's to make, and one that nests deeper, or writes
    /// a name twice, is made here (<see cref="Made"/>). Which of the two made it no reader can tell.
    /// </summary>
    private static JsonNode? Node(ReadOnlySpan<byte> utf8Json, JsonDocumentOptions options, JsonNodeOptions own)
    {
        var reading = Reader with { CommentHandling = options.CommentHandling, AllowTrailingCommas = options.AllowTrailingCommas };

        if (DeepestOf(utf8Json, reading) <= Shallow)
        {
            try
            {
                return JsonNode.Parse(utf8Json, own, options with { MaxDepth = Unbounded, AllowDuplicateProperties = false });
            }
            catch (JsonException)
            {
                // Every token read, so an object writes a name twice, which the reading below refuses by its name, or lets by.
            }
        }

        var reader = new Utf8JsonReader(utf8Json, reading);

        reader.Read();
        var node = Made(ref reader, own, options.AllowDuplicateProperties);
        reader.Read();

        return node;
    }

    /// <summary>How deep the JSON <paramref name="utf8Json"/> nests, every token of it read, a counted step each, and every string of it checked.</summary>
    /// <exception cref="JsonException">It is no JSON, or a string of it is no Unicode text, whichever comes first.</exception>
    private static int DeepestOf(ReadOnlySpan<byte> utf8Json, JsonReaderOptions reading)
    {
        var reader = new Utf8JsonReader(utf8Json, reading);
        var deepest = 0;

        while (reader.Read())
        {
            Work.Json();

            Checked(ref reader);

            // A list or an object is told at the depth it stands at, one less than what it holds.
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                deepest = Math.Max(deepest, reader.CurrentDepth + 1);
            }
        }

        return deepest;
    }

    /// <summary>The options of the nodes a serializer of <paramref name="options"/> makes: whether each finds a name in any case.</summary>
    private static JsonNodeOptions OwnOf(JsonSerializerOptions options) => new() { PropertyNameCaseInsensitive = options.PropertyNameCaseInsensitive };

    /// <summary>
    /// Writes each node a record holds by <see cref="Write"/> and reads each by <see cref="Made"/>, where the serializer's own
    /// go one call per level: what <see cref="Serializer"/> gives every options it makes.
    /// </summary>
    private static class Nodes
    {
        /// <summary>The converter of every node: of the type a record holds it as, or of a node of any.</summary>
        public static JsonConverterFactory Held { get; } = new Factory(onOneLine: false);

        /// <summary>The same, each node a record holds written on one line, whatever the record is written as; one that is the document itself as any other.</summary>
        public static JsonConverterFactory HeldOnOneLine { get; } = new Factory(onOneLine: true);

        private sealed class Factory(bool onOneLine) : JsonConverterFactory
        {
            public override bool CanConvert(Type typeToConvert)
                => typeToConvert == typeof(JsonNode) || typeToConvert == typeof(JsonObject) || typeToConvert == typeof(JsonArray);

            public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
                => typeToConvert == typeof(JsonObject) ? new Of<JsonObject>(JsonTokenType.StartObject, onOneLine, JsonMetadataServices.JsonObjectConverter)
                    : typeToConvert == typeof(JsonArray) ? new Of<JsonArray>(JsonTokenType.StartArray, onOneLine, JsonMetadataServices.JsonArrayConverter)
                    : new Of<JsonNode>(null, onOneLine, JsonMetadataServices.JsonNodeConverter);
        }

        /// <summary>The converter of a node held as a <typeparamref name="T"/>.</summary>
        /// <typeparam name="T">The node.</typeparam>
        /// <param name="begins">The token one begins with; null where any does.</param>
        /// <param name="onOneLine">Whether it is written on one line within a record written indented.</param>
        /// <param name="refusing">The framework's own, which refuses a value of another kind in its words.</param>
        private sealed class Of<T>(JsonTokenType? begins, bool onOneLine, JsonConverter<T?> refusing) : JsonConverter<T>
            where T : JsonNode
        {
            public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
                => begins is { } token && token != reader.TokenType
                    ? refusing.Read(ref reader, typeToConvert, options)
                    : (T?)Made(ref reader, OwnOf(options), options.AllowDuplicateProperties);

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
            {
                // A node that is the whole document - a report - is written as its options say: a person reads it by its lines.
                if (onOneLine && writer.Options.Indented && writer.CurrentDepth > 0)
                {
                    writer.WriteRawValue(Written(value, options, indented: false).WrittenSpan, skipInputValidation: true);
                    return;
                }

                JsonDepth.Write(writer, value, options);
            }
        }
    }
}

/// <summary>An object of a document writes a name twice, and nothing says which of the two its writer meant: a break of the document as any other.</summary>
/// <param name="name">The name.</param>
internal sealed class JsonNameTwiceException(string name) : JsonException($"'{name}' is written twice; write it once");
