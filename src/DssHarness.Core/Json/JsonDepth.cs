using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DssHarness.Core.Json;

/// <summary>
/// The one owner of how deep JSON is read and written: at any depth. Left to itself, System.Text.Json reads 64 levels of
/// nesting and writes 1,000, and refuses a document past either for its depth alone - a number no standard sets (RFC 8259
/// §9 leaves it to the reader) - so an agent's answer, a page from the web or a record nested deeper would be refused, or
/// thrown on, though nothing in it is wrong. Every reading and every writing of JSON takes its options from here. It is
/// the one owner too of what a string of JSON that is no Unicode text is (<see cref="TextOf"/>), and of where the first
/// such string of a text stands (<see cref="NoUnicodeIn"/>); and every document and node of JSON is made here
/// (<see cref="ParseDocument(string, JsonDocumentOptions)"/>, <see cref="ParseValue"/>, <see cref="ParseNode"/>,
/// <see cref="ParseUtf8"/>, <see cref="ParseStream"/>), so none holds such a string to throw on where it is used.
/// </summary>
/// <remarks>
/// <para>
/// What .NET 10 does with these options, measured of documents 100,000 deep on a thread of a megabyte's stack. The
/// <see cref="Utf8JsonReader"/> reads one in time linear in its length, keeping its nesting on the heap. A
/// <see cref="JsonDocument"/> is parsed on the heap too, never the stack, but it finds where each array or object it closes
/// began by looking back over every row after that start, so a document nested n deep is parsed in time quadratic in n:
/// seconds at 100,000 deep. Going down its <see cref="JsonElement"/>s, their raw text, their clone, and their writing
/// through a <see cref="Utf8JsonWriter"/> of <see cref="Writer"/> are iterative; <see cref="JsonElement.DeepEquals"/> goes
/// one call per level and throws an <see cref="InsufficientExecutionStackException"/> on such a document, so it is kept
/// out of the deep path.
/// </para>
/// <para>
/// A <see cref="JsonNode"/> read from text stands on a <see cref="JsonDocument"/> and makes each node's children only when
/// they are first asked for. A node made with no options asks its parent for them, and that parent its own, one call per
/// level up, so going down a document so read overflows the stack at 100,000 deep: <see cref="ParseNode"/> gives every
/// node its options, and no node asks. Each child .NET makes is checked for a cycle by a walk up its parents, so making
/// the nodes of a chain n deep takes time quadratic in n, though no stack. <see cref="JsonNode.GetPath"/>,
/// <see cref="JsonNode.DeepEquals"/>, and <see cref="JsonNode.DeepClone"/>, <see cref="JsonNode.ToJsonString"/> and
/// <see cref="JsonNode.WriteTo"/> of a node whose children have been made, go one call per level and end the process with
/// a stack overflow at 100,000 deep - no catch stops one - so they too are kept out of the deep path: a place's path is
/// spelt by <see cref="JsonPlace.Path"/>, which walks up in a loop, and a node whose children were never made is written
/// from its document, iteratively.
/// </para>
/// <para>
/// The serializer reads a <see cref="JsonElement"/>, a <see cref="JsonDocument"/> or a <see cref="JsonNode"/> as those
/// read themselves, and writes with the depth of its options. A typed shape it reads one call per level, unguarded: a shape
/// nested 100,000 deep ends the process with a stack overflow whatever its options say, so a document whose depth is not
/// its type's own is read as a <see cref="JsonElement"/> or a <see cref="JsonNode"/> and gone down by
/// <see cref="JsonWalk"/>.
/// </para>
/// </remarks>
public static class JsonDepth
{
    /// <summary>
    /// The depth every option here is given: the largest .NET takes, so no document is refused for its depth - a nesting
    /// as deep would need more text than one string or document can hold.
    /// </summary>
    public const int Unbounded = int.MaxValue;

    /// <summary>The nodes <see cref="ParseNode"/> makes are given options of their own, so none asks its parent for them.</summary>
    private static readonly JsonNodeOptions Nodes = new();

    /// <summary>
    /// How a <see cref="Utf8JsonReader"/> reads: at any depth. Each use is a copy of its own, so a reader that also skips
    /// comments says so with <c>JsonDepth.Reader with { CommentHandling = JsonCommentHandling.Skip }</c>.
    /// </summary>
    public static JsonReaderOptions Reader => new() { MaxDepth = Unbounded };

    /// <summary>How a <see cref="JsonDocument"/> and a <see cref="JsonNode"/> are read from text: at any depth, each use a copy of its own.</summary>
    public static JsonDocumentOptions Document => new() { MaxDepth = Unbounded };

    /// <summary>
    /// How a <see cref="Utf8JsonWriter"/> writes: at any depth, each use a copy of its own - a writer left to itself
    /// refuses to open the 1,001st level, so a document read whole could not be written back.
    /// </summary>
    public static JsonWriterOptions Writer => new() { MaxDepth = Unbounded };

    /// <summary>
    /// A copy of <paramref name="options"/> that reads and writes at any depth. The options given are left as they are:
    /// they may be read-only already, or shared, as <see cref="JsonSerializerOptions.Default"/> is.
    /// </summary>
    /// <param name="options">The options to copy: every setting kept but the depth.</param>
    /// <remarks>
    /// A copy keeps its own cache of what it learns of each type, so a caller makes it once and holds it - a static field -
    /// rather than once a call.
    /// </remarks>
    public static JsonSerializerOptions Serializer(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return new JsonSerializerOptions(options) { MaxDepth = Unbounded };
    }

    /// <summary>What a string that is no Unicode text is said as, a break of its document as any other.</summary>
    public const string NoUnicode = "a string of it is no Unicode text: half of a surrogate pair stands alone in it, or a byte that is no UTF-8 does";

    /// <summary>
    /// The text of the string or member name <paramref name="reader"/> read last: the one owner of what a string of JSON
    /// that is no Unicode text is. The framework reads past such a string - half of a surrogate pair escaped alone, as
    /// JavaScript writes a lone one, or a byte that is no UTF-8 - and throws an <see cref="InvalidOperationException"/> only
    /// where its text is asked for, and a node read from it holds it until then: such a string is no JSON text (RFC 8259
    /// §8.1, §8.2), so it is thrown as any other break of its document is, where the document is read.
    /// </summary>
    /// <param name="reader">The reader, on the token.</param>
    /// <exception cref="JsonException">Half of a surrogate pair stands alone in it, or a byte that is no UTF-8 does.</exception>
    public static string? TextOf(ref Utf8JsonReader reader)
    {
        try
        {
            return reader.GetString();
        }
        catch (InvalidOperationException ex)
        {
            throw new JsonException(NoUnicode, ex);
        }
    }

    /// <summary>The document <paramref name="json"/> is, read at any depth, every string of it Unicode text (<see cref="TextOf"/>).</summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="options">
    /// Whether comments are skipped and trailing commas let by, as the tool whose file it is reads it; it is read at any
    /// depth whatever depth these say.
    /// </param>
    /// <exception cref="JsonException"><paramref name="json"/> is no JSON.</exception>
    public static JsonDocument ParseDocument(string json, JsonDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(json);

        return ParseDocument(json.AsSpan(), options);
    }

    /// <summary>
    /// The document the JSON text <paramref name="json"/> is - a part of a longer text - read as
    /// <see cref="ParseDocument(string, JsonDocumentOptions)"/> reads a whole one.
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="options">Whether comments are skipped and trailing commas let by; at any depth whatever these say.</param>
    /// <exception cref="JsonException"><paramref name="json"/> is no JSON.</exception>
    public static JsonDocument ParseDocument(ReadOnlySpan<char> json, JsonDocumentOptions options = default)
        => ParseDocument(Utf8Of(json), options);

    /// <summary>
    /// The document the UTF-8 JSON <paramref name="utf8Json"/> is, read at any depth, every string of it Unicode text
    /// (<see cref="TextOf"/>). The document stands on these bytes, as <see cref="JsonDocument.Parse(ReadOnlyMemory{byte}, JsonDocumentOptions)"/>'s
    /// does: they are left as they are while it is used.
    /// </summary>
    /// <param name="utf8Json">The document's UTF-8 bytes.</param>
    /// <param name="options">Whether comments are skipped and trailing commas let by; at any depth whatever these say.</param>
    /// <exception cref="JsonException"><paramref name="utf8Json"/> is no JSON.</exception>
    public static JsonDocument ParseDocument(ReadOnlyMemory<byte> utf8Json, JsonDocumentOptions options = default)
    {
        var reading = AtAnyDepth(options);

        Unicode(utf8Json.Span, reading);
        return JsonDocument.Parse(utf8Json, reading);
    }

    /// <summary>
    /// The document the UTF-8 JSON <paramref name="utf8Json"/> holds, read from the stream as
    /// <see cref="ParseDocument(ReadOnlyMemory{byte}, JsonDocumentOptions)"/> reads its bytes; a byte order mark ahead of it
    /// is the file's, as the framework reads a stream.
    /// </summary>
    /// <param name="utf8Json">The stream, at the document's start.</param>
    /// <param name="options">Whether comments are skipped and trailing commas let by; at any depth whatever these say.</param>
    /// <exception cref="JsonException">The stream holds no JSON.</exception>
    public static JsonDocument ParseDocument(Stream utf8Json, JsonDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Json);

        return ParseDocument(Held(utf8Json), options);
    }

    /// <summary>
    /// The value <paramref name="reader"/> stands on, read whole as a document - the reader left on the value's last token,
    /// as <see cref="JsonDocument.ParseValue"/> leaves it, so what follows the value is the caller's to read - every string
    /// of it Unicode text (<see cref="TextOf"/>). The reader's own options say how deep it reads: one made of
    /// <see cref="Reader"/> reads at any depth.
    /// </summary>
    /// <param name="reader">The reader, on the value's first token, on its member's name, or before either.</param>
    /// <exception cref="JsonException">The value is no JSON.</exception>
    public static JsonDocument ParseValue(ref Utf8JsonReader reader)
    {
        // A copy reads the value first, on its own: the reader given still stands where it stood for the parse.
        var looking = reader;

        if (FirstNoUnicodeOfValue(ref looking) is { } thrown)
        {
            throw thrown;
        }

        return JsonDocument.ParseValue(ref reader);
    }

    /// <summary>
    /// The node <paramref name="json"/> is, read at any depth, or <see langword="null"/> where it is JSON's null. Every node
    /// it holds is given its options as it is made, so going down it never asks back up its parents; every string of it is
    /// Unicode text (<see cref="TextOf"/>).
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <exception cref="JsonException"><paramref name="json"/> is no JSON.</exception>
    public static JsonNode? ParseNode(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        return ParseUtf8(Utf8Of(json));
    }

    /// <summary>
    /// The node <paramref name="text"/> is (<see cref="ParseNode"/>), or, where it is no JSON, that text: how a line of a record
    /// is answered as it was written, one a power loss left damaged among them.
    /// </summary>
    /// <param name="text">The text.</param>
    public static JsonNode? NodeOrText(string text)
    {
        try
        {
            return ParseNode(text);
        }
        catch (JsonException)
        {
            return JsonValue.Create(text);
        }
    }

    /// <summary>
    /// The node the UTF-8 JSON <paramref name="utf8Json"/> is, read at any depth - one value a stream read a token at a time
    /// took whole (<see cref="JsonTokens.TakeNode"/>) - or <see langword="null"/> where it is JSON's null. Every node it holds
    /// is given its options as it is made.
    /// </summary>
    /// <param name="utf8Json">The value's UTF-8 bytes.</param>
    /// <param name="options">
    /// Whether comments are skipped and trailing commas let by, as the tool whose file it is reads it; it is read at any
    /// depth whatever depth these say.
    /// </param>
    /// <exception cref="JsonException"><paramref name="utf8Json"/> is no JSON.</exception>
    public static JsonNode? ParseUtf8(ReadOnlySpan<byte> utf8Json, JsonDocumentOptions options = default)
    {
        var reading = AtAnyDepth(options);

        Unicode(utf8Json, reading);
        return JsonNode.Parse(utf8Json, Nodes, reading);
    }

    /// <summary>
    /// The node the UTF-8 JSON <paramref name="utf8Json"/> holds, read from the stream at any depth - a file's whole
    /// document, never first read into a string - or <see langword="null"/> where it is JSON's null.
    /// </summary>
    /// <param name="utf8Json">The stream, at the document's start.</param>
    /// <exception cref="JsonException">The stream holds no JSON.</exception>
    public static JsonNode? ParseStream(Stream utf8Json)
    {
        ArgumentNullException.ThrowIfNull(utf8Json);

        return ParseUtf8(Held(utf8Json).Span);
    }

    /// <summary>The bytes of the document <paramref name="utf8Json"/> holds, read to its end: a byte order mark ahead of them is the file's, as the framework reads a stream.</summary>
    /// <param name="utf8Json">The stream, at the document's start.</param>
    private static ReadOnlyMemory<byte> Held(Stream utf8Json)
    {
        using var held = new MemoryStream();

        utf8Json.CopyTo(held);

        var bytes = held.GetBuffer().AsMemory(0, (int)held.Length);

        return bytes.Span.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes;
    }

    /// <summary>How a document whose reading <paramref name="options"/> say is read: their comments and trailing commas, at any depth.</summary>
    /// <param name="options">The caller's options.</param>
    private static JsonDocumentOptions AtAnyDepth(JsonDocumentOptions options)
        => Document with { CommentHandling = options.CommentHandling, AllowTrailingCommas = options.AllowTrailingCommas };

    /// <summary>
    /// The first string or member name of <paramref name="json"/> that is no Unicode text (<see cref="TextOf"/>) - half of a
    /// surrogate pair escaped alone, an escape no text can hold - as it is written there, with the line it is on;
    /// <see langword="null"/> where every one is text, or <paramref name="json"/> is no JSON at all, which its parser then says
    /// as it says any text it cannot read. What a configuration file and an answer from the web are held to before they are
    /// read, so each says where.
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="options">
    /// How it is read: comments and trailing commas where its reader allows them. It is read at any depth whatever depth
    /// these say, as its parser reads it, so a string nested past a depth of the reader's own is looked at too.
    /// </param>
    public static (int Line, string Spelt)? NoUnicodeIn(string json, JsonReaderOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(json);

        var bytes = Encoding.UTF8.GetBytes(json);

        return FirstNoUnicode(bytes, options) is { } first ? (bytes.AsSpan(0, (int)first.Start).Count((byte)'\n') + 1, first.Spelt) : null;
    }

    /// <summary>
    /// Reads every string and member name of the UTF-8 JSON <paramref name="utf8Json"/> as its text would be taken
    /// (<see cref="TextOf"/>), once, before a node or a document is made of it (<see cref="FirstNoUnicode"/>).
    /// </summary>
    /// <param name="utf8Json">The JSON's UTF-8 bytes.</param>
    /// <param name="options">Whether comments are skipped and trailing commas let by, as the parse that follows reads them.</param>
    /// <exception cref="JsonException">A string of it is no Unicode text.</exception>
    private static void Unicode(ReadOnlySpan<byte> utf8Json, JsonDocumentOptions options)
    {
        if (FirstNoUnicode(utf8Json, new JsonReaderOptions { CommentHandling = options.CommentHandling, AllowTrailingCommas = options.AllowTrailingCommas }) is { } first)
        {
            throw first.Thrown;
        }
    }

    /// <summary>
    /// The first string or member name of the UTF-8 JSON <paramref name="utf8Json"/> whose text cannot be taken
    /// (<see cref="Unreadable"/>): where its token begins, as it is written, and what taking it threw; <see langword="null"/>
    /// where every one is text. A break of its syntax before such a string ends the reading with none: it is the parse's to
    /// say, with its own place.
    /// </summary>
    /// <param name="utf8Json">The JSON's UTF-8 bytes.</param>
    /// <param name="options">Whether comments and trailing commas are read; at any depth whatever these say.</param>
    private static (long Start, string Spelt, JsonException Thrown)? FirstNoUnicode(ReadOnlySpan<byte> utf8Json, JsonReaderOptions options)
    {
        var reader = new Utf8JsonReader(utf8Json, Reader with { CommentHandling = options.CommentHandling, AllowTrailingCommas = options.AllowTrailingCommas });

        try
        {
            while (reader.Read())
            {
                if (Unreadable(ref reader) is { } first)
                {
                    return first;
                }
            }
        }
        catch (JsonException)
        {
            // A break of the syntax: the parse that follows says it, with its own place.
        }

        return null;
    }

    /// <summary>
    /// What taking the text of the first string or member name of the value <paramref name="reader"/> stands on, or stands
    /// before, threw (<see cref="Unreadable"/>); <see langword="null"/> where every one is text. The reader is read to the
    /// value's last token, or to the first such string; a break of the syntax before it ends the reading with none, as
    /// <see cref="FirstNoUnicode"/>'s does.
    /// </summary>
    /// <param name="reader">The reader, on the value's first token, on its member's name, or before either.</param>
    private static JsonException? FirstNoUnicodeOfValue(ref Utf8JsonReader reader)
    {
        var depth = reader.CurrentDepth;

        try
        {
            // A member's name and its value stand at one depth, and an object or an array closes at the depth it opened at:
            // the value ends with the first token at its depth that neither opens one nor is a name, a comment or nothing yet.
            do
            {
                if (Unreadable(ref reader) is { } first)
                {
                    return first.Thrown;
                }
            }
            while (!(reader.CurrentDepth == depth
                    && reader.TokenType is not (JsonTokenType.None or JsonTokenType.PropertyName or JsonTokenType.Comment or JsonTokenType.StartObject or JsonTokenType.StartArray))
                && reader.Read());
        }
        catch (JsonException)
        {
            // A break of the syntax: the parse that follows says it, with its own place.
        }

        return null;
    }

    /// <summary>
    /// Whether the token <paramref name="reader"/> read last is a string or member name whose text cannot be taken
    /// (<see cref="TextOf"/>): where its token begins, as it is written, and what taking it threw; <see langword="null"/>
    /// where it is text, or no string at all. One of ASCII alone that escapes nothing is text as it stands, and is passed by.
    /// </summary>
    /// <param name="reader">The reader, on the token.</param>
    private static (long Start, string Spelt, JsonException Thrown)? Unreadable(ref Utf8JsonReader reader)
    {
        if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.PropertyName))
        {
            return null;
        }

        ReadOnlySpan<byte> written = reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan;

        if (!reader.ValueIsEscaped && Ascii.IsValid(written))
        {
            return null;
        }

        try
        {
            TextOf(ref reader);
            return null;
        }
        catch (JsonException ex)
        {
            return (reader.TokenStartIndex, Encoding.UTF8.GetString(written), ex);
        }
    }

    /// <summary>
    /// The UTF-8 of the JSON text <paramref name="json"/>, as the framework reads a string of it: half of a surrogate pair
    /// standing alone in it is no Unicode text, said as a string of it that is none is (<see cref="NoUnicode"/>).
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <exception cref="JsonException">It holds half of a surrogate pair alone.</exception>
    private static byte[] Utf8Of(ReadOnlySpan<char> json)
    {
        try
        {
            var utf8 = new byte[Strict.GetByteCount(json)];

            Strict.GetBytes(json, utf8);
            return utf8;
        }
        catch (EncoderFallbackException ex)
        {
            throw new JsonException(NoUnicode, ex);
        }
    }

    /// <summary>UTF-8 that throws on what is no Unicode text, never putting a character in its place.</summary>
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
}
