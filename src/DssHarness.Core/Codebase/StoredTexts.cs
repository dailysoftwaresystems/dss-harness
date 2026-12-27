using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The texts and the lists of texts of one extract's record, each written once (<see cref="FileExtractJson"/>): a text met
/// again is written as its place among the texts written before it, and a list met again as its place among the lists; so a text every reference repeats (a type's name), a long address, or
/// a list every configuration of one import repeats (Dart's <c>show</c> and <c>hide</c>) costs its length once however often
/// it stands, and read back each is one instance again. A text is known again by being the very text, else by its
/// characters, read once for each instance; a list by being the very list, else by its texts, read once for each instance too.
/// So writing is linear in what the extract holds in memory, the record in what it holds once, and what is written is told by
/// what the extract says alone, never by which of its lists are one object: two extracts that say the same are written the same.
/// </summary>
/// <remarks>
/// Written as JSON, a text is a string the first time it is written and a number - its place, from 0 - each time after; a
/// list of texts is an array the first time and a number each time after. A key is never so written: a property's name and a
/// dictionary's key stay strings. A name written against another's (<see cref="StoredName"/>) keeps its own form, its text
/// plain. No other record of the graph goes through a table. One record holds no other, so tables never nest: one is open on
/// the thread that writes or reads the record, from its converter's first line to its last. A record of the schema before
/// texts were written so was all strings, and reads as it did; one of this schema is refused by a build that reads the
/// earlier schema before any record of it is opened (<see cref="CodeGraphManifest.CurrentSchema"/>).
/// </remarks>
internal sealed class StoredTexts : IDisposable
{
    /// <summary>The table of the record being written or read on this thread.</summary>
    [ThreadStatic]
    private static StoredTexts? _current;

    /// <summary>The options of the outer serializer, each with the table's converters set before its own (<see cref="Open"/>).</summary>
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> _options = new();

    /// <summary>Each instance written, with its place: the very text, known again with no look at its characters.</summary>
    private readonly Dictionary<string, int> _byInstance = new(ReferenceEqualityComparer.Instance);

    /// <summary>Each text written, by its characters, with the place it was first written at.</summary>
    private readonly Dictionary<string, int> _byText = new(StringComparer.Ordinal);

    /// <summary>Each instance of a list written, with its place: the very list, known again with no look at its texts.</summary>
    private readonly Dictionary<IReadOnlyList<string>, int> _lists = new(ReferenceEqualityComparer.Instance);

    /// <summary>Each list written, by its texts, with its place.</summary>
    private readonly Dictionary<IReadOnlyList<string>, int> _byTexts = new(new SameTexts());

    /// <summary>Each text read as a string, in its place.</summary>
    private readonly List<string> _read = [];

    /// <summary>Each list read as an array, in its place.</summary>
    private readonly List<IReadOnlyList<string>> _readLists = [];

    private int _written;
    private int _listsWritten;

    private StoredTexts(JsonSerializerOptions options) => Options = options;

    /// <summary>The options the record is written and read with: the serializer's own, with the table's converters first.</summary>
    public JsonSerializerOptions Options { get; }

    /// <summary>The table of the record being written or read on this thread.</summary>
    private static StoredTexts Current => _current ?? throw new JsonException("a text of an extract's record is written or read outside its record");

    /// <summary>
    /// Opens a table for one record on this thread, to write or read it with <paramref name="options"/>; disposing the table
    /// closes it. The options every record of <paramref name="options"/> is written with are made once: a copy of them with
    /// the table's converters set before their own, so each text and each list of texts of the record goes through the table.
    /// </summary>
    /// <param name="options">The options the serializer gave the record's converter.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static StoredTexts Open(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var inner = _options.GetValue(options, outer =>
        {
            var copy = new JsonSerializerOptions(outer);
            copy.Converters.Insert(0, new Lists());
            copy.Converters.Insert(0, new Texts());
            return copy;
        });

        return _current = new StoredTexts(inner);
    }

    /// <summary>Closes the table of this thread.</summary>
    public void Dispose()
    {
        if (ReferenceEquals(_current, this))
        {
            _current = null;
        }
    }

    /// <summary>
    /// Writes <paramref name="value"/>: as a string where no text written before it is the very one or spells the same, or
    /// where its place would not be shorter; else as that text's place.
    /// </summary>
    private void Write(Utf8JsonWriter writer, string value)
    {
        if ((_byInstance.TryGetValue(value, out var at) || _byText.TryGetValue(value, out at)) && Digits(at) < value.Length + 2)
        {
            _byInstance.TryAdd(value, at);
            writer.WriteNumberValue(at);
            return;
        }

        writer.WriteStringValue(value);
        at = _written++;
        _byInstance.TryAdd(value, at);
        _byText.TryAdd(value, at);
    }

    /// <summary>Reads a text: a string, kept for the place it is written at, or a place, the text kept there.</summary>
    private string Read(ref Utf8JsonReader reader)
        => reader.TokenType switch
        {
            JsonTokenType.String => Kept(reader.GetString() ?? throw new JsonException("a text of the record is null")),
            JsonTokenType.Number => reader.TryGetInt32(out var at) && at >= 0 && at < _read.Count
                ? _read[at]
                : throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"a text is written as its place, {reader.GetDouble().ToString(CultureInfo.InvariantCulture)}, and no text is at that place among the {_read.Count} written before it")),
            _ => throw new JsonException($"a text of the record is written as {reader.TokenType}"),
        };

    /// <summary>Reads a list of texts: an array, each of its texts through the table, or a place, the list kept there.</summary>
    private IReadOnlyList<string> ReadList(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            return reader.TryGetInt32(out var at) && at >= 0 && at < _readLists.Count
                ? _readLists[at]
                : throw new JsonException(string.Create(CultureInfo.InvariantCulture, $"a list of texts is written as its place, {reader.GetDouble().ToString(CultureInfo.InvariantCulture)}, and no list is at that place among the {_readLists.Count} written before it"));
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException($"a list of texts of the record is written as {reader.TokenType}");
        }

        var list = new List<string>();

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            list.Add(reader.TokenType == JsonTokenType.Null ? null! : Read(ref reader));
        }

        _readLists.Add(list);
        return list;
    }

    private string Kept(string text)
    {
        _read.Add(text);
        return text;
    }

    /// <summary>How many digits <paramref name="value"/> is written with.</summary>
    private static int Digits(int value)
        => value < 10 ? 1 : value < 100 ? 2 : value < 1_000 ? 3 : value < 10_000 ? 4 : value < 100_000 ? 5 : value < 1_000_000 ? 6 : value < 10_000_000 ? 7 : value < 100_000_000 ? 8 : value < 1_000_000_000 ? 9 : 10;

    /// <summary>A text of the record: written once, and as its place each time after (<see cref="StoredTexts"/>).</summary>
    private sealed class Texts : JsonConverter<string>
    {
        /// <inheritdoc/>
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Current.Read(ref reader);

        /// <inheritdoc/>
        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => Current.Write(writer, value);

        /// <summary>A key is a key: never a place (<see cref="StoredTexts"/>).</summary>
        public override string ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetString() ?? throw new JsonException("a key of the record is null");

        /// <summary>A key is a key: never a place (<see cref="StoredTexts"/>).</summary>
        public override void WriteAsPropertyName(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WritePropertyName(value);
    }

    /// <summary>A list of texts of the record: written once, its texts each through the table, and as its place each time after (<see cref="StoredTexts"/>).</summary>
    private sealed class Lists : JsonConverter<IReadOnlyList<string>>
    {
        /// <inheritdoc/>
        public override IReadOnlyList<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Current.ReadList(ref reader);

        /// <inheritdoc/>
        public override void Write(Utf8JsonWriter writer, IReadOnlyList<string> value, JsonSerializerOptions options)
        {
            var table = Current;

            if (table._lists.TryGetValue(value, out var at) || table._byTexts.TryGetValue(value, out at))
            {
                table._lists.TryAdd(value, at);
                writer.WriteNumberValue(at);
                return;
            }

            writer.WriteStartArray();

            foreach (var text in value)
            {
                if (text is null)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    table.Write(writer, text);
                }
            }

            writer.WriteEndArray();
            table._lists.Add(value, table._listsWritten);
            table._byTexts.Add(value, table._listsWritten++);
        }
    }

    /// <summary>Two lists of the same texts in the same order.</summary>
    private sealed class SameTexts : IEqualityComparer<IReadOnlyList<string>>
    {
        /// <inheritdoc/>
        public bool Equals(IReadOnlyList<string>? x, IReadOnlyList<string>? y) => ReferenceEquals(x, y) || (x is not null && y is not null && x.Count == y.Count && x.SequenceEqual(y, StringComparer.Ordinal));

        /// <inheritdoc/>
        public int GetHashCode(IReadOnlyList<string> obj)
        {
            var hash = new HashCode();

            foreach (var text in obj)
            {
                hash.Add(text, StringComparer.Ordinal);
            }

            return hash.ToHashCode();
        }
    }
}
