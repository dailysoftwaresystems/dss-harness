using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Http;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Json;

namespace DssHarness.Tests;

/// <summary>JSON is read and written at any depth through the one owner of the options: no document is refused for its nesting alone.</summary>
public sealed class JsonDepthTests
{
    /// <summary>Each value that is a string is written as it is told, however it was escaped, and nothing else of the text is another.</summary>
    [Fact]
    public void EachStringOfAText_IsWrittenAsItIsTold()
        => Assert.Equal(
            """{"a":"A\u0022","b":[1.50,true,null,{"a":"B"}],"c":{}}""",
            JsonDepth.WithTexts("""{ "a": "\u0061\"", "b": [ 1.50, true, null, { "a": "b" } ], "c": { } }""", text => text.ToUpperInvariant()));

    /// <summary>How deep the deep document nests.</summary>
    private const int Deep = 100_000;

    /// <summary>
    /// A document 100,000 deep is read whole through each option - the reader meets every token, the document and the
    /// serializer's element and the node each hold every level - and each is written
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
                + "node: 100000 deep, written back the same\n",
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

        var part = JsonDepth.ParseDocument(text).RootElement;
        var depth = 1;

        for (var at = part; at.GetArrayLength() > 0; at = at[0])
        {
            depth++;
        }

        said.Append(CultureInfo.InvariantCulture, $"document: {depth} deep, written back {Compared(Written(part), text)}\n");

        var options = JsonDepth.Serializer(JsonSerializerOptions.Default);
        var element = JsonSerializer.Deserialize<JsonElement>(text, options);

        said.Append(CultureInfo.InvariantCulture, $"serializer: {DepthOf(element)} deep, written back {Compared(JsonSerializer.Serialize(element, options), text)}\n");

        var node = JsonDepth.ParseNode(text)!;

        said.Append(CultureInfo.InvariantCulture, $"node: {DepthOf(node)} deep, written back {Compared(node.ToText(), text)}\n");

        return said.ToString();
    });

    /// <summary>
    /// A node is written as .NET writes it, character for character - its members in their order, an empty list and object, a
    /// name and a text escaped, indented or not, with the encoder and the line end its options say and with none given - by
    /// the owner's writing and by the serializer of its options, for a node alone and for each a record holds.
    /// </summary>
    [Fact]
    public void A_node_is_written_as_the_framework_writes_it()
    {
        const string text = """{"a<b":[1.50,{"é":"'x'","n":null},[],{}],"z":true,"o":{"p":[[0]]}}""";
        var node = JsonDepth.ParseNode(text)!;

        foreach (var options in new[]
        {
            null,
            new JsonSerializerOptions(),
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping },
            new JsonSerializerOptions { WriteIndented = true, NewLine = "\n", IndentSize = 3, IndentCharacter = '\t' },
        })
        {
            Assert.Equal(node.ToJsonString(options), node.ToText(options));

            if (options is not null)
            {
                var record = new Holding(node, node.AsObject(), node["a<b"]!.AsArray(), null);

                Assert.Equal(JsonSerializer.Serialize(record, options), JsonSerializer.Serialize(record, JsonDepth.Serializer(options)));
                Assert.Equal(text, JsonSerializer.Deserialize<Holding>(JsonSerializer.Serialize(record, options), JsonDepth.Serializer(options))!.Any!.ToText(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            }
        }
    }

    /// <summary>
    /// A record's node is read as .NET reads it - each kind of value, an empty list and object, a node that is null - and what
    /// .NET refuses is refused in its words: a node of another kind than the record's. A name an object holds twice, however
    /// its options compare names, at the root of the node or within it, is a break of the document, said as one of a record's
    /// own is, where the options refuse it - .NET's own reading throws there what no reader of a record takes.
    /// </summary>
    [Fact]
    public void A_records_node_is_read_as_the_framework_reads_it()
    {
        foreach (var options in new[]
        {
            new JsonSerializerOptions { AllowDuplicateProperties = false },
            new JsonSerializerOptions { AllowDuplicateProperties = false, PropertyNameCaseInsensitive = true },
            new JsonSerializerOptions(),
        })
        {
            var own = JsonDepth.Serializer(options);

            foreach (var text in new[]
            {
                """{"Any":{"a":[1.50,{"b":"x","n":null},[],{}],"t":true,"f":false,"s":"\u00e9"},"Map":{"o":{"p":[[0]]}},"List":[[],1],"None":null}""",
                """{"Any":3,"Map":{},"List":[],"None":"x"}""",
                """{"Any":null,"Map":[],"List":null,"None":null}""",
                """{"Any":null,"Map":null,"List":{},"None":null}""",
                """{"Any":null,"Map":3,"List":null,"None":null}""",
            })
            {
                Assert.Equal(Read(text, options), Read(text, own));
            }

            foreach (var (text, twice) in new[]
            {
                ("""{"Any":{"a":1,"a":2}}""", "a"),
                ("""{"Any":[{"b":{"c":1,"d":2,"c":3}}]}""", "c"),
                ("""{"Any":{"a":1,"A":2}}""", options.PropertyNameCaseInsensitive ? "A" : null),
            })
            {
                if (!options.AllowDuplicateProperties && twice is not null)
                {
                    Assert.Equal($"'{twice}' is written twice; write it once", Assert.Throws<JsonNameTwiceException>(() => JsonSerializer.Deserialize<Holding>(text, own)).Message);
                }
            }
        }

        // What it is read as, written back; or how it is refused.
        static string Read(string text, JsonSerializerOptions options)
        {
            try
            {
                return JsonSerializer.Serialize(JsonSerializer.Deserialize<Holding>(text, options), options);
            }
            catch (Exception refused) when (refused is JsonException or InvalidOperationException or ArgumentException)
            {
                return $"{refused.GetType().Name}: {refused.Message}";
            }
        }
    }

    /// <summary>A state file's record is indented, each node it holds on one line within it, the nodes of a list all on one; a node that is the whole file, and a report's document is indented whole.</summary>
    [Fact]
    public void A_state_file_writes_each_node_on_one_line()
    {
        var node = JsonDepth.ParseNode("""{"a":[1.50,{"é":"<"}],"b":{}}""")!;
        var record = new Holding(node, new JsonObject(), new JsonArray(1, "x"), null);

        Assert.Equal("{\n  \"any\": {\"a\":[1.50,{\"é\":\"<\"}],\"b\":{}},\n  \"map\": {},\n  \"list\": [1,\"x\"]\n}", JsonSerializer.Serialize(record, Core.FileSystem.JsonStateFile.Options));
        Assert.Equal("[{\"a\":[1.50,{\"é\":\"<\"}],\"b\":{}},[2]\n]", JsonSerializer.Serialize<List<JsonNode>>([node, new JsonArray(2)], Core.FileSystem.JsonStateFile.Options));
        Assert.Equal("{\n  \"a\": [\n    1.50,\n    {\n      \"é\": \"<\"\n    }\n  ],\n  \"b\": {}\n}", JsonSerializer.Serialize(node, Core.FileSystem.JsonStateFile.Options));
        Assert.Contains("\n    \"a\": [\n", JsonSerializer.Serialize(record, Core.Output.ReportJson.Options).ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    /// <summary>A record that holds a node as each kind of node.</summary>
    private sealed record Holding(JsonNode? Any, JsonObject? Map, JsonArray? List, JsonNode? None);

    /// <summary>
    /// A node 20,000 deep whose every child was made is written, by itself and within a record, and read back from the record,
    /// from its text and from a node of it, and the record made a node, under options that refuse a name written twice, on a
    /// thread of a megabyte's stack: .NET's own writing, and its own reading there, go one call per level. Done in a child, whose end a stack overflow would be.
    /// </summary>
    [Fact]
    public async Task A_node_whose_children_were_made_is_written_and_read_back_at_any_depth()
    {
        var answer = await ChildRun.MethodAsync(typeof(JsonDepthTests), nameof(WrittenDeep), TestContext.Current.CancellationToken);

        Assert.Equal(new ChildRunAnswer(0, "whole, whole, whole, whole, whole", string.Empty), answer);
    }

    /// <summary><see cref="A_node_whose_children_were_made_is_written_and_read_back_at_any_depth"/>'s child.</summary>
    private static string WrittenDeep() => SmallStack.Run(() =>
    {
        const int levels = 20_000;
        var options = JsonDepth.Serializer(new JsonSerializerOptions { AllowDuplicateProperties = false });
        JsonNode node = new JsonArray(new JsonNodeOptions());

        for (var level = 1; level < levels; level++)
        {
            node = new JsonArray(new JsonNodeOptions()) { node };
        }

        var text = new string('[', levels) + new string(']', levels);
        var record = JsonSerializer.Serialize(new Holding(node, null, null, null), options);
        var back = JsonSerializer.Deserialize<Holding>(record, options)!.Any!;

        var made = JsonDepth.ToNode(new Holding(node, null, null, null), options)!;
        var again = made.ReadAs<Holding>(options)!.Any!;

        return $"{(made.ToText() == record ? "whole" : "not whole")}, {(again.ToText() == text ? "whole" : "not whole")}, {(node.ToText() == text ? "whole" : "not whole")}, {(record == $$"""{"Any":{{text}},"Map":null,"List":null,"None":null}""" ? "whole" : "not whole")}, {(back.ToText() == text ? "whole" : "not whole")}";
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

    /// <summary>How many arrays deep <paramref name="node"/> nests, each holding the next as its first item, gone down in a loop.</summary>
    private static int DepthOf(JsonNode node)
    {
        var depth = 1;

        for (var at = node.AsArray(); at.Count > 0; at = at[0]!.AsArray())
        {
            depth++;
        }

        return depth;
    }

    /// <summary>
    /// A node is made of its text in steps linear in the text at any depth, up to 200,000 levels of objects and lists by turns,
    /// each holding values of its own before and after the next: every token is looked at once in a text .NET's own node
    /// is taken for, and three times in one that nests deeper. Counted in a child
    /// on a small stack, so a reading that recursed would end that child, never this run.
    /// </summary>
    [Fact]
    public async Task A_node_is_read_in_work_linear_in_its_text_at_any_depth()
    {
        var answer = await ChildRun.MethodAsync(typeof(JsonDepthTests), nameof(ReadInLinearWork), TestContext.Current.CancellationToken);

        Assert.Equal(new ChildRunAnswer(0, "11 steps for two levels, 33 past the depth .NET's own node is taken at", string.Empty), answer);
    }

    /// <summary><see cref="A_node_is_read_in_work_linear_in_its_text_at_any_depth"/>'s child.</summary>
    private static string ReadInLinearWork() => SmallStack.Run(() =>
    {
        LinearWork.HoldsAtAnySize(
            size =>
            {
                var text = Nested(2 * size);
                return () => Assert.NotNull(JsonDepth.ParseNode(text));
            },
            json: true);

        // An object's start and end, its three names and two values beside the list; the list's start and end, and its two
        // values beside the next level: eleven tokens, each checked once, and met by both passes of a node made here.
        return string.Create(CultureInfo.InvariantCulture, $"{Steps(4) - Steps(2)} steps for two levels, {Steps(202) - Steps(200)} past the depth .NET's own node is taken at");

        static long Steps(int levels) => Core.Work.Counted(() => JsonDepth.ParseNode(Nested(levels)), json: true);

        static string Nested(int levels)
        {
            var opened = new StringBuilder();
            var closed = new List<string>();

            for (var level = 0; level < levels; level++)
            {
                opened.Append(level % 2 == 0 ? "{\"a\":1,\"b\":" : "[true,");
                closed.Add(level % 2 == 0 ? ",\"c\":\"x\"}" : ",2]");
            }

            closed.Reverse();
            return $"{opened}null{string.Concat(closed)}";
        }
    });

    /// <summary>
    /// A node is what the framework's own reading of its text is - each value of its kind, a number as it is written, a string
    /// escaped or not, a value alone, comments and trailing commas where the options let them by - and a text that is no JSON is
    /// refused in the framework's own words, wherever it breaks: within, before its end or after it.
    /// </summary>
    [Fact]
    public void A_node_is_read_as_the_framework_reads_it()
    {
        var lenient = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        foreach (var text in new[]
        {
            """{"a":[1.50,-2e3,{"\u00e9":"q\"\\\n","n":null},[],{}],"z":true,"o":{"p":[[0],false]},"":"é"}""",
            "3", "\"x\"", "true", "false", " [ ] ", "{}", "[\"\"]",
            "// a comment\n[1, /* one */ {\"a\": 2,},] // the end",
            "", " ", "[", "[1", "[1,]", "[1 2]", "{\"a\"}", "{\"a\":}", "{\"a\":1", "[1] 2", "{}}", "tru", "01", "// no comment is let by\n1",
        })
        {
            Assert.Equal(Read(() => JsonNode.Parse(text)), Read(() => JsonDepth.ParseNode(text)));
            Assert.Equal(Read(() => JsonNode.Parse(text, null, lenient)), Read(() => JsonDepth.ParseNode(text, lenient)));
        }

        var numbers = JsonDepth.ParseNode("[7]")!;
        Assert.Equal((7, 7L, 7m, "7"), (numbers[0]!.GetValue<int>(), numbers[0]!.GetValue<long>(), numbers[0]!.GetValue<decimal>(), numbers[0]!.GetValue<JsonElement>().GetRawText()));

        static string Read(Func<JsonNode?> read)
        {
            try
            {
                return read()?.ToJsonString() ?? "none";
            }
            catch (JsonException refused)
            {
                return refused.Message;
            }
        }
    }

    /// <summary>
    /// A text read as a document answers as the framework's own does, at every place: its kind, its text as it is written, a
    /// string's and a name's escapes read, a number of each size or none, a list's length and an object's members, the last of
    /// a name written twice; and what it is not is thrown as there.
    /// </summary>
    [Fact]
    public void A_document_answers_as_the_frameworks_does()
    {
        const string text = """ { "a" : [ 1.50 , -7, 9223372036854775807, 1e400, "q\"\\\u00e9é" , null, true, false, [ ], { } ], "\u00e9": 1, "b": 1, "b": { "c": "2026-12-25T01:02:03Z" }, "": 0 } """;
        using var framework = JsonDocument.Parse(text);
        var pairs = new Stack<(JsonElement Theirs, JsonPart Ours)>([(framework.RootElement, JsonDepth.ParseDocument(text).RootElement)]);
        var met = 0;

        while (pairs.TryPop(out var pair))
        {
            var (theirs, ours) = pair;
            met++;
            Assert.Equal((theirs.ValueKind, theirs.GetRawText(), theirs.ToString()), (ours.ValueKind, ours.GetRawText(), ours.ToString()));
            Assert.Equal(Asked(() => theirs.GetString()), Asked(() => ours.GetString()));
            Assert.Equal(Asked(() => theirs.GetBoolean()), Asked(() => ours.GetBoolean()));
            Assert.Equal(Asked(() => theirs.GetInt32()), Asked(() => ours.GetInt32()));
            Assert.Equal(Asked(() => theirs.GetInt64()), Asked(() => ours.GetInt64()));
            Assert.Equal(Asked(() => theirs.GetDouble()), Asked(() => ours.GetDouble()));
            Assert.Equal(Asked(() => theirs.TryGetDecimal(out var one) ? one : (decimal?)null), Asked(() => ours.TryGetDecimal(out var one) ? one : (decimal?)null));
            Assert.Equal(Asked(() => theirs.GetDateTimeOffset()), Asked(() => ours.GetDateTimeOffset()));
            Assert.Equal(Asked(() => theirs.GetArrayLength()), Asked(() => ours.GetArrayLength()));
            Assert.Equal(Asked(() => theirs.GetPropertyCount()), Asked(() => ours.GetPropertyCount()));
            Assert.Equal(Asked(() => theirs[1].GetRawText()), Asked(() => ours[1].GetRawText()));

            foreach (var name in new[] { "a", "é", "b", "", "none" })
            {
                Assert.Equal(Asked(() => theirs.GetProperty(name).GetRawText()), Asked(() => ours.GetProperty(name).GetRawText()));
                Assert.Equal(Asked(() => theirs.TryGetProperty(name, out _)), Asked(() => ours.TryGetProperty(name, out _)));
            }

            if (theirs.ValueKind == JsonValueKind.Array)
            {
                Array.ForEach([.. theirs.EnumerateArray().Zip(ours.EnumerateArray())], pairs.Push);
            }
            else if (theirs.ValueKind == JsonValueKind.Object)
            {
                Assert.Equal(theirs.EnumerateObject().Select(member => member.Name), ours.EnumerateObject().Select(member => member.Name));
                Array.ForEach([.. theirs.EnumerateObject().Select(member => member.Value).Zip(ours.EnumerateObject().Select(member => member.Value))], pairs.Push);
            }
        }

        Assert.Equal(17, met);
        Assert.Equal(JsonValueKind.Undefined, default(JsonPart).ValueKind);

        static string Asked<T>(Func<T> ask)
        {
            try
            {
                return $"{ask()}";
            }
            catch (Exception refused) when (refused is InvalidOperationException or FormatException or KeyNotFoundException or IndexOutOfRangeException)
            {
                return refused.GetType().Name;
            }
        }
    }

    /// <summary>A text is read as a document in a step for each token at any depth, up to 100,000 levels: red where a list's or an object's end is found by a look back.</summary>
    [Fact]
    public void A_document_is_read_in_a_step_for_each_token()
    {
        LinearWork.HoldsAtAnySize(
            size =>
            {
                var text = $"{new string('[', size)}1{new string(']', size)}";
                return () => Assert.Equal(size + size + 1, JsonDepth.ParseDocument(text).RootElement.GetRawText().Length);
            },
            json: true);
        Assert.Equal([21L, 41L, 61L], LinearWork.Holds(size => () => JsonDepth.ParseDocument($"{new string('[', size)}1{new string(']', size)}"), 10, json: true));
    }

    /// <summary>
    /// A name an object writes twice, at any place, breaks its document, for nothing says which was meant - and is told apart
    /// from a text that is no JSON; a line answered as it was written is that line. Read as another program's file is, the last
    /// stands where the first stood, as JavaScript keeps it.
    /// </summary>
    [Fact]
    public void A_name_written_twice_breaks_its_document_or_its_last_stands()
    {
        const string text = """{"a":[{"b":1,"c":2,"b":{"d":3}}],"e":4}""";

        Assert.Equal("'b' is written twice; write it once", Assert.Throws<JsonNameTwiceException>(() => JsonDepth.ParseNode(text)).Message);
        Assert.Throws<JsonNameTwiceException>(() => JsonDepth.ParseUtf8(Encoding.UTF8.GetBytes(text)));
        Assert.Throws<JsonNameTwiceException>(() => JsonDepth.ParseStream(new MemoryStream(Encoding.UTF8.GetBytes(text))));
        Assert.Equal(text, JsonDepth.NodeOrText(text)!.GetValue<string>());
        Assert.Equal("""{"a":[{"b":{"d":3},"c":2}],"e":4}""", JsonDepth.ParseNode(text, JsonDepth.LastStands)!.ToText());
        Assert.Equal("""{"a":[{"b":{"d":3},"c":2}],"e":4}""", JsonDepth.ParseStream(new MemoryStream(Encoding.UTF8.GetBytes(text)), JsonDepth.LastStands)!.ToText());
    }

    /// <summary>The text <paramref name="part"/> is written as, through a writer at any depth.</summary>
    private static string Written(JsonPart part)
    {
        using var buffer = new MemoryStream();

        using (var writer = new Utf8JsonWriter(buffer, JsonDepth.Writer))
        {
            part.WriteTo(writer);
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
    /// not. Every reader of JSON parses through here, so each reads it so:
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
                Assert.Throws<JsonException>(() => JsonDepth.ParseUtf8(utf8)).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseUtf8(utf8, commented)).Message,
                Assert.Throws<JsonException>(() => JsonDepth.ParseStream(new MemoryStream(utf8))).Message,
            ],
            message => Assert.Equal(JsonDepth.NoUnicode, message));
    }

    /// <summary>
    /// A document's comments and trailing commas are read as the options given say, at any depth whatever depth they say, and
    /// a stream's byte order mark is no part of its document.
    /// </summary>
    [Fact]
    public void Each_parse_reads_as_its_options_say()
    {
        var commented = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 1 };
        const string Text = "// a comment\n{\"a\": [[1,],],}";

        var document = JsonDepth.ParseDocument(Text, commented);
        Assert.Equal(1, document.RootElement.GetProperty("a")[0][0].GetInt32());

        Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseDocument(Text));
        Assert.Equal(1, JsonDepth.ParseUtf8(Encoding.UTF8.GetBytes(Text), commented)!["a"]![0]![0]!.GetValue<int>());
        Assert.Equal(JsonDepth.NoUnicode, Assert.Throws<JsonException>(() => JsonDepth.ParseDocument("// a comment\n{\"a\": \"\\ud800\",}", commented)).Message);
        Assert.Equal(JsonDepth.NoUnicode, Assert.Throws<JsonException>(() => JsonDepth.ParseUtf8("// a comment\n{\"a\": \"\\ud800\",}"u8, commented)).Message);

        var streamed = JsonDepth.ParseDocument(new MemoryStream([0xEF, 0xBB, 0xBF, .. "{\"a\":\"é\"}"u8]));
        Assert.Equal("é", streamed.RootElement.GetProperty("a").GetString());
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
