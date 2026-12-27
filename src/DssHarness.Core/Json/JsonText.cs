using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DssHarness.Core.Json;

/// <summary>
/// A text of JSON read whole: what <see cref="JsonDepth.ParseDocument(string, JsonDocumentOptions)"/> makes of one, where
/// .NET's <see cref="JsonDocument"/> looks back over everything a list or an object holds as each closes, in time that grows
/// with the square of the depth. Each value is a row that names where it stands, and where the value after it does, so
/// the reading is linear in the text at any depth and holds the text once. Read as .NET's own is: a text is decoded when it
/// is asked for, a number is as it was written, and of a name written twice the last answers.
/// </summary>
public sealed class JsonText
{
    private readonly ReadOnlyMemory<byte> _utf8;
    private readonly List<Row> _rows;

    /// <summary>Reads <paramref name="utf8Json"/>, every token of it checked, a counted step each.</summary>
    /// <param name="utf8Json">The text's bytes, left as they are while it is used.</param>
    /// <param name="options">Whether comments and trailing commas are let by.</param>
    /// <exception cref="JsonException">It is no JSON, or a string of it is no Unicode text, whichever comes first.</exception>
    internal JsonText(ReadOnlyMemory<byte> utf8Json, JsonReaderOptions options)
    {
        _utf8 = utf8Json;

        var rows = new List<Row>();
        var open = new Stack<int>();
        var reader = new Utf8JsonReader(utf8Json.Span, options);

        while (reader.Read())
        {
            Work.Json();
            JsonDepth.Checked(ref reader);

            var start = (int)reader.TokenStartIndex;

            if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
            {
                var closed = open.Pop();
                rows[closed] = rows[closed] with { End = start + 1, Next = rows.Count };
                continue;
            }

            if (reader.TokenType is not JsonTokenType.PropertyName && open.TryPeek(out var holder))
            {
                rows[holder] = rows[holder] with { Count = rows[holder].Count + 1 };
            }

            // A string's token is told without its quotes.
            var length = reader.ValueSpan.Length + (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName ? 2 : 0);
            rows.Add(new Row(reader.TokenType, start, start + length, rows.Count + 1, 0));

            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
            {
                open.Push(rows.Count - 1);
            }
        }

        _rows = rows;
    }

    /// <summary>The text's one value.</summary>
    public JsonPart RootElement => new(this, 0);

    /// <summary><paramref name="value"/>, a value the serializer read as a member of a record, as a part of a text of its own.</summary>
    /// <param name="value">The value; one of a file that holds comments and trailing commas may hold them too.</param>
    public static JsonPart Of(JsonElement value)
        => value.ValueKind == JsonValueKind.Undefined
            ? default
            : JsonDepth.ParseDocument(value.GetRawText(), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).RootElement;

    /// <summary>The row at <paramref name="at"/>.</summary>
    internal Row At(int at) => _rows[at];

    /// <summary>What stands at <paramref name="row"/>, as it is written.</summary>
    internal ReadOnlySpan<byte> Written(Row row) => _utf8.Span[row.Start..row.End];

    /// <summary>
    /// One value or member's name of a text: what it is, where it stands, the row after it and everything it holds, and how many
    /// members or items it holds. A member is its name's row, then its value's.
    /// </summary>
    internal readonly record struct Row(JsonTokenType Token, int Start, int End, int Next, int Count);
}

/// <summary>
/// A value of a text of JSON (<see cref="JsonText"/>), asked as .NET's <see cref="JsonElement"/> is, and answering as it does:
/// a value asked for what it is not throws an <see cref="InvalidOperationException"/>, a member that is not there a
/// <see cref="KeyNotFoundException"/>.
/// </summary>
public readonly struct JsonPart
{
    private readonly JsonText? _text;
    private readonly int _at;

    internal JsonPart(JsonText text, int at) => (_text, _at) = (text, at);

    /// <summary>What it is; <see cref="JsonValueKind.Undefined"/> where it is of no text.</summary>
    public JsonValueKind ValueKind => _text?.At(_at).Token switch
    {
        null => JsonValueKind.Undefined,
        JsonTokenType.StartObject => JsonValueKind.Object,
        JsonTokenType.StartArray => JsonValueKind.Array,
        JsonTokenType.String => JsonValueKind.String,
        JsonTokenType.Number => JsonValueKind.Number,
        JsonTokenType.True => JsonValueKind.True,
        JsonTokenType.False => JsonValueKind.False,
        _ => JsonValueKind.Null,
    };

    /// <summary>The item at <paramref name="index"/> of a list, found by going past those before it, each a counted step: a list asked for many of its items is gone through (<see cref="EnumerateArray"/>).</summary>
    /// <param name="index">The item's place, from 0.</param>
    public JsonPart this[int index]
    {
        get
        {
            if (index < 0 || index >= GetArrayLength())
            {
                throw new IndexOutOfRangeException();
            }

            var at = _at + 1;

            for (var before = 0; before < index; before++)
            {
                Work.Json();
                at = _text!.At(at).Next;
            }

            return new JsonPart(_text!, at);
        }
    }

    /// <summary>How many items a list holds.</summary>
    public int GetArrayLength() => RowOf(JsonTokenType.StartArray, "a list").Count;

    /// <summary>How many members an object holds, one its text writes twice twice.</summary>
    public int GetPropertyCount() => RowOf(JsonTokenType.StartObject, "an object").Count;

    /// <summary>A list's items, in order.</summary>
    public IEnumerable<JsonPart> EnumerateArray()
    {
        var row = RowOf(JsonTokenType.StartArray, "a list");
        return Items(_text!, _at + 1, row.Next);

        static IEnumerable<JsonPart> Items(JsonText text, int from, int end)
        {
            for (var at = from; at < end; at = text.At(at).Next)
            {
                yield return new JsonPart(text, at);
            }
        }
    }

    /// <summary>An object's members, in order, one its text writes twice twice.</summary>
    public IEnumerable<JsonMember> EnumerateObject()
    {
        var row = RowOf(JsonTokenType.StartObject, "an object");
        return Members(_text!, _at + 1, row.Next);

        static IEnumerable<JsonMember> Members(JsonText text, int from, int end)
        {
            for (var at = from; at < end; at = text.At(at + 1).Next)
            {
                yield return new JsonMember(text, at);
            }
        }
    }

    /// <summary>The object's member named <paramref name="name"/>, the last of them where it is written twice.</summary>
    /// <param name="name">The name.</param>
    /// <param name="value">The member's value.</param>
    public bool TryGetProperty(string name, out JsonPart value)
    {
        ArgumentNullException.ThrowIfNull(name);

        var row = RowOf(JsonTokenType.StartObject, "an object");
        var sought = Encoding.UTF8.GetBytes(name);
        value = default;
        var found = false;

        for (var at = _at + 1; at < row.Next; at = _text!.At(at + 1).Next)
        {
            var written = _text!.Written(_text.At(at))[1..^1];

            if (written.Contains((byte)'\\') ? string.Equals(TextAt(_text, at), name, StringComparison.Ordinal) : written.SequenceEqual(sought))
            {
                (value, found) = (new JsonPart(_text, at + 1), true);
            }
        }

        return found;
    }

    /// <summary>The object's member named <paramref name="name"/> (<see cref="TryGetProperty"/>).</summary>
    /// <param name="name">The name.</param>
    /// <exception cref="KeyNotFoundException">It has none.</exception>
    public JsonPart GetProperty(string name)
        => TryGetProperty(name, out var value) ? value : throw new KeyNotFoundException($"the object has no member '{name}'");

    /// <summary>The text a string is; <see langword="null"/> of JSON's null.</summary>
    public string? GetString() => ValueKind == JsonValueKind.Null ? null : TextOf(RowOf(JsonTokenType.String, "a text"));

    /// <summary>Whether it is true.</summary>
    public bool GetBoolean() => ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw Otherwise("true or false"),
    };

    /// <summary>A number as a whole one of 32 bits.</summary>
    /// <param name="value">The number.</param>
    public bool TryGetInt32(out int value) => Number().TryGetInt32(out value);

    /// <summary>A number as a whole one of 64 bits.</summary>
    /// <param name="value">The number.</param>
    public bool TryGetInt64(out long value) => Number().TryGetInt64(out value);

    /// <summary>A number as the nearest a double holds.</summary>
    /// <param name="value">The number.</param>
    public bool TryGetDouble(out double value) => Number().TryGetDouble(out value);

    /// <summary>A number as a decimal.</summary>
    /// <param name="value">The number.</param>
    public bool TryGetDecimal(out decimal value) => Number().TryGetDecimal(out value);

    /// <summary>A number as a whole one of 32 bits.</summary>
    /// <exception cref="FormatException">It is none.</exception>
    public int GetInt32() => TryGetInt32(out var value) ? value : throw NoSuch("a whole number of 32 bits");

    /// <summary>A number as a whole one of 64 bits.</summary>
    /// <exception cref="FormatException">It is none.</exception>
    public long GetInt64() => TryGetInt64(out var value) ? value : throw NoSuch("a whole number of 64 bits");

    /// <summary>A number as the nearest a double holds.</summary>
    /// <exception cref="FormatException">It is none.</exception>
    public double GetDouble() => TryGetDouble(out var value) ? value : throw NoSuch("a number a double holds");

    /// <summary>The moment a string says, in ISO 8601.</summary>
    /// <exception cref="FormatException">It says none.</exception>
    public DateTimeOffset GetDateTimeOffset()
    {
        _ = RowOf(JsonTokenType.String, "a text");
        var reader = new Utf8JsonReader(Written, JsonDepth.Reader);
        reader.Read();
        return reader.GetDateTimeOffset();
    }

    /// <summary>The value as its text writes it.</summary>
    public string GetRawText() => Encoding.UTF8.GetString(Written);

    /// <summary>The value as .NET says one: a text as itself, any other as its text writes it.</summary>
    public override string ToString() => ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => string.Empty,
        JsonValueKind.String => GetString()!,
        JsonValueKind.True => bool.TrueString,
        JsonValueKind.False => bool.FalseString,
        _ => GetRawText(),
    };

    /// <summary>Writes the value into <paramref name="writer"/>, spaced as the writer spaces, going down on no stack.</summary>
    /// <param name="writer">What it is written into.</param>
    public void WriteTo(Utf8JsonWriter writer) => JsonDepth.Write(writer, JsonDepth.ParseUtf8(Written, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }));

    /// <summary>The value read as a <paramref name="type"/> is.</summary>
    /// <param name="type">The type.</param>
    /// <param name="options">The options it is read with.</param>
    public object? Deserialize(Type type, JsonSerializerOptions options) => JsonSerializer.Deserialize(Written, type, options);

    /// <summary>The value read as a <typeparamref name="T"/> is.</summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <param name="options">The options it is read with.</param>
    public T? Deserialize<T>(JsonSerializerOptions options) => JsonSerializer.Deserialize<T>(Written, options);

    /// <summary>The bytes the value is written as.</summary>
    private ReadOnlySpan<byte> Written => _text is { } text ? text.Written(text.At(_at)) : throw Otherwise("a value");

    /// <summary>The text of the string or member's name at <paramref name="at"/>, its escapes read.</summary>
    internal static string TextAt(JsonText text, int at) => TextOf(text.Written(text.At(at)));

    private string TextOf(JsonText.Row row) => TextOf(_text!.Written(row));

    private static string TextOf(ReadOnlySpan<byte> written)
    {
        var reader = new Utf8JsonReader(written, JsonDepth.Reader);
        reader.Read();
        return reader.GetString()!;
    }

    /// <summary>A reader on the number it is.</summary>
    private Utf8JsonReader Number()
    {
        _ = RowOf(JsonTokenType.Number, "a number");
        var reader = new Utf8JsonReader(Written, JsonDepth.Reader);
        reader.Read();
        return reader;
    }

    private JsonText.Row RowOf(JsonTokenType token, string what)
        => _text?.At(_at) is { } row && row.Token == token ? row : throw Otherwise(what);

    private InvalidOperationException Otherwise(string what)
        => new(string.Create(CultureInfo.InvariantCulture, $"the JSON value is {ValueKind}, asked for as {what}"));

    private FormatException NoSuch(string what) => new($"the JSON number {GetRawText()} is not {what}");
}

/// <summary>A member of an object of a text of JSON (<see cref="JsonPart.EnumerateObject"/>).</summary>
public readonly struct JsonMember
{
    private readonly JsonText _text;
    private readonly int _at;

    internal JsonMember(JsonText text, int at) => (_text, _at) = (text, at);

    /// <summary>The member's name, its escapes read.</summary>
    public string Name => JsonPart.TextAt(_text, _at);

    /// <summary>The member's value.</summary>
    public JsonPart Value => new(_text, _at + 1);
}
