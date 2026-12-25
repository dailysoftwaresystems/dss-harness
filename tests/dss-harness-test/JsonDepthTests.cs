using System.Globalization;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Agents.Http;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Json;

namespace DssHarness.Tests;

/// <summary>JSON is read and written at any depth through the one owner of the options: no document is refused for its nesting alone.</summary>
public sealed class JsonDepthTests
{
    /// <summary>How deep the deep document nests.</summary>
    private const int Deep = 100_000;

    /// <summary>
    /// A document 100,000 deep is read whole through each option - the reader meets every token, the document and the
    /// serializer's element each hold every level, the node gives its children their own options - and each is written
    /// back as it was read. System.Text.Json's own options refuse it at its 65th level, and a writer's at its 1,001st. It
    /// is read in a child on a small stack, so a reading that recursed would end that child, never this run.
    /// </summary>
    [Fact]
    public async Task AHundredThousandDeepDocument_ParsesThroughEachOption()
    {
        var answer = await ChildRun.MethodAsync(typeof(JsonDepthTests), nameof(ReadDeep), TestContext.Current.CancellationToken);

        Assert.Equal(
            new ChildRunAnswer(
                0,
                "reader: 200000 tokens\n"
                + "document: 100000 deep, written back the same\n"
                + "serializer: 100000 deep, written back the same\n"
                + "node: its first child's options its own, written back the same\n",
                string.Empty),
            answer);
    }

    /// <summary>
    /// Every option is given the largest depth .NET takes, so nothing is refused for its depth: a finite depth, however
    /// large, is a limit a deeper document meets.
    /// </summary>
    [Fact]
    public void EveryOption_IsGivenTheLargestDepth()
    {
        Assert.Equal(int.MaxValue, JsonDepth.Unbounded);
        Assert.Equal(int.MaxValue, JsonDepth.Reader.MaxDepth);
        Assert.Equal(int.MaxValue, JsonDepth.Document.MaxDepth);
        Assert.Equal(int.MaxValue, JsonDepth.Writer.MaxDepth);
        Assert.Equal(int.MaxValue, JsonDepth.Serializer(JsonSerializerOptions.Default).MaxDepth);
    }

    /// <summary>
    /// The serializer's options are a copy of those given, every setting kept but the depth, and the options given are left
    /// as they were: the shared default among them, which is read-only and could not be changed in place.
    /// </summary>
    [Fact]
    public void TheSerializersOptions_AreACopy_LeavingThoseGivenAsTheyWere()
    {
        var given = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        var copy = JsonDepth.Serializer(given);
        var ofTheDefault = JsonDepth.Serializer(JsonSerializerOptions.Default);

        Assert.NotSame(given, copy);
        Assert.Equal((int.MaxValue, true, JsonNamingPolicy.CamelCase), (copy.MaxDepth, copy.WriteIndented, copy.PropertyNamingPolicy));
        Assert.Equal(0, given.MaxDepth);
        Assert.NotSame(JsonSerializerOptions.Default, ofTheDefault);
        Assert.Equal((int.MaxValue, 0), (ofTheDefault.MaxDepth, JsonSerializerOptions.Default.MaxDepth));
    }

    /// <summary>JSON's null is read as no node, and text that is no JSON is thrown on as .NET throws on it.</summary>
    [Fact]
    public void Null_IsNoNode_AndTextThatIsNoJson_IsThrownOn()
    {
        Assert.Null(JsonDepth.ParseNode("null"));
        Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseNode("["));
        Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseDocument("["));
    }

    /// <summary>
    /// The child of <see cref="AHundredThousandDeepDocument_ParsesThroughEachOption"/>: reads the deep document through
    /// each option on a small stack, and says what each read held.
    /// </summary>
    private static string ReadDeep() => SmallStack.Run(() =>
    {
        var text = new string('[', Deep) + new string(']', Deep);
        var said = new StringBuilder();

        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), JsonDepth.Reader);
        var tokens = 0;

        while (reader.Read())
        {
            tokens++;
        }

        said.Append(CultureInfo.InvariantCulture, $"reader: {tokens} tokens\n");

        using (var document = JsonDepth.ParseDocument(text))
        {
            said.Append(CultureInfo.InvariantCulture, $"document: {DepthOf(document.RootElement)} deep, written back {Compared(Written(document.RootElement), text)}\n");
        }

        var options = JsonDepth.Serializer(JsonSerializerOptions.Default);
        var element = JsonSerializer.Deserialize<JsonElement>(text, options);

        said.Append(CultureInfo.InvariantCulture, $"serializer: {DepthOf(element)} deep, written back {Compared(JsonSerializer.Serialize(element, options), text)}\n");

        // Going a node's whole depth down would only time .NET's making of each child; a child's own options are what
        // spare a deep walk the climb back up its parents, and writing the node back shows it holds every level.
        var node = JsonDepth.ParseNode(text)!;
        var first = node.AsArray()[0]!;

        said.Append($"node: its first child's options {(first.Options is null ? "asked of its parent" : "its own")}, written back {Compared(node.ToJsonString(options), text)}\n");

        return said.ToString();
    });

    /// <summary>How many arrays deep <paramref name="element"/> nests, each holding the next as its first item, gone down in a loop.</summary>
    private static int DepthOf(JsonElement element)
    {
        var depth = 1;

        for (var at = element; at.GetArrayLength() > 0; at = at[0])
        {
            depth++;
        }

        return depth;
    }

    /// <summary>The text <paramref name="element"/> is written as, through a writer at any depth.</summary>
    private static string Written(JsonElement element)
    {
        using var buffer = new MemoryStream();

        using (var writer = new Utf8JsonWriter(buffer, JsonDepth.Writer))
        {
            element.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Whether a text written back is the text read.</summary>
    private static string Compared(string written, string read)
        => string.Equals(written, read, StringComparison.Ordinal) ? "the same" : $"otherwise, {written.Length} characters";

    /// <summary>
    /// A string or member name of JSON that is no Unicode text - half of a surrogate pair escaped alone, as JavaScript writes
    /// a lone one, either half, before another character or at the end - is a break of its document, said as one wherever
    /// the document is read: as a node or a document, of a text, a part of one, its bytes or a stream, with comments read or
    /// not, and as a value read from where a reader stands. Every reader of JSON parses through here, so each reads it so:
    /// the runners' listings and reports, Dart's lines, an agent's stream, the flows' records, a host's answers, a tool's
    /// settings, the web index's lines and a configuration.
    /// </summary>
    [Theory]
    [InlineData("""{"a":"x\ud800"}""")]
    [InlineData("""{"a":"\udc00"}""")]
    [InlineData("""{"\ud83d":1}""")]
    [InlineData("""["ok","\ud83dx"]""")]
    public void A_string_that_is_no_unicode_text_is_a_break_of_its_document(string json)
    {
        var utf8 = Encoding.UTF8.GetBytes(json);
        var commented = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        Assert.All(
            (string[])[
                Assert.Throws<JsonException>(() => JsonDepth.ParseNode(json)).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseDocument(json)).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseDocument(json, commented)).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseDocument(("[" + json + "]").AsSpan(1, json.Length))).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseDocument(new ReadOnlyMemory<byte>(utf8))).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseDocument(new MemoryStream(utf8), commented)).Message,
                Assert.Throws<JsonException>(() => ValueRead(utf8, tokens: 1)).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseUtf8(utf8)).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseUtf8(utf8, commented)).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseStream(new MemoryStream(utf8))).Message,
            ],
            message => Assert.Equal(JsonDepth.NoUnicode, message));
    }

    /// <summary>
    /// A document's comments and trailing commas are read as the options given say, at any depth whatever depth they say, and
    /// a stream's byte order mark is no part of its document. A value read from where a reader stands is that value alone,
    /// as the framework's own parse reads it: the reader is left on its last token, a string that is no text after it is no
    /// part of it, and a member's name the reader stands on is read past to its value.
    /// </summary>
    [Fact]
    public void Each_parse_reads_as_its_options_say_and_a_value_is_read_alone()
    {
        var commented = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 1 };
        const string Text = "// a comment\n{\"a\": [[1,],],}";

        using (var document = JsonDepth.ParseDocument(Text, commented))
        {
            Assert.Equal(1, document.RootElement.GetProperty("a")[0][0].GetInt32());
        }

        Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseDocument(Text));
        Assert.Equal(1, JsonDepth.ParseUtf8(Encoding.UTF8.GetBytes(Text), commented)!["a"]![0]![0]!.GetValue<int>());
        Assert.Equal(JsonDepth.NoUnicode, Assert.Throws<JsonException>(() => JsonDepth.ParseDocument("// a comment\n{\"a\": \"\\ud800\",}", commented)).Message);
        Assert.Equal(JsonDepth.NoUnicode, Assert.Throws<JsonException>(() => JsonDepth.ParseUtf8("// a comment\n{\"a\": \"\\ud800\",}"u8, commented)).Message);

        using (var streamed = JsonDepth.ParseDocument(new MemoryStream([0xEF, 0xBB, 0xBF, .. "{\"a\":\"é\"}"u8])))
        {
            Assert.Equal("é", streamed.RootElement.GetProperty("a").GetString());
        }

        Assert.Equal(("[1,{\"b\":\"é\"}]", 14L), ValueRead("""[1,{"b":"é"}] "\ud800" """u8.ToArray(), tokens: 1));
        Assert.Equal(("{\"b\":\"x\"}", 14L), ValueRead("""{"a":{"b":"x"},"c":"\ud800"}"""u8.ToArray(), tokens: 2));
        Assert.Equal(JsonDepth.NoUnicode, Assert.Throws<JsonException>(() => ValueRead("""{"a":["\udc00"],"c":1}"""u8.ToArray(), tokens: 2)).Message);
    }

    /// <summary>
    /// The value a reader made of <see cref="JsonDepth.Reader"/> stands on once it has read <paramref name="tokens"/> tokens
    /// of <paramref name="utf8"/>, read through the owner: its text as written, and how many bytes the reader has read then.
    /// </summary>
    /// <param name="utf8">The JSON's UTF-8 bytes.</param>
    /// <param name="tokens">How many tokens the reader reads before the value is read.</param>
    private static (string Raw, long Consumed) ValueRead(byte[] utf8, int tokens)
    {
        var reader = new Utf8JsonReader(utf8, JsonDepth.Reader);

        for (var read = 0; read < tokens; read++)
        {
            reader.Read();
        }

        using var document = JsonDepth.ParseValue(ref reader);

        return (document.RootElement.GetRawText(), reader.BytesConsumed);
    }

    /// <summary>
    /// Half of a surrogate pair standing alone in the text itself is no Unicode text either, and a byte that is no UTF-8 is a
    /// break; a whole pair escaped is its one character, and a stream's byte order mark is no part of its document.
    /// </summary>
    [Fact]
    public void A_lone_half_or_a_byte_that_is_no_utf8_is_a_break_and_a_whole_pair_is_its_character()
    {
        byte[] bad = [.. "{\"a\":\""u8, 0xC3, .. "\"}"u8];

        Assert.Equal(JsonDepth.NoUnicode, Assert.Throws<JsonException>(() => JsonDepth.ParseNode("{\"a\":\"\ud800\"}")).Message);
        Assert.Throws<JsonException>(() => JsonDepth.ParseUtf8(bad));
        Assert.Equal("\ud83d\ude00", JsonDepth.ParseNode("""{"a":"\ud83d\ude00"}""")!["a"]!.GetValue<string>());
        Assert.Equal("é", JsonDepth.ParseStream(new MemoryStream([0xEF, 0xBB, 0xBF, .. "{\"a\":\"é\"}"u8]))!["a"]!.GetValue<string>());
    }

    /// <summary>
    /// Where the first string of a text that is no Unicode text stands is the one owner's to say too - what a configuration
    /// file and a web source's answer are held to - with its line and as it is written: comments and trailing commas read
    /// where its reader allows them, at any depth; none where every string is text, or a break of the syntax comes first,
    /// which the parser says.
    /// </summary>
    [Fact]
    public void The_first_string_that_is_no_unicode_text_is_found_with_its_line()
    {
        var lenient = new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        Assert.Equal<(int Line, string Spelt)?>((2, "x\\ud800"), JsonDepth.NoUnicodeIn("{\"a\": \"ok\",\n \"b\": \"x\\ud800\", \"c\": \"\\udc00\"}"));
        Assert.Equal<(int Line, string Spelt)?>((3, "\\udc00"), JsonDepth.NoUnicodeIn("// a comment\n{\"a\": [1,],\n \"\\udc00\": 1,}", lenient));
        Assert.Equal<(int Line, string Spelt)?>((1, "\\ud800"), JsonDepth.NoUnicodeIn(new string('[', 200) + "\"\\ud800\"" + new string(']', 200)));
        Assert.Null(JsonDepth.NoUnicodeIn("{\"a\": \"\\ud83d\\ude00\", \"b\": \"\\u00e9\"}"));
        Assert.Null(JsonDepth.NoUnicodeIn("{\"a\": , \"\\ud800\"}"));
    }

    /// <summary>
    /// A reader that streams JSON a token at a time reads each string through the one owner, so one that is no Unicode text
    /// is the break of the text it is, said where that reader says any break, and never thrown from where it is used: a
    /// project file's outline stops reading as JSON at its line in the owner's words, and an API's error says nothing whole
    /// of itself, as a body that is no JSON does.
    /// </summary>
    [Fact]
    public void A_streamed_reader_meets_a_string_that_is_no_unicode_text_as_a_break()
    {
        using var text = CodeText.Of("{\n  \"name\": \"p\",\n  \"description\": \"\\ud800\"\n}");

        Assert.Null(JsonOutline.LoadAny(text, lenient: false, out var stop));
        Assert.Equal((3, "the file stops reading as JSON here", JsonDepth.NoUnicode), (stop!.Line, stop.Why, stop.Detail));

        using var refused = new MemoryStream(Encoding.UTF8.GetBytes("{\"error\":{\"type\":\"overloaded_error\",\"message\":\"busy \\ud800\"},\"request_id\":\"r1\"}"));
        using var named = new MemoryStream(Encoding.UTF8.GetBytes("{\"\\udc00\":1,\"error\":{\"type\":\"overloaded_error\"}}"));

        Assert.Empty(ApiAnswers.Members(refused, [["error", "type"], ["error", "message"], ["request_id"]]));
        Assert.Empty(ApiAnswers.Members(named, [["error", "type"]]));
    }
}
