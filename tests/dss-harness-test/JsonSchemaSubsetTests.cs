using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Schemas;

namespace DssHarness.Tests;

/// <summary>
/// The one schema validator: what a schema may say - the subset, refused where it says more, naming the place -
/// and whether a document answers one, every problem a short JSON path a model can act on.
/// </summary>
public sealed class JsonSchemaSubsetTests
{
    /// <summary>
    /// Every schema the shipped workflow holds is a schema this engine reads - each read whole, with the
    /// definitions its references share with the schema files beside it taken in, as the engine reads them where it
    /// loads one.
    /// </summary>
    [Fact]
    public void EveryShippedSchema_IsOneThisEngineReads()
    {
        var schemas = WorkflowTemplates.Files.Where(file => file.EndsWith(".schema.json", StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(schemas);

        foreach (var file in schemas)
        {
            var text = WorkflowTemplates.TextOf(file);

            Assert.NotNull(text);

            var schema = JsonNode.Parse(text!);

            Assert.NotNull(schema);

            var whole = JsonSchemaSubset.Shared(
                (JsonObject)schema!,
                beside => file.LastIndexOf('/') is var at && at < 0
                    ? null
                    : JsonNode.Parse(WorkflowTemplates.TextOf($"{file[..at]}/{beside}") ?? "null") as JsonObject);

            Assert.Empty(JsonSchemaSubset.SubsetProblems(whole));
        }
    }

    /// <summary>
    /// A definition shared with the files beside the schema is taken into the schema's own definitions where it is
    /// read, and the reference is made the local one: the schema holds the definition's shape, a document is held
    /// to it as to one of its own, and the schema given is never changed.
    /// </summary>
    [Fact]
    public void ADefinitionSharedWithTheFilesBesideTheSchema_IsTakenInWhereItIsRead()
    {
        var plan = Schema("""
            {"type":"object","additionalProperties":false,"required":["name"],"properties":{"name":{"type":"string"}},"$defs":{"workItem":{"type":"object","additionalProperties":false,"required":["name"],"properties":{"name":{"type":"string"}}}}}
            """);
        var selfAudit = (JsonObject)Schema("""
            {"type":"object","additionalProperties":false,"required":["items"],"properties":{"items":{"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"}}}}
            """);

        var whole = JsonSchemaSubset.Shared(selfAudit, beside => beside == "plan.schema.json" ? (JsonObject)plan : null);

        Assert.Empty(JsonSchemaSubset.SubsetProblems(whole));
        Assert.True(JsonNode.DeepEquals(plan["$defs"]!["workItem"], whole["$defs"]!["workItem"]));
        Assert.Equal("#/$defs/workItem", whole["properties"]!["items"]!["items"]!["$ref"]!.GetValue<string>());

        // The definition is read through, not copied aside: a document that misses what it requires is refused at
        // the document's own path under the shared shape, and closed as the definition closes.
        Assert.Equal(
            ["$.items[0]: 'name' is required and missing", "$.items[0].title: is said by no property of the schema"],
            JsonSchemaSubset.Problems(whole, Schema("""{"items":[{"title":"the report"}]}""")));

        // The schema given keeps its shared reference and gains nothing: what comes back is a copy.
        Assert.Equal("plan.schema.json#/$defs/workItem", selfAudit["properties"]!["items"]!["items"]!["$ref"]!.GetValue<string>());
        Assert.False(selfAudit.ContainsKey("$defs"));
    }

    /// <summary>
    /// What a shared definition reaches is taken with it: a definition of its own file, and one of a file beside
    /// that, each reference made local, however deep the reach.
    /// </summary>
    [Fact]
    public void WhatASharedDefinitionReaches_IsTakenWithIt()
    {
        var other = Schema("""
            {"type":"object","additionalProperties":false,"required":["cell"],"properties":{"cell":{"type":"string"}},"$defs":{"cell":{"type":"string"}}}
            """);
        var plan = Schema("""
            {"$defs":{"workItem":{"type":"object","additionalProperties":false,"required":["paths"],"properties":{"paths":{"$ref":"#/$defs/pathList"},"cell":{"$ref":"other.schema.json#/$defs/cell"}}},"pathList":{"type":"array","items":{"type":"string"}}}}
            """);
        var diagnosis = (JsonObject)Schema("""
            {"type":"object","additionalProperties":false,"required":["items"],"properties":{"items":{"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"}}}}
            """);

        var whole = JsonSchemaSubset.Shared(diagnosis, beside => beside switch { "plan.schema.json" => (JsonObject)plan, "other.schema.json" => (JsonObject)other, _ => null });

        Assert.Empty(JsonSchemaSubset.SubsetProblems(whole));
        Assert.Equal(["workItem", "pathList", "cell"], [.. whole["$defs"]!.AsObject().Select(member => member.Key)]);
        Assert.Equal("#/$defs/pathList", whole["$defs"]!["workItem"]!["properties"]!["paths"]!["$ref"]!.GetValue<string>());
        Assert.Equal("#/$defs/cell", whole["$defs"]!["workItem"]!["properties"]!["cell"]!["$ref"]!.GetValue<string>());
        Assert.Equal(
            ["$.items[0].paths: \"src/**\" is not an array"],
            JsonSchemaSubset.Problems(whole, Schema("""{"items":[{"paths":"src/**","cell":"kind"}]}""")));
    }

    /// <summary>
    /// A shared reference nothing beside the schema answers is refused where the schema is checked, naming the file
    /// and what it lacks: a file not there, one that holds no such definition - and a reference that names a
    /// directory rather than a file beside the schema is refused as one that names no definition of it at all.
    /// </summary>
    [Fact]
    public void ASharedReferenceNothingBesideTheSchemaAnswers_IsRefused()
    {
        var plan = Schema("""{"$defs":{"other":{"type":"string"}}}""");
        var held = (JsonObject)Schema("""{"$ref":"plan.schema.json#/$defs/workItem"}""");

        Assert.Equal(
            ["$.$ref: 'plan.schema.json#/$defs/workItem' names a definition of the schema file 'plan.schema.json' beside this one, and it was not taken into this schema's own definitions - the file is not beside it, or holds no definition 'workItem', or this schema holds the name already, said otherwise"],
            JsonSchemaSubset.SubsetProblems(JsonSchemaSubset.Shared(held, _ => null)));

        Assert.Equal(
            ["$.$ref: 'plan.schema.json#/$defs/workItem' names a definition of the schema file 'plan.schema.json' beside this one, and it was not taken into this schema's own definitions - the file is not beside it, or holds no definition 'workItem', or this schema holds the name already, said otherwise"],
            JsonSchemaSubset.SubsetProblems(JsonSchemaSubset.Shared((JsonObject)held.DeepClone(), _ => (JsonObject?)plan)));

        Assert.Equal(
            ["$.$ref: 'schemas/plan.schema.json#/$defs/workItem' names no definition of this schema"],
            JsonSchemaSubset.SubsetProblems(Schema("""{"$ref":"schemas/plan.schema.json#/$defs/workItem"}""")));
    }

    /// <summary>
    /// A name the schema holds already is not taken over: a shared definition of the same name is taken only where
    /// it is the same definition, and one that says otherwise stands refused.
    /// </summary>
    [Fact]
    public void ANameTheSchemaHoldsAlready_IsTakenOnlyWhereItIsTheSameDefinition()
    {
        var plan = Schema("""
            {"$defs":{"workItem":{"type":"object","additionalProperties":false,"required":["name"],"properties":{"name":{"type":"string"}}}}}
            """);
        var same = Schema("""
            {"type":"object","additionalProperties":false,"required":["list"],"properties":{"list":{"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"}}},"$defs":{"workItem":{"type":"object","additionalProperties":false,"required":["name"],"properties":{"name":{"type":"string"}}}}}
            """);
        var otherwise = (JsonObject)Schema("""
            {"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"},"$defs":{"workItem":{"type":"string"}}}
            """);

        Assert.Empty(JsonSchemaSubset.SubsetProblems(JsonSchemaSubset.Shared((JsonObject)same, _ => (JsonObject?)plan)));
        Assert.True(JsonNode.DeepEquals(plan["$defs"]!["workItem"], JsonSchemaSubset.Shared((JsonObject)same, _ => (JsonObject?)plan)["$defs"]!["workItem"]));

        Assert.Equal(
            ["$.items.$ref: 'plan.schema.json#/$defs/workItem' names a definition of the schema file 'plan.schema.json' beside this one, and it was not taken into this schema's own definitions - the file is not beside it, or holds no definition 'workItem', or this schema holds the name already, said otherwise"],
            JsonSchemaSubset.SubsetProblems(JsonSchemaSubset.Shared(otherwise, _ => (JsonObject?)plan)));
    }

    /// <summary>A definition that reaches itself through the files beside the schema is refused as the recursion it is.</summary>
    [Fact]
    public void ASharedDefinitionThatReachesItselfAcrossFiles_IsRefusedAsARecursion()
    {
        var one = Schema("""{"$defs":{"a":{"$ref":"two.schema.json#/$defs/b"}}}""");
        var two = Schema("""{"$defs":{"b":{"$ref":"one.schema.json#/$defs/a"}}}""");
        var held = (JsonObject)Schema("""{"type":"array","items":{"$ref":"one.schema.json#/$defs/a"}}""");

        var whole = JsonSchemaSubset.Shared(held, beside => beside switch { "one.schema.json" => (JsonObject)one, "two.schema.json" => (JsonObject)two, _ => null });

        Assert.Equal(
            [
                "$.$defs.a.$ref: '#/$defs/b' reaches itself, and a definition never recurses",
                "$.$defs.b.$ref: '#/$defs/a' reaches itself, and a definition never recurses",
            ],
            JsonSchemaSubset.SubsetProblems(whole));
    }

    /// <summary>
    /// A reference a taken definition holds to a definition of its own file, written there as a local one, is never
    /// bound to the referring schema's own definition of that name: where the name cannot be taken - the schema holds
    /// it, said otherwise, or an earlier shared reference took it from another file - the reference is written naming
    /// the file it reaches into, and refused as a shared reference that was not taken. Left local, it would type and
    /// check the taken definition's members by a shape its file never gave them, and pass.
    /// </summary>
    [Fact]
    public void AReferenceATakenDefinitionHoldsToItsOwnFile_IsNeverBoundToTheSchemasOwnDefinitionOfThatName()
    {
        var plan = Schema("""
            {"$defs":{"workItem":{"type":"object","additionalProperties":false,"required":["classes"],"properties":{"classes":{"type":"array","items":{"$ref":"#/$defs/closureClass"}}}},"closureClass":{"type":"object","additionalProperties":false,"required":["id"],"properties":{"id":{"type":"string"}}}}}
            """);
        var other = Schema("""{"$defs":{"closureClass":{"type":"integer"}}}""");
        var holding = (JsonObject)Schema("""
            {"type":"object","additionalProperties":false,"required":["items","finding"],"properties":{"items":{"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"}},"finding":{"$ref":"#/$defs/closureClass"}},"$defs":{"closureClass":{"type":"string"}}}
            """);
        var taking = (JsonObject)Schema("""
            {"type":"object","additionalProperties":false,"required":["cell","items"],"properties":{"cell":{"$ref":"other.schema.json#/$defs/closureClass"},"items":{"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"}}}}
            """);
        JsonObject? Beside(string file) => file switch { "plan.schema.json" => (JsonObject)plan, "other.schema.json" => (JsonObject)other, _ => null };
        const string NotTaken = "$.$defs.workItem.properties.classes.items.$ref: 'plan.schema.json#/$defs/closureClass' names a definition of the schema file 'plan.schema.json' beside this one, and it was not taken into this schema's own definitions - the file is not beside it, or holds no definition 'closureClass', or this schema holds the name already, said otherwise";

        // The schema's own definition of the name stands as it wrote it, its own reference still finding it; the taken
        // definition's reference names its file, and is refused.
        var held = JsonSchemaSubset.Shared(holding, Beside);

        Assert.Equal("plan.schema.json#/$defs/closureClass", held["$defs"]!["workItem"]!["properties"]!["classes"]!["items"]!["$ref"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(Schema("""{"type":"string"}"""), held["$defs"]!["closureClass"]));
        Assert.Equal([NotTaken], JsonSchemaSubset.SubsetProblems(held));

        // The name taken already from another file is not the plan's either.
        var took = JsonSchemaSubset.Shared(taking, Beside);

        Assert.True(JsonNode.DeepEquals(other["$defs"]!["closureClass"], took["$defs"]!["closureClass"]));
        Assert.Equal([NotTaken], JsonSchemaSubset.SubsetProblems(took));
    }

    /// <summary>
    /// Definitions that are no mapping are never thrown on, and never replaced: a file beside the schema whose
    /// <c>$defs</c> is a list or a value answers no reference, which stands refused; and a schema whose own
    /// <c>$defs</c> is no mapping takes nothing in, so the subset check refuses both what it holds there and its
    /// shared reference, where a mapping put in its place would have passed it.
    /// </summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("\"the definitions\"")]
    [InlineData("null")]
    public void DefinitionsThatAreNoMapping_AreNeverThrownOn_NorReplaced(string defs)
    {
        var plan = Schema("""
            {"$defs":{"workItem":{"type":"object","additionalProperties":false,"required":["name"],"properties":{"name":{"type":"string"}}}}}
            """);
        const string NotTaken = "$.items.$ref: 'plan.schema.json#/$defs/workItem' names a definition of the schema file 'plan.schema.json' beside this one, and it was not taken into this schema's own definitions - the file is not beside it, or holds no definition 'workItem', or this schema holds the name already, said otherwise";

        // The file beside the schema: no mapping answers nothing, whether the schema holds the name or not.
        var beside = (JsonObject)Schema($$"""{"$defs":{{defs}}}""");

        Assert.Equal(
            [NotTaken],
            JsonSchemaSubset.SubsetProblems(JsonSchemaSubset.Shared((JsonObject)Schema("""{"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"}}"""), _ => beside)));
        Assert.Equal(
            [NotTaken],
            JsonSchemaSubset.SubsetProblems(JsonSchemaSubset.Shared((JsonObject)Schema("""{"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"},"$defs":{"workItem":{"type":"string"}}}"""), _ => beside)));

        // The schema's own: left as it is written, with its shared reference.
        var holding = (JsonObject)Schema($$"""{"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"},"$defs":{{defs}}}""");
        var whole = JsonSchemaSubset.Shared(holding, _ => (JsonObject)plan);

        Assert.True(JsonNode.DeepEquals(holding, whole));
        Assert.Equal([NotTaken, "$.$defs: is not a mapping of definitions to schemas"], JsonSchemaSubset.SubsetProblems(whole));
    }

    /// <summary>
    /// A schema's text is read one way, by whichever reader asks: text that is not JSON and JSON that is no object said
    /// at the root, with no schema to read; a schema that shares nothing read as its file wrote it; one that shares a
    /// definition read with it taken in where the files beside it are read, and refused for it where they are not - each
    /// problem the one check of a schema's text says, which is the reading's own.
    /// </summary>
    [Fact]
    public void ASchemasText_IsReadOneWay_WhereverItIsRead()
    {
        var plan = Schema("""{"$defs":{"workItem":{"type":"string"}}}""");
        const string Sharing = """{"type":"array","items":{"$ref":"plan.schema.json#/$defs/workItem"}}""";
        const string Own = """{"type":"array","items":{"type":"string"}}""";
        string unread;

        try
        {
            _ = JsonNode.Parse("{ not json");
            throw new InvalidOperationException("the text parsed");
        }
        catch (System.Text.Json.JsonException ex)
        {
            unread = ex.Message;
        }

        var notJson = JsonSchemaSubset.Whole("{ not json", _ => (JsonObject)plan);
        var noObject = JsonSchemaSubset.Whole("true");
        var own = JsonSchemaSubset.Whole(Own, _ => (JsonObject)plan);
        var shared = JsonSchemaSubset.Whole(Sharing, beside => beside == "plan.schema.json" ? (JsonObject)plan : null);
        var alone = JsonSchemaSubset.Whole(Sharing);

        Assert.Null(notJson.Schema);
        Assert.False(notJson.TookIn);
        Assert.Equal([$"$: is not JSON ({unread})"], notJson.Problems);
        Assert.Null(noObject.Schema);
        Assert.False(noObject.TookIn);
        Assert.Equal(["$: a schema is a JSON object"], noObject.Problems);

        Assert.True(JsonNode.DeepEquals(Schema(Own), own.Schema));
        Assert.Equal((false, 0), (own.TookIn, own.Problems.Count));

        Assert.True(JsonNode.DeepEquals(Schema("""{"type":"array","items":{"$ref":"#/$defs/workItem"},"$defs":{"workItem":{"type":"string"}}}"""), shared.Schema));
        Assert.Equal((true, 0), (shared.TookIn, shared.Problems.Count));

        Assert.True(JsonNode.DeepEquals(Schema(Sharing), alone.Schema));
        Assert.False(alone.TookIn);
        Assert.Equal(
            ["$.items.$ref: 'plan.schema.json#/$defs/workItem' names a definition of the schema file 'plan.schema.json' beside this one, and it was not taken into this schema's own definitions - the file is not beside it, or holds no definition 'workItem', or this schema holds the name already, said otherwise"],
            alone.Problems);

        // The check of a schema's text is the reading's problems, the files beside it read or not.
        Assert.Equal(alone.Problems, JsonSchemaSubset.TextProblems(Sharing));
        Assert.Empty(JsonSchemaSubset.TextProblems(Sharing, beside => beside == "plan.schema.json" ? (JsonObject)plan : null));
        Assert.Equal(notJson.Problems, JsonSchemaSubset.TextProblems("{ not json"));
    }

    /// <summary>A schema from its text, refused by the parse itself where the text is not JSON.</summary>
    private static JsonNode Schema(string text)
    {
        var node = JsonNode.Parse(text);

        Assert.NotNull(node);
        return node!;
    }

    /// <summary>A reference to the definition named.</summary>
    private static JsonObject Ref(string name) => new() { ["$ref"] = $"#/$defs/{name}" };

    /// <summary>
    /// A schema whose root refers to the first of <paramref name="depth"/> definitions, each made by
    /// <paramref name="step"/> from the name of the next, the last a string.
    /// </summary>
    private static JsonObject Chain(int depth, Func<string, JsonObject> step)
    {
        var definitions = new JsonObject();

        for (var index = 0; index < depth; index++)
        {
            definitions[$"d{index}"] = step($"d{index + 1}");
        }

        definitions[$"d{depth}"] = new JsonObject { ["type"] = "string" };

        return new JsonObject { ["$ref"] = "#/$defs/d0", ["$defs"] = definitions };
    }

    /// <summary>What the subset does not say is refused, naming the place in the schema that says it.</summary>
    [Fact]
    public void WhatTheSubsetDoesNotSay_IsRefusedNamingThePlace()
    {
        Assert.Equal(
            ["$.properties.findings.items.minLength: is said by no schema this engine reads"],
            JsonSchemaSubset.SubsetProblems(Schema("""
                {"type":"object","additionalProperties":false,"properties":{"findings":{"type":"array","items":{"type":"string","minLength":1}}}}
                """)));

        Assert.Equal(
            ["$.$ref: '#/$defs/nowhere' names no definition of this schema"],
            JsonSchemaSubset.SubsetProblems(Schema("""{"$ref":"#/$defs/nowhere"}""")));

        Assert.Equal(
            ["$.properties.answer.format: is not one of date-time, date, uuid"],
            JsonSchemaSubset.SubsetProblems(Schema("""
                {"type":"object","additionalProperties":false,"properties":{"answer":{"type":"string","format":"email"}}}
                """)));

        Assert.Equal(
            ["$: an object holds additionalProperties: false, saying every property is one it names"],
            JsonSchemaSubset.SubsetProblems(Schema("""{"type":"object","properties":{}}""")));

        Assert.Equal(
            ["$.required: names properties the schema does not say; name them under properties"],
            JsonSchemaSubset.SubsetProblems(Schema("""{"type":"object","additionalProperties":false,"required":["x"]}""")));
    }

    /// <summary><c>required</c> names only properties the schema says: one it does not is refused by name.</summary>
    [Fact]
    public void ARequiredNameNoPropertyHas_IsRefusedByName()
    {
        Assert.Equal(
            ["$.required: 'x' is named by no property"],
            JsonSchemaSubset.SubsetProblems(Schema("""
                {"type":"object","additionalProperties":false,"required":["x","y"],"properties":{"y":{"type":"string"}}}
                """)));
    }

    /// <summary>
    /// Only an array's items and length are said, and only a string is formatted or matched: each key said of
    /// another type is refused at its own path, and a string that may be null is still a string.
    /// </summary>
    [Fact]
    public void ItemsAndBoundsOnlyOnAnArray_FormatAndPatternOnlyOnAString()
    {
        Assert.Equal(
            [
                "$.items: only an array's items are said",
                "$.minItems: only an array's length is bounded",
                "$.maxItems: only an array's length is bounded",
            ],
            JsonSchemaSubset.SubsetProblems(Schema("""{"type":"string","items":{"type":"string"},"minItems":1,"maxItems":2}""")));

        Assert.Equal(
            ["$.format: only a string is formatted", "$.pattern: only a string is matched"],
            JsonSchemaSubset.SubsetProblems(Schema("""{"type":"integer","format":"date","pattern":"^1$"}""")));

        Assert.Empty(JsonSchemaSubset.SubsetProblems(Schema("""{"type":["string","null"],"format":"date","pattern":"^2"}""")));
    }

    /// <summary>
    /// An object's keys - properties, required and additionalProperties - are said of an object alone, as every
    /// other key is of its type, so a schema that names properties says an object and closes it, and one that
    /// does not is refused key by key: the document check never holds an answer to an object left open.
    /// </summary>
    [Fact]
    public void PropertiesRequiredAndAdditionalProperties_OnlyOnAnObject()
    {
        var untyped = Schema("""{"properties":{"verdict":{"enum":["pass","fail"]}},"required":["verdict"]}""");
        var answer = JsonNode.Parse("""{"verdict":"pass","notes":"x"}""");

        Assert.Equal(
            ["$.properties: only an object's properties are said", "$.required: only an object's properties are said"],
            JsonSchemaSubset.SubsetProblems(untyped));
        Assert.Throws<ArgumentException>("schema", () => JsonSchemaSubset.Problems(untyped, answer));

        Assert.Equal(
            ["$.additionalProperties: only an object's properties are said"],
            JsonSchemaSubset.SubsetProblems(Schema("""{"type":"string","additionalProperties":false}""")));

        var typed = Schema("""
            {"type":["object","null"],"additionalProperties":false,"properties":{"verdict":{"enum":["pass","fail"]}},"required":["verdict"]}
            """);

        Assert.Empty(JsonSchemaSubset.SubsetProblems(typed));
        Assert.Equal(["$.notes: is said by no property of the schema"], JsonSchemaSubset.Problems(typed, answer));
    }

    /// <summary>
    /// A definition reached through itself is refused at the reference that closes the loop - whether it names
    /// itself or comes back through another - and nowhere else.
    /// </summary>
    [Fact]
    public void ARefThatReachesItself_IsRefused()
    {
        Assert.Equal(
            ["$.$defs.node.properties.child.$ref: '#/$defs/node' reaches itself, and a definition never recurses"],
            JsonSchemaSubset.SubsetProblems(Schema("""
                {"type":"object","additionalProperties":false,"properties":{"child":{"$ref":"#/$defs/node"}},"$defs":{"node":{"type":"object","additionalProperties":false,"properties":{"child":{"$ref":"#/$defs/node"}}}}}
                """)));

        Assert.Equal(
            [
                "$.$defs.a.$ref: '#/$defs/b' reaches itself, and a definition never recurses",
                "$.$defs.b.$ref: '#/$defs/a' reaches itself, and a definition never recurses",
            ],
            JsonSchemaSubset.SubsetProblems(Schema("""
                {"$ref":"#/$defs/a","$defs":{"a":{"$ref":"#/$defs/b"},"b":{"$ref":"#/$defs/a"}}}
                """)));
    }

    /// <summary>
    /// A definition many references reach is walked once, where it is defined: its problem is said once, at its
    /// own path, never again at every reference to it.
    /// </summary>
    [Fact]
    public void ADefinitionReachedManyWays_IsWalkedOnce_WhereItIsDefined()
    {
        Assert.Equal(
            ["$.$defs.x: an object holds additionalProperties: false, saying every property is one it names"],
            JsonSchemaSubset.SubsetProblems(Schema("""
                {"type":"object","additionalProperties":false,"properties":{"a":{"$ref":"#/$defs/x"},"b":{"$ref":"#/$defs/x"}},"$defs":{"x":{"type":"object","properties":{}}}}
                """)));

        Assert.Empty(JsonSchemaSubset.SubsetProblems(Schema("""
            {"type":"object","additionalProperties":false,"properties":{"a":{"$ref":"#/$defs/x"},"b":{"$ref":"#/$defs/x"}},"$defs":{"x":{"type":"string"}}}
            """)));
    }

    /// <summary>
    /// Definitions that each refer to the next twice are walked in time: every one is walked once, never once
    /// for each of the two-to-the-depth ways of reaching it.
    /// </summary>
    [Fact]
    public async Task ADefinitionChainDoublingAtEveryStep_IsWalkedInTime()
    {
        var schema = Chain(32, next => new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = new JsonObject { ["a"] = Ref(next), ["b"] = Ref(next) },
        });

        var problems = await Task.Run(() => JsonSchemaSubset.SubsetProblems(schema), TestContext.Current.CancellationToken)
            .WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Empty(problems);
    }

    /// <summary>
    /// A document is checked in time against definitions whose every <c>anyOf</c> offers the next one twice: a
    /// definition is read once at each place in the document, so a value no shape answers costs the depth, not
    /// two to the depth - and so do its words: what each definition found at the place is said once, where it is first
    /// met, and the second shape that reads the place by it says so in a line, so the problem grows with the depth.
    /// </summary>
    [Fact]
    public async Task ADefinitionChainDoublingAtEveryStep_IsCheckedInTime()
    {
        const int Depth = 32;
        var schema = Chain(Depth, next => new JsonObject { ["anyOf"] = new JsonArray(Ref(next), Ref(next)) });

        var problems = await Task.Run(() => JsonSchemaSubset.Problems(schema, JsonNode.Parse("7")), TestContext.Current.CancellationToken)
            .WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        // Built from the innermost definition out: each level says the next one whole once, and names it the second time.
        var said = "$: 7 is not a string";

        for (var level = Depth - 1; level >= 0; level--)
        {
            said = $"$: answers none of the 2 shapes its schema offers - shape 1 ({said}), shape 2 ($: does not answer '#/$defs/d{level + 1}', as said above)";
        }

        Assert.Equal([said], problems);
        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("\"x\"")));
    }

    /// <summary>
    /// A <c>$ref</c> stands alone: what is said beside it is refused key by key, since the drafts disagree on
    /// whether it is read, while words that say nothing of a document - and the root's definitions - stand there.
    /// </summary>
    [Fact]
    public void WhatIsSaidBesideARef_IsRefused()
    {
        Assert.Equal(
            [
                "$.properties.a.type: is said beside $ref, which stands alone; say it in the definition",
                "$.properties.a.minLength: is said beside $ref, which stands alone; say it in the definition",
            ],
            JsonSchemaSubset.SubsetProblems(Schema("""
                {"type":"object","additionalProperties":false,"properties":{"a":{"$ref":"#/$defs/x","type":"object","description":"kept","minLength":1}},"$defs":{"x":{"type":"string"}}}
                """)));

        Assert.Empty(JsonSchemaSubset.SubsetProblems(Schema("""
            {"$ref":"#/$defs/x","title":"t","description":"d","default":"z","$defs":{"x":{"type":"string"}}}
            """)));
    }

    /// <summary>Definitions are held at the root alone, where a <c>$ref</c> finds them; one held lower is refused.</summary>
    [Fact]
    public void DefinitionsHeldBelowTheRoot_AreRefused()
    {
        Assert.Equal(
            ["$.properties.a.$defs: definitions are held at the schema's root, where '#/$defs/name' finds them"],
            JsonSchemaSubset.SubsetProblems(Schema("""
                {"type":"object","additionalProperties":false,"properties":{"a":{"type":"string","$defs":{"x":{"type":"string"}}}}}
                """)));
    }

    /// <summary>
    /// The document check refuses a schema the subset check refuses - one that is no object, names a definition
    /// it lacks, or a format nothing checks - as its caller's defect, never passing a document by it.
    /// </summary>
    [Fact]
    public void ASchemaWithSubsetProblems_IsRefusedByTheDocumentCheck()
    {
        foreach (var (schema, problem) in (IReadOnlyList<(string, string)>)
            [
                ("true", "$: a schema is a JSON object"),
                ("""{"$ref":"#/$defs/nowhere"}""", "$.$ref: '#/$defs/nowhere' names no definition of this schema"),
                ("""{"type":"string","format":"email"}""", "$.format: is not one of date-time, date, uuid"),
            ])
        {
            var thrown = Assert.Throws<ArgumentException>("schema", () => JsonSchemaSubset.Problems(Schema(schema), JsonNode.Parse("\"x\"")));

            Assert.Equal($"The schema is not one this engine reads, so no document is held to it: {problem}. (Parameter 'schema')", thrown.Message);
        }
    }

    /// <summary>A malformed type is refused as a problem, never thrown: the walk answers over whatever was parsed.</summary>
    [Fact]
    public void AMalformedType_IsAProblem_NeverAThrow()
    {
        Assert.Equal(
            ["$.type: is not one of object, array, string, integer, number, boolean, null or one of them with null"],
            JsonSchemaSubset.SubsetProblems(Schema("""{"type":[1,"null"]}""")));
    }

    /// <summary><c>const</c> holds null where it says null, and refuses everything else.</summary>
    [Fact]
    public void AConstOfNull_HoldsNullOnly()
    {
        var schema = Schema("""{"const":null}""");

        Assert.Empty(JsonSchemaSubset.SubsetProblems(schema));
        Assert.Empty(JsonSchemaSubset.Problems(schema, null));
        Assert.Equal(["$: 3 is not null"], JsonSchemaSubset.Problems(schema, JsonNode.Parse("3")));
    }

    /// <summary>
    /// What a schema says beside <c>anyOf</c> holds whether or not a shape answers: a type, an <c>enum</c>, each
    /// refuses a value a shape takes.
    /// </summary>
    [Fact]
    public void WhatASchemaSaysBesideAnyOf_IsCheckedToo()
    {
        var typed = Schema("""{"anyOf":[{"type":"string"},{"type":"integer"}],"type":"integer"}""");

        Assert.Empty(JsonSchemaSubset.SubsetProblems(typed));
        Assert.Empty(JsonSchemaSubset.Problems(typed, JsonNode.Parse("7")));
        Assert.Equal(["$: \"7\" is not an integer"], JsonSchemaSubset.Problems(typed, JsonNode.Parse("\"7\"")));
        Assert.Equal(
            ["$: answers none of the 2 shapes its schema offers - shape 1 ($: true is not a string), shape 2 ($: true is not an integer)", "$: true is not an integer"],
            JsonSchemaSubset.Problems(typed, JsonNode.Parse("true")));

        var listed = Schema("""{"anyOf":[{"type":"string"}],"enum":["a"]}""");

        Assert.Empty(JsonSchemaSubset.Problems(listed, JsonNode.Parse("\"a\"")));
        Assert.Equal(["$: \"z\" is not one of \"a\""], JsonSchemaSubset.Problems(listed, JsonNode.Parse("\"z\"")));
    }

    /// <summary>
    /// A schema that says nothing of an object's properties itself refuses none of them: the shape of its
    /// <c>anyOf</c> that names them speaks for them.
    /// </summary>
    [Fact]
    public void ASchemaSayingNothingOfProperties_LeavesThemToItsShapes()
    {
        var schema = Schema("""
            {"anyOf":[{"type":"object","additionalProperties":false,"properties":{"a":{"type":"integer"}}}]}
            """);

        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"a":1}""")));
        Assert.Equal(
            ["$: answers none of the 1 shape its schema offers - shape 1 ($.a: \"x\" is not an integer)"],
            JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"a":"x"}""")));
    }

    /// <summary>Every break a document can make is named at the document's own path.</summary>
    [Fact]
    public void EveryBreakADocumentMakes_IsNamedAtItsOwnPath()
    {
        var schema = JsonNode.Parse("""
            {
                "type": "object",
                "additionalProperties": false,
                "required": ["findings"],
                "properties": {
                    "findings": {
                        "type": "array",
                        "minItems": 1,
                        "items": {
                            "type": "object",
                            "additionalProperties": false,
                            "required": ["severity"],
                            "properties": {
                                "severity": {"enum": ["critical", "high", "medium", "low", "nit"]},
                                "where": {"type": "string", "format": "uuid"}
                            }
                        }
                    },
                    "title": {"type": ["string", "null"]}
                }
            }
            """);

        var problems = JsonSchemaSubset.Problems(schema!, JsonNode.Parse("""
            {"findings": [{"severity": "urgent"}], "extra": 1}
            """));

        Assert.Equal(
            [
                "$.findings[0].severity: \"urgent\" is not one of \"critical\", \"high\", \"medium\", \"low\", \"nit\"",
                "$.extra: is said by no property of the schema",
            ],
            problems);

        Assert.Empty(JsonSchemaSubset.Problems(schema!, JsonNode.Parse("""
            {"findings": [{"severity": "low", "where": "2f8e5a6b-9c4d-4e8a-a3b2-1d0c9e8f7a6b"}], "title": null}
            """)));

        Assert.Equal(
            ["$.findings[0].where: \"not-a-uuid\" is not a uuid"],
            JsonSchemaSubset.Problems(schema!, JsonNode.Parse("""
                {"findings": [{"severity": "low", "where": "not-a-uuid"}]}
                """)));

        Assert.Equal(
            ["$.findings: holds 0 items and at least 1 is asked"],
            JsonSchemaSubset.Problems(schema!, JsonNode.Parse("""{"findings": []}""")));

        Assert.Equal(
            ["$: 'findings' is required and missing"],
            JsonSchemaSubset.Problems(schema!, JsonNode.Parse("""{"title": "x"}""")));

        Assert.Equal(
            [
                "$.findings: holds 0 items and at least 1 is asked",
                "$.title: 3 is not a string or null",
            ],
            JsonSchemaSubset.Problems(schema!, JsonNode.Parse("""{"findings": [], "title": 3}""")));
    }

    /// <summary>An array longer than its <c>maxItems</c> is refused, naming how many it holds and how many are taken.</summary>
    [Fact]
    public void AnArrayLongerThanItsMaxItems_IsRefused()
    {
        var schema = Schema("""{"type":"array","maxItems":2,"items":{"type":"integer"}}""");

        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("[1,2]")));
        Assert.Equal(["$: holds 3 items and at most 2 are taken"], JsonSchemaSubset.Problems(schema, JsonNode.Parse("[1,2,3]")));
        Assert.Equal(
            ["$: holds 2 items and at most 1 is taken"],
            JsonSchemaSubset.Problems(Schema("""{"type":"array","maxItems":1}"""), JsonNode.Parse("[1,2]")));
    }

    /// <summary>
    /// An integer is any number with no fraction, as JSON Schema means one: <c>7.0</c> is one, and so is a number written
    /// with an exponent that leaves no fraction, or one too large for any machine number; one with a fraction is refused,
    /// however far down its fraction lies.
    /// </summary>
    [Theory]
    [InlineData("7", true)]
    [InlineData("7.0", true)]
    [InlineData("-0.0", true)]
    [InlineData("1.5e1", true)]
    [InlineData("100E-2", true)]
    [InlineData("1e400", true)]
    [InlineData("123456789012345678901234567890", true)]
    [InlineData("7.5", false)]
    [InlineData("1.25e1", false)]
    [InlineData("150e-2", false)]
    [InlineData("1e-400", false)]
    [InlineData("1.0000000000000000000000000000001", false)]
    public void AnInteger_IsAnyNumberWithNoFraction(string number, bool holds)
    {
        var problems = JsonSchemaSubset.Problems(Schema("""{"type":"integer"}"""), JsonNode.Parse(number));

        Assert.Equal(holds ? [] : [$"$: {number} is not an integer"], problems);
    }

    /// <summary>
    /// A number's bounds - <c>minimum</c>, <c>maximum</c> - are said of an integer or a number alone, each a number, and a
    /// document's number is held to them exactly however either is written: <c>1e2</c> is a hundred, a bound of more digits
    /// than any machine number holds is read digit by digit, and one past either bound is refused naming it.
    /// </summary>
    [Fact]
    public void ANumbersBounds_AreSaidOfANumberAlone_AndHeldExactlyHoweverWritten()
    {
        Assert.Equal(
            [
                "$.minimum: only a number's value is bounded",
                "$.maximum: only a number's value is bounded",
            ],
            JsonSchemaSubset.SubsetProblems(Schema("""{"type":"string","minimum":1,"maximum":2}""")));
        Assert.Equal(
            ["$.minimum: is not a number", "$.maximum: is not a number"],
            JsonSchemaSubset.SubsetProblems(Schema("""{"type":"integer","minimum":"1","maximum":null}""")));
        Assert.Empty(JsonSchemaSubset.SubsetProblems(Schema("""{"type":["number","null"],"minimum":-0.5,"maximum":1e2}""")));

        var integer = Schema("""{"type":"integer","minimum":1,"maximum":1e2}""");

        foreach (var holds in new[] { "1", "1.0", "100", "100.0", "1e2", "0.01e4" })
        {
            Assert.Empty(JsonSchemaSubset.Problems(integer, JsonNode.Parse(holds)));
        }

        Assert.Equal(["$: 0 is less than 1, the least it may be"], JsonSchemaSubset.Problems(integer, JsonNode.Parse("0")));
        Assert.Equal(["$: -5 is less than 1, the least it may be"], JsonSchemaSubset.Problems(integer, JsonNode.Parse("-5")));
        Assert.Equal(["$: 101 is more than 1e2, the most it may be"], JsonSchemaSubset.Problems(integer, JsonNode.Parse("101")));

        var nine = Schema("""{"type":"number","maximum":9}""");

        Assert.Equal(["$: 1e999999999 is more than 9, the most it may be"], JsonSchemaSubset.Problems(nine, JsonNode.Parse("1e999999999")));
        Assert.Equal(["$: 1e99999999999999999999 is more than 9, the most it may be"], JsonSchemaSubset.Problems(nine, JsonNode.Parse("1e99999999999999999999")));

        var wide = Schema("""{"type":"number","minimum":-123456789012345678901234567890.5,"maximum":99999999999999999999999999999999999999}""");

        Assert.Empty(JsonSchemaSubset.Problems(wide, JsonNode.Parse("-123456789012345678901234567890.4")));
        Assert.Empty(JsonSchemaSubset.Problems(wide, JsonNode.Parse("99999999999999999999999999999999999999")));
        Assert.Equal(
            ["$: -123456789012345678901234567890.6 is less than -123456789012345678901234567890.5, the least it may be"],
            JsonSchemaSubset.Problems(wide, JsonNode.Parse("-123456789012345678901234567890.6")));
        Assert.Equal(
            ["$: 100000000000000000000000000000000000000 is more than 99999999999999999999999999999999999999, the most it may be"],
            JsonSchemaSubset.Problems(wide, JsonNode.Parse("100000000000000000000000000000000000000")));
    }

    /// <summary>
    /// Two JSON numbers are ordered exactly however each is written - by sign, then magnitude, a zero of either sign
    /// one number - in work linear in their digits, an exponent of any length read as the number it writes, added digit by
    /// digit to where the digits put the point, so an exponent past what a long holds orders exactly too; and an exponent
    /// that undoes exactly where the digits put the point - <c>5e-1</c>, <c>10e-2</c> - leaves the point at none, as the
    /// number written without it does.
    /// </summary>
    [Theory]
    [InlineData("1e2", "100.0", 0)]
    [InlineData("-0", "0.0e5", 0)]
    [InlineData("0.05", "5e-2", 0)]
    [InlineData("0.15", "0.2", -1)]
    [InlineData("12", "1.2e1", 0)]
    [InlineData("-3", "-2.5", -1)]
    [InlineData("-1e400", "1e-400", -1)]
    [InlineData("1e400", "9e399", 1)]
    [InlineData("1e999999999", "2e999999999", -1)]
    [InlineData("1e99999999999999999999", "9e99999999999999999998", 1)]
    [InlineData("123456789012345678901234567890", "123456789012345678901234567891", -1)]
    [InlineData("10e99999999999999999999", "1e100000000000000000000", 0)]
    [InlineData("0.01e-99999999999999999998", "1e-100000000000000000000", 0)]
    [InlineData("0.01e-99999999999999999998", "1e-99999999999999999999", -1)]
    [InlineData("-123.4e+00000000000000000000000001", "-1234", 0)]
    [InlineData("1e-10", "0.0000000001", 0)]
    [InlineData("5e-1", "0.5", 0)]
    [InlineData("-0.05e1", "-0.5", 0)]
    [InlineData("10e-2", "0.1", 0)]
    public void TwoNumbers_AreOrderedExactly_HoweverEachIsWritten(string first, string second, int order)
    {
        Assert.Equal(order, JsonSchemaSubset.CompareNumbers(first, second));
        Assert.Equal(-order, JsonSchemaSubset.CompareNumbers(second, first));
    }

    /// <summary>
    /// Two JSON numbers are ordered in work linear in what is written, however long their exponents: each exponent read as
    /// the digits it writes (a step each), added to or taken from where the digits put the point column by column (a step
    /// each), and the two points compared character by character (a step each) - never parsed into a number of its own,
    /// whose work no step counts and grows faster than its digits. Counted at exponents of 1,000, 2,000 and 3,000 digits,
    /// raised and lowered, so a sum made faster than its columns, or an exponent made into a number, is red: the steps are
    /// exactly the digits read, the columns gone through and the characters compared.
    /// </summary>
    [Fact]
    public void TwoNumbers_AreOrderedInWorkLinearInTheirExponents_NeverMadeIntoANumberOfTheirOwn()
    {
        // 1e(10^n - 1) against 1e(10^n): the exponents read (n and n + 1 digits), each point made by a column more than its
        // exponent's digits, the points (n + 1 digits each) compared to their last.
        var raised = LinearWork.Holds(
            size =>
            {
                var (first, second) = ($"1e{new string('9', size)}", $"1e1{new string('0', size)}");
                return () => Assert.Equal(-1, JsonSchemaSubset.CompareNumbers(first, second));
            },
            1000,
            "two numbers raised by exponents of a size");

        // 1e-(10^n - 1) against 1e-(10^n): the exponents read, each point taken column by column from its exponent's digits,
        // the points (n digits each) compared to their last.
        var lowered = LinearWork.Holds(
            size =>
            {
                var (first, second) = ($"1e-{new string('9', size)}", $"1e-1{new string('0', size)}");
                return () => Assert.Equal(1, JsonSchemaSubset.CompareNumbers(first, second));
            },
            1000,
            "two numbers lowered by exponents of a size");

        Assert.Equal([5_007L, 10_007L, 15_007L], raised);
        Assert.Equal([5_004L, 10_004L, 15_004L], lowered);
    }

    /// <summary>
    /// Two JSON numbers whose points stand alike are told so by the one counted comparison of their points - a step each
    /// character - and then ordered by their digits, never by a second comparison of the points that no step counts.
    /// Counted at exponents of 1,000, 2,000 and 3,000 digits, raised and lowered, the steps exactly the digits read, the
    /// columns gone through and the characters compared. Red where whether the points stand alike is asked apart from
    /// their order.
    /// </summary>
    [Fact]
    public void TwoNumbersWhosePointsStandAlike_AreToldSoByTheOneCountedComparisonOfTheirPoints()
    {
        // 1e(10^n - 1) against 1.5e(10^n - 1): each exponent read (n digits) and its point made by n + 1 columns, the points
        // (n + 1 digits each) compared to their last and found alike, then the digits 1 and 15 by one character.
        var raised = LinearWork.Holds(
            size =>
            {
                var (first, second) = ($"1e{new string('9', size)}", $"1.5e{new string('9', size)}");
                return () => Assert.Equal(-1, JsonSchemaSubset.CompareNumbers(first, second));
            },
            1000,
            "two numbers raised alike by exponents of a size");

        // 1e-(10^n - 1) against 1.5e-(10^n - 1): each exponent read, its point taken by n columns, the points (n digits
        // each) compared to their last and found alike, then the digits by one character.
        var lowered = LinearWork.Holds(
            size =>
            {
                var (first, second) = ($"1e-{new string('9', size)}", $"1.5e-{new string('9', size)}");
                return () => Assert.Equal(-1, JsonSchemaSubset.CompareNumbers(first, second));
            },
            1000,
            "two numbers lowered alike by exponents of a size");

        Assert.Equal([5_006L, 10_006L, 15_006L], raised);
        Assert.Equal([5_003L, 10_003L, 15_003L], lowered);
    }

    /// <summary>
    /// A JSON number is whole wherever its digits leave no fraction, however it is written - a point, an exponent, more
    /// than a long holds - by the one reading of a whole number the schema's <c>integer</c> holds a document to
    /// (<see cref="JsonSchemaSubset.IsWholeNumber"/>), never made into its digits; a fraction, and what is no number, are
    /// not. Red where a whole number the schema takes is called none, or one with a fraction is called whole.
    /// </summary>
    /// <param name="number">The value, as JSON writes it.</param>
    /// <param name="whole">Whether it is whole.</param>
    [Theory]
    [InlineData("6", true)]
    [InlineData("6.0", true)]
    [InlineData("6e0", true)]
    [InlineData("1.5e1", true)]
    [InlineData("60e-1", true)]
    [InlineData("100000000000000000000", true)]
    [InlineData("1e1000000000", true)]
    [InlineData("-0", true)]
    [InlineData("-7.0", true)]
    [InlineData("1000e-2", true)]
    [InlineData("1.25e2", true)]
    [InlineData("1E+20", true)]
    [InlineData("0e-99999999999999999999", true)]
    [InlineData("1e99999999999999999999", true)]
    [InlineData("6.5", false)]
    [InlineData("1.255e2", false)]
    [InlineData("1e-400", false)]
    [InlineData("12.5e-99999999999999999999", false)]
    [InlineData("\"6\"", false)]
    public void AJsonNumber_IsWhole_WhereItsDigitsLeaveNoFraction_HoweverItIsWritten(string number, bool whole)
        => Assert.Equal(whole, JsonSchemaSubset.IsWholeNumber(JsonNode.Parse(number)));

    /// <summary>
    /// Whether a JSON number is whole is read by the one reading of a number's digits and point the order of two numbers
    /// reads by, so the two never part on what a number is: its exponent read as the digits it writes (a step each), added
    /// to or taken from where the digits put the point column by column (a step each), and the point held to the count of
    /// its digits - in work linear in the exponent's length, never by a parse of its own that no step counts. Counted at
    /// exponents of 1,000, 2,000 and 3,000 digits, raised and lowered, the steps exactly the digits read and the columns
    /// gone through. Red where whether a number is whole is read by a parse of its own.
    /// </summary>
    [Fact]
    public void AJsonNumber_IsReadWhole_ByTheOneReadingOfItsPoint_InWorkLinearInItsExponent()
    {
        // 1e(10^n - 1): the exponent read (n digits), the point made by a column more than them, held to one digit.
        var raised = LinearWork.Holds(
            size =>
            {
                var number = JsonNode.Parse($"1e{new string('9', size)}");
                return () => Assert.True(JsonSchemaSubset.IsWholeNumber(number));
            },
            1000,
            "a number raised by an exponent of a size");

        // 1e-(10^n - 1): the exponent read, the point taken column by column from its digits, below the one digit.
        var lowered = LinearWork.Holds(
            size =>
            {
                var number = JsonNode.Parse($"1e-{new string('9', size)}");
                return () => Assert.False(JsonSchemaSubset.IsWholeNumber(number));
            },
            1000,
            "a number lowered by an exponent of a size");

        Assert.Equal([2_003L, 4_003L, 6_003L], raised);
        Assert.Equal([2_002L, 4_002L, 6_002L], lowered);
    }

    /// <summary>
    /// A whole JSON number's value is read exactly as it is written - a point, an exponent, digits past 2^53 - by the one
    /// exact reader of a whole number's value (<see cref="JsonSchemaSubset.WholeValue"/>), from the least to the most a long
    /// holds; a fraction, a number a long does not hold, and what is no number read as none. Red where the value is read
    /// through a double, which reads 9007199254740993 as 9007199254740992, or where a number past a long reads as another.
    /// </summary>
    /// <param name="number">The value, as JSON writes it.</param>
    /// <param name="value">Its value, in digits; none where it reads as none.</param>
    [Theory]
    [InlineData("7", "7")]
    [InlineData("7.0", "7")]
    [InlineData("7e0", "7")]
    [InlineData("0.7e1", "7")]
    [InlineData("700e-2", "7")]
    [InlineData("-0", "0")]
    [InlineData("0e-99999999999999999999", "0")]
    [InlineData("-12.5e1", "-125")]
    [InlineData("9007199254740993", "9007199254740993")]
    [InlineData("9223372036854775807", "9223372036854775807")]
    [InlineData("922337203685477580.7e1", "9223372036854775807")]
    [InlineData("-9223372036854775808", "-9223372036854775808")]
    [InlineData("9223372036854775808", null)]
    [InlineData("-9223372036854775809", null)]
    [InlineData("9999999999999999999", null)]
    [InlineData("1e19", null)]
    [InlineData("1e400", null)]
    [InlineData("1e99999999999999999999", null)]
    [InlineData("7.5", null)]
    [InlineData("1e-400", null)]
    [InlineData("\"7\"", null)]
    public void AWholeNumbersValue_IsReadExactlyAsWritten_WhereALongHoldsIt(string number, string? value)
        => Assert.Equal(value is null ? null : long.Parse(value, System.Globalization.CultureInfo.InvariantCulture), JsonSchemaSubset.WholeValue(JsonNode.Parse(number)));

    /// <summary>
    /// A whole number's digits are read exactly as JSON writes it, at any size - its digits, with the zeros after them to its
    /// point, after a '-' below zero, zero as 0 however it is written - by the one reading of a number's digits and point
    /// the schema's integer reads by, so a whole number a schema took reaches a reader of its digits (run_runner's integer
    /// inputs) as the number it took; a fraction and what is no number have none.
    /// </summary>
    [Theory]
    [InlineData("7", "7")]
    [InlineData("7.0", "7")]
    [InlineData("0.7e1", "7")]
    [InlineData("700e-2", "7")]
    [InlineData("1e2", "100")]
    [InlineData("1.5E+3", "1500")]
    [InlineData("-0", "0")]
    [InlineData("0.000e-99999999999999999999", "0")]
    [InlineData("-12.5e1", "-125")]
    [InlineData("1234567890123456789012345678901234567890", "1234567890123456789012345678901234567890")]
    [InlineData("0.12345678901234567890123e23", "12345678901234567890123")]
    [InlineData("7.5", null)]
    [InlineData("1e-1", null)]
    [InlineData("\"7\"", null)]
    [InlineData("true", null)]
    public void AWholeNumbersDigits_AreReadExactlyAsWritten_AtAnySize(string number, string? digits)
        => Assert.Equal(digits, JsonSchemaSubset.WholeDigits(JsonNode.Parse(number), "-1e60", "1e60"));

    /// <summary>
    /// A whole number's digits are asked with the bounds its reader holds it to, so no reader asks for the digits of a
    /// number none bounds: one at either bound has its digits, and one below its least or past its most has none - its
    /// places never written, however many its exponent says, in work linear in what is written. Red where the digits are
    /// written before the bounds are held, or a bound is left unheld: an exponent of a thousand nines says more places than
    /// a text holds, and the count is held to a step a character it writes.
    /// </summary>
    [Fact]
    public void AWholeNumbersDigits_AreAskedWithinItsBounds_AndNoneArePastThem_InWorkLinearInWhatIsWritten()
    {
        Assert.Equal(
            ["0", "9223372036854775807", null, null, "5", "-5", null],
            [
                JsonSchemaSubset.WholeDigits(JsonNode.Parse("0"), "0", "9223372036854775807"),
                JsonSchemaSubset.WholeDigits(JsonNode.Parse("9.223372036854775807e18"), "0", "9223372036854775807"),
                JsonSchemaSubset.WholeDigits(JsonNode.Parse("9223372036854775808"), "0", "9223372036854775807"),
                JsonSchemaSubset.WholeDigits(JsonNode.Parse("-1"), "0", "9223372036854775807"),
                JsonSchemaSubset.WholeDigits(JsonNode.Parse("5"), "-5", "5"),
                JsonSchemaSubset.WholeDigits(JsonNode.Parse("-0.5e1"), "-5", "5"),
                JsonSchemaSubset.WholeDigits(JsonNode.Parse("-6"), "-5", "5"),
            ]);

        foreach (var sign in new[] { string.Empty, "-" })
        {
            LinearWork.Holds(
                size =>
                {
                    var number = JsonNode.Parse($"{sign}1e{new string('9', size)}");
                    return () => Assert.Null(JsonSchemaSubset.WholeDigits(number, "0", "9223372036854775807"));
                },
                1000,
                $"the digits of {sign}1e and an exponent of a size, past its bounds",
                most: size => (10L * size) + 1_000);
        }
    }

    /// <summary>
    /// A whole number's value is read by the one reading of a number's digits and point, the one whether it is whole reads
    /// by, so the two never part: its exponent read as the digits it writes (a step each), added to or taken from where the
    /// digits put the point column by column (a step each), the point held to the count of its digits and to the places a
    /// long's digits reach - in work linear in the exponent's length, never by a parse of its own that no step counts.
    /// Counted at exponents of 1,000, 2,000 and 3,000 digits, raised and lowered, the steps exactly the digits read and the
    /// columns gone through. Red where the exponent is read, or the point made or held, by a parse that counts no step or by
    /// work that grows faster than the exponent's length; a value read by a parse of its own beside the one reading is red
    /// on the row that counts the places a value is read by
    /// (<see cref="AWholeNumbersValue_IsItsPlacesAsTheOneReadingGivesThem_AStepEach"/>).
    /// </summary>
    [Fact]
    public void AWholeNumbersValue_IsReadByTheOneReadingOfItsPoint_InWorkLinearInItsExponent()
    {
        // 1e(10^n - 1): the exponent read (n digits), the point made by a column more than them, held to one digit and
        // found past the places a long reaches by its length alone.
        var raised = LinearWork.Holds(
            size =>
            {
                var number = JsonNode.Parse($"1e{new string('9', size)}");
                return () => Assert.Null(JsonSchemaSubset.WholeValue(number));
            },
            1000,
            "a number raised by an exponent of a size");

        // 1e-(10^n - 1): the exponent read, the point taken column by column from its digits, below the one digit.
        var lowered = LinearWork.Holds(
            size =>
            {
                var number = JsonNode.Parse($"1e-{new string('9', size)}");
                return () => Assert.Null(JsonSchemaSubset.WholeValue(number));
            },
            1000,
            "a number lowered by an exponent of a size");

        Assert.Equal([2_003L, 4_003L, 6_003L], raised);
        Assert.Equal([2_002L, 4_002L, 6_002L], lowered);
    }

    /// <summary>
    /// A whole number's value is its places as the one reading of a number's digits and point gives them - a step each
    /// place, at most the nineteen a long's digits reach - never a parse of its own: 7 is the one place read beside the
    /// reading's three steps (its point written, made again from its digits' count and compared), and 9223372036854775807
    /// its nineteen places beside the reading's eight (the point's two digits written twice and compared twice, once
    /// against the places a long's digits reach). Red where the value is read by a parse of its own beside the one
    /// reading - decimal's, which counts no step - or its places are read uncounted.
    /// </summary>
    [Fact]
    public void AWholeNumbersValue_IsItsPlacesAsTheOneReadingGivesThem_AStepEach()
    {
        var seven = JsonNode.Parse("7");
        var most = JsonNode.Parse("9223372036854775807");

        Assert.Equal(
            [4L, 27L],
            [DssHarness.Core.Work.Counted(() => Assert.Equal(7L, JsonSchemaSubset.WholeValue(seven))), DssHarness.Core.Work.Counted(() => Assert.Equal(long.MaxValue, JsonSchemaSubset.WholeValue(most)))]);
    }

    /// <summary>A schema that writes a name twice is said so, at its root, and never as text that is no JSON.</summary>
    [Fact]
    public void ASchemaThatWritesANameTwice_IsSaidSo()
        => Assert.Equal(["$: 'type' is written twice; write it once"], JsonSchemaSubset.Whole("""{"type":"object","type":"array"}""").Problems);

    /// <summary>
    /// A count - <c>minItems</c>, <c>maxItems</c> - is a whole number from 0 however it is written: <c>2.0</c> is two,
    /// both where the schema is checked and where a document is held to it, and a fraction or a number below 0 is
    /// refused where the schema says it.
    /// </summary>
    [Fact]
    public void ACount_IsAWholeNumberFromNought_HoweverItIsWritten()
    {
        var schema = Schema("""{"type":"array","minItems":2.0,"maxItems":3e0}""");

        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("[1,2]")));
        Assert.Equal(["$: holds 1 item and at least 2 are asked"], JsonSchemaSubset.Problems(schema, JsonNode.Parse("[1]")));
        Assert.Equal(["$: holds 4 items and at most 3 are taken"], JsonSchemaSubset.Problems(schema, JsonNode.Parse("[1,2,3,4]")));
        Assert.Equal(
            ["$.minItems: is not a whole number from 0", "$.maxItems: is not a whole number from 0"],
            JsonSchemaSubset.SubsetProblems(JsonNode.Parse("""{"type":"array","minItems":2.5,"maxItems":-1}""")!));
    }

    /// <summary>
    /// A date-time is RFC 3339's: the time to the second with any fraction of it, <c>Z</c> or an offset always,
    /// <c>T</c> and <c>Z</c> in either case, every part in its range, and a leap second only in the last minute
    /// of a UTC day.
    /// </summary>
    [Theory]
    [InlineData("2026-10-18T10:00:00.123Z", true)]
    [InlineData("2026-10-18T10:00:00Z", true)]
    [InlineData("2026-10-18t10:00:00.1234567z", true)]
    [InlineData("2026-10-18T10:00:00.123456789+02:00", true)]
    [InlineData("2024-02-29T00:00:00-03:30", true)]
    [InlineData("1998-12-31T23:59:60Z", true)]
    [InlineData("1998-12-31T15:59:60.123-08:00", true)]
    [InlineData("2026-10-18T10:00:00", false)]
    [InlineData("2026-10-18 10:00:00Z", false)]
    [InlineData("2026-10-18T10:00:00.Z", false)]
    [InlineData("2026-10-18T10:00Z", false)]
    [InlineData("2026-10-18T10:00:00+0200", false)]
    [InlineData("2026-10-18T10:00:00Z ", false)]
    [InlineData("2026-02-29T10:00:00Z", false)]
    [InlineData("2026-10-18T24:00:00Z", false)]
    [InlineData("2026-10-18T10:60:00Z", false)]
    [InlineData("2026-10-18T10:00:00+24:00", false)]
    [InlineData("1998-12-31T23:58:60Z", false)]
    public void ADateTime_IsRfc3339s(string text, bool holds)
    {
        var problems = JsonSchemaSubset.Problems(Schema("""{"type":"string","format":"date-time"}"""), JsonValue.Create(text));

        Assert.Equal(holds ? [] : [$"$: \"{text}\" is not a date-time"], problems);
    }

    /// <summary>
    /// A date is RFC 3339's full-date: four, two and two digits, on a day its month holds - from the year 0000,
    /// which RFC 3339 writes and .NET's dates do not.
    /// </summary>
    [Theory]
    [InlineData("2026-01-15", true)]
    [InlineData("2024-02-29", true)]
    [InlineData("0000-02-29", true)]
    [InlineData("2026-02-29", false)]
    [InlineData("2026-04-31", false)]
    [InlineData("2026-13-01", false)]
    [InlineData("2026-1-15", false)]
    [InlineData("01/15/2026", false)]
    [InlineData("2026-01-15T00:00:00Z", false)]
    public void ADate_IsRfc3339sFullDate(string text, bool holds)
    {
        var problems = JsonSchemaSubset.Problems(Schema("""{"type":"string","format":"date"}"""), JsonValue.Create(text));

        Assert.Equal(holds ? [] : [$"$: \"{text}\" is not a date"], problems);
    }

    /// <summary>A uuid is written hyphenated, 8-4-4-4-12, in either case; braces, parentheses and no hyphens are refused.</summary>
    [Theory]
    [InlineData("2f8e5a6b-9c4d-4e8a-a3b2-1d0c9e8f7a6b", true)]
    [InlineData("2F8E5A6B-9C4D-4E8A-A3B2-1D0C9E8F7A6B", true)]
    [InlineData("{2f8e5a6b-9c4d-4e8a-a3b2-1d0c9e8f7a6b}", false)]
    [InlineData("(2f8e5a6b-9c4d-4e8a-a3b2-1d0c9e8f7a6b)", false)]
    [InlineData("2f8e5a6b9c4d4e8aa3b21d0c9e8f7a6b", false)]
    [InlineData("2f8e5a6b-9c4d-4e8a-a3b2-1d0c9e8f7a6g", false)]
    [InlineData(" 2f8e5a6b-9c4d-4e8a-a3b2-1d0c9e8f7a6b", false)]
    public void AUuid_IsWrittenHyphenated(string text, bool holds)
    {
        var problems = JsonSchemaSubset.Problems(Schema("""{"type":"string","format":"uuid"}"""), JsonValue.Create(text));

        Assert.Equal(holds ? [] : [$"$: \"{text}\" is not a uuid"], problems);
    }

    /// <summary>
    /// A pattern is read as ECMA-262 reads it: <c>$</c> is the end of the text alone, never the place before a
    /// final line feed; <c>.</c> takes no line terminator; <c>\d</c> and <c>\w</c> are ASCII; an identity escape
    /// is its character; <c>\s</c> is ECMA-262's white space and <c>\S</c> its complement, in a class or out;
    /// within a class, or escaped, <c>$</c> and <c>.</c> are characters; and a class closes at its first
    /// <c>]</c>, so <c>[]</c> is the empty class nothing answers, <c>[^]</c> takes any one character, and
    /// <c>[a-z-[aeiou]]</c> is a class and a <c>]</c>, never .NET's subtraction. A control escape is the character its
    /// letter's code codes by its remainder by 32 - within a class after a digit or <c>_</c> too - and a <c>\c</c> before
    /// anything else a backslash, its <c>c</c> and what follows read on, as ECMA-262's Annex B reads them with no flags
    /// (EcmaPattern.Control), where .NET reads a control character after any of <c>@</c> to <c>_</c>.
    /// </summary>
    [Theory]
    [InlineData(@"^[a-z]+$", "abc", null)]
    [InlineData(@"^[a-z]+$", "abc\n", "\"abc\\n\"")]
    [InlineData(@"^.$", "a", null)]
    [InlineData(@"^.$", "\r", "\"\\r\"")]
    [InlineData(@"^\d+$", "٤", "\"٤\"")]
    [InlineData(@"^\w+$", "é", "\"é\"")]
    [InlineData(@"^\q$", "q", null)]
    [InlineData(@"^[$.]+$", "$.", null)]
    [InlineData(@"^a\$\.$", "a$.", null)]
    [InlineData(@"^a\$\.$", "a$x", "\"a$x\"")]
    [InlineData(@"[]a]", "]a", "\"]a\"")]
    [InlineData(@"^[^]$", "x", null)]
    [InlineData(@"^[^]$", "x\n", "\"x\\n\"")]
    [InlineData(@"^\s$", "\uFEFF", null)]
    [InlineData(@"^\s$", "\u2028", null)]
    [InlineData(@"^\S+$", "a\u00A0b", "\"a\\u00A0b\"")]
    [InlineData(@"^[\s]$", "\u00A0", null)]
    [InlineData(@"^[\S]+$", "a\u3000b", "\"a\\u3000b\"")]
    [InlineData(@"^[x\S]+$", "x-y", null)]
    [InlineData(@"^[x\S]+$", "x\u00A0", "\"x\\u00A0\"")]
    [InlineData(@"^[^\S]$", "\u00A0", null)]
    [InlineData(@"^[^a\S]$", "\u00A0", null)]
    [InlineData(@"^[^ \S]$", " ", "\" \"")]
    [InlineData(@"^[a-z-[aeiou]]$", "b]", null)]
    [InlineData(@"^[a-z-[aeiou]]$", "b", "\"b\"")]
    [InlineData(@"^[\A\Z\z\G]+$", "AZzG", null)]
    [InlineData(@"^a\<b$", "a<b", null)]
    [InlineData(@"^(a)\2$", "a\u0002", null)]
    [InlineData(@"^(a)\12$", "a\n", null)]
    [InlineData(@"^(a)\18$", "a\u00018", null)]
    [InlineData(@"^[\c@]+$", @"\c@", null)]
    [InlineData(@"^[\c@]$", "\u0000", "\"\\u0000\"")]
    [InlineData(@"^x\c_$", @"x\c_", null)]
    [InlineData(@"^x\c_$", "x\u001F", "\"x\\u001F\"")]
    [InlineData(@"^\c[a]$", @"\ca", null)]
    [InlineData(@"^\c[a]$", "\u001Ba]", "\"\\u001Ba]\"")]
    [InlineData(@"^a\c$", @"a\c", null)]
    [InlineData(@"^[\c]+$", @"c\", null)]
    [InlineData(@"^\cJ\cj$", "\n\n", null)]
    [InlineData(@"^[\c1\c_]+$", "\u0011\u001F", null)]
    [InlineData(@"^[\cA-\cZ]+$", "\u0001\u001A", null)]
    [InlineData(@"^[\cA-\cZ]$", "\u000D", null)]
    [InlineData(@"^[\cA-\cZ]$", "\u001B", "\"\\u001B\"")]
    public void APattern_IsReadAsEcma262ReadsIt(string pattern, string text, string? refused)
    {
        var schema = new JsonObject { ["type"] = "string", ["pattern"] = pattern };
        IReadOnlyList<string> expected = refused is null ? [] : [$"$: {refused} does not match its pattern"];

        Assert.Equal(expected, JsonSchemaSubset.Problems(schema, JsonValue.Create(text)));
    }

    /// <summary>
    /// A pattern ECMA-262 does not write - an inline option, a comment, an atomic group - or one that cannot be read at
    /// all is refused where the schema says it, naming it, and a named group, which both dialects write, is read.
    /// </summary>
    [Theory]
    [InlineData("(?i)abc", "$.pattern: '(?i' is not ECMA-262, the dialect a pattern is written in")]
    [InlineData("(?#note)a$", "$.pattern: '(?#' is not ECMA-262, the dialect a pattern is written in")]
    [InlineData("(?>a)", "$.pattern: '(?>' is not ECMA-262, the dialect a pattern is written in")]
    [InlineData("(?<a-b>c)", "$.pattern: '(?<' is not ECMA-262, the dialect a pattern is written in")]
    [InlineData("(", "$.pattern: the pattern '(' is no regular expression .NET reads")]
    [InlineData("[b-a]", "$.pattern: the pattern '[b-a]' is no regular expression .NET reads")]
    [InlineData("(?<name>a)(?:b)", null)]
    public void APatternNotEcma262Writes_IsRefusedWhereTheSchemaIs(string pattern, string? problem)
    {
        var schema = new JsonObject { ["type"] = "string", ["pattern"] = pattern };
        IReadOnlyList<string> expected = problem is null ? [] : [problem];

        Assert.Equal(expected, JsonSchemaSubset.SubsetProblems(schema));
    }

    /// <summary>
    /// What .NET, which runs a pattern, reads one way and ECMA-262 another is refused where the schema says it, rather
    /// than read either way: .NET's anchors outside a class, its categories, bell and escape character in a class or
    /// out, its spellings of a backreference beside ECMA-262's <c>\k&lt;name&gt;</c>, and a backreference by number
    /// whose number in angle brackets ECMA-262 does not write. What both read alike is read, and a number escaped past the
    /// pattern's groups is the character its octal digits code (<see cref="APattern_IsReadAsEcma262ReadsIt"/>).
    /// </summary>
    [Theory]
    [InlineData(@"\Aabc", @"\A")]
    [InlineData(@"abc\Z", @"\Z")]
    [InlineData(@"abc\z", @"\z")]
    [InlineData(@"\Gabc", @"\G")]
    [InlineData(@"^\p{L}+$", @"\p")]
    [InlineData(@"^\P{L}+$", @"\P")]
    [InlineData(@"^[\p{L}]+$", @"\p")]
    [InlineData(@"^[^\P{Lu}]$", @"\P")]
    [InlineData(@"^\a$", @"\a")]
    [InlineData(@"^[\e]$", @"\e")]
    [InlineData(@"^(?<x>a)\k'x'$", @"\k'x'")]
    [InlineData(@"^(?<x>a)\<x>$", @"\<x>")]
    [InlineData(@"^(?<x>a)\'x'$", @"\'x'")]
    [InlineData(@"^(a)\k<1>$", @"\k<1>")]
    public void APatternDotNetReadsOtherwise_IsRefusedWhereTheSchemaIs(string pattern, string written)
    {
        var schema = new JsonObject { ["type"] = "string", ["pattern"] = pattern };

        Assert.Equal(
            [$"$.pattern: '{written}' means one thing to .NET and another to ECMA-262, the dialect a pattern is written in"],
            JsonSchemaSubset.SubsetProblems(schema));
    }

    /// <summary>
    /// What .NET's linear-time matcher lacks - a backreference, by a number or by ECMA-262's <c>\k&lt;name&gt;</c>, a
    /// lookahead or a lookbehind - is refused where the schema says it, as that matcher says it, naming the pattern as the
    /// schema writes it: a pattern matched by backtracking could hold a check without end.
    /// </summary>
    [Theory]
    [InlineData(@"^(a)(?<x>b)\1$", "a backreference")]
    [InlineData(@"^(?<x>a)\k<x>$", "a backreference")]
    [InlineData(@"^(?<x>a)(b)\1$", "a backreference")]
    [InlineData(@"^\2(?<x>a)(b)$", "a backreference")]
    [InlineData("^a(?=b)", "a lookahead or lookbehind")]
    [InlineData("^a(?!b)", "a lookahead or lookbehind")]
    [InlineData("(?<=a)b$", "a lookahead or lookbehind")]
    [InlineData("(?<!a)b$", "a lookahead or lookbehind")]
    public void WhatTheLinearMatcherLacks_IsRefusedWhereTheSchemaIs(string pattern, string construct)
    {
        var schema = new JsonObject { ["type"] = "string", ["pattern"] = pattern };

        Assert.Equal(
            [$"$.pattern: the pattern '{pattern}' holds {construct}, which .NET's linear-time matcher lacks"],
            JsonSchemaSubset.SubsetProblems(schema));
    }

    /// <summary>
    /// A group's name given twice is refused where the schema says it - in one alternative or in two - since .NET reads
    /// it as one group and a provider refuses the schema outright, and the subset is what every client is sent. Names
    /// that differ are read.
    /// </summary>
    [Theory]
    [InlineData("^(?<x>a)(?<x>b)$", "x")]
    [InlineData("^(?<x>a)|(?<x>b)$", "x")]
    [InlineData("^(?<x>a)(?<y>b)(?:(?<y>c))$", "y")]
    public void AGroupNamedTwice_IsRefusedWhereTheSchemaIs(string pattern, string name)
    {
        var schema = new JsonObject { ["type"] = "string", ["pattern"] = pattern };

        Assert.Equal(
            [$"$.items.pattern: '(?<{name}>' names group '{name}' a second time, which a provider reading ECMA-262, the dialect a pattern is written in, refuses"],
            JsonSchemaSubset.SubsetProblems(new JsonObject { ["type"] = "array", ["items"] = schema }));
        Assert.Empty(JsonSchemaSubset.SubsetProblems(new JsonObject { ["type"] = "string", ["pattern"] = "^(?<x>a)(?<y>b)$" }));
    }

    /// <summary>
    /// A name no identifier spells is written in brackets, as JSON - in the schema's paths and the document's -
    /// so a name holding a dot is never read as two, and names and values are written as they were, escaping only
    /// what JSON itself must.
    /// </summary>
    [Fact]
    public void ANameNoIdentifierSpells_IsWrittenInBrackets()
    {
        Assert.Equal(
            ["$.properties[\"a.b\"]: an object holds additionalProperties: false, saying every property is one it names"],
            JsonSchemaSubset.SubsetProblems(Schema("""
                {"type":"object","additionalProperties":false,"properties":{"a.b":{"type":"object","properties":{}}}}
                """)));

        var schema = Schema("""
            {"type":"object","additionalProperties":false,"properties":{"a.b":{"type":"string"},"$x":{"enum":["a"]},"under_score1":{"type":"string"}}}
            """);

        Assert.Equal(
            [
                "$[\"a.b\"]: 3 is not a string",
                "$.$x: \"café\" is not one of \"a\"",
                "$.under_score1: 4 is not a string",
                "$[\"a\\\"b\"]: is said by no property of the schema",
                "$[\"café\"]: is said by no property of the schema",
                "$[\"1a\"]: is said by no property of the schema",
            ],
            JsonSchemaSubset.Problems(schema, JsonNode.Parse("""
                {"a.b":3,"$x":"café","under_score1":4,"a\"b":1,"café":2,"1a":5}
                """)));
    }

    /// <summary><c>anyOf</c> is answered by any one shape, and refused where none is.</summary>
    [Fact]
    public void AnyOfIsAnsweredByAnyOneShape()
    {
        var schema = JsonNode.Parse("""
            {"anyOf":[{"type":"string"},{"type":"integer"}]}
            """);

        Assert.Empty(JsonSchemaSubset.SubsetProblems(schema!));
        Assert.Empty(JsonSchemaSubset.Problems(schema!, JsonNode.Parse("\"7\"")));
        Assert.Empty(JsonSchemaSubset.Problems(schema!, JsonNode.Parse("7")));
        Assert.Equal(
            ["$: answers none of the 2 shapes its schema offers - shape 1 ($: true is not a string), shape 2 ($: true is not an integer)"],
            JsonSchemaSubset.Problems(schema!, JsonNode.Parse("true")));
    }

    /// <summary>
    /// Where no shape of an <c>anyOf</c> answers, the problem names what each shape objected to, in the schema's order and
    /// each shape's own problems whole, so the one answering can tell which shape it meant and what that one still asks -
    /// never only that none answered.
    /// </summary>
    [Fact]
    public void WhereNoShapeAnswers_WhatEachShapeObjectedTo_IsSaid()
    {
        var schema = Schema("""
            {"anyOf":[
              {"type":"object","additionalProperties":false,"required":["kind","values"],"properties":{"kind":{"const":"list"},"values":{"type":"array","minItems":1}}},
              {"type":"object","additionalProperties":false,"required":["kind","why"],"properties":{"kind":{"const":"none"},"why":{"type":"string","pattern":"\\S"}}}
            ]}
            """);

        Assert.Empty(JsonSchemaSubset.SubsetProblems(schema));
        Assert.Equal(
            ["$: answers none of the 2 shapes its schema offers - shape 1 ($.values: holds 0 items and at least 1 is asked), shape 2 ($: 'why' is required and missing; $.kind: \"list\" is not \"none\"; $.values: is said by no property of the schema)"],
            JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"kind":"list","values":[]}""")));
        Assert.Empty(JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"kind":"none","why":"nothing varies"}""")));
    }

    /// <summary>
    /// A pattern is matched by .NET's linear-time matcher, with no timeout: one a backtracking matcher takes exponential
    /// time over - nested repetitions against a text they almost match, thousands of characters long - is answered, and
    /// what it answers is the document's problem, never a pattern that could not be read in time.
    /// </summary>
    [Fact]
    public void SchemaPatterns_AreLinear()
    {
        var schema = JsonNode.Parse("""{"type":"string","pattern":"^(a+)+$"}""");
        var text = new string('a', 5000) + "b";

        Assert.Empty(JsonSchemaSubset.SubsetProblems(schema!));
        Assert.Equal([$"$: \"{text}\" does not match its pattern"], JsonSchemaSubset.Problems(schema!, JsonValue.Create(text)));
        Assert.Empty(JsonSchemaSubset.Problems(schema!, JsonValue.Create(new string('a', 5000))));
    }

    /// <summary>
    /// A schema ten thousand properties deep, and a document as deep, are checked and respelled whole: the subset finds
    /// nothing to refuse, the document's one problem is named at its place at the bottom, and its respelling is the
    /// document as it was. Walked in a child on a small stack, so a walk that recursed would end that child, never this run.
    /// </summary>
    [Fact]
    public async Task ASchemaAndADocumentTenThousandDeep_AreCheckedAndRespelled()
    {
        var answer = await ChildRun.MethodAsync(typeof(JsonSchemaSubsetTests), nameof(CheckDeep), TestContext.Current.CancellationToken);

        Assert.Equal(
            new ChildRunAnswer(0, "subset: 0 problems\ndocument: its one problem named at the bottom\nrespelled: the document as it was\n", string.Empty),
            answer);
    }

    /// <summary>How deep the deep schema's properties, and the deep document's members, nest.</summary>
    private const int Deep = 10_000;

    /// <summary><see cref="ASchemaAndADocumentTenThousandDeep_AreCheckedAndRespelled"/>'s child.</summary>
    private static string CheckDeep() => SmallStack.Run(() =>
    {
        var schema = JsonDepth.ParseNode(
            string.Concat(Enumerable.Repeat("""{"type":"object","additionalProperties":false,"properties":{"a":""", Deep))
            + """{"type":"string"}"""
            + string.Concat(Enumerable.Repeat("}}", Deep)))!;
        var document = JsonDepth.ParseNode(string.Concat(Enumerable.Repeat("""{"a":""", Deep)) + "7" + new string('}', Deep));
        var problems = JsonSchemaSubset.Problems(schema, document);
        var bottom = "$" + string.Concat(Enumerable.Repeat(".a", Deep)) + ": 7 is not a string";

        return $"subset: {JsonSchemaSubset.SubsetProblems(schema).Count} problems\n"
            + $"document: {(problems is [var one] && one == bottom ? "its one problem named at the bottom" : string.Join(" | ", problems.Select(problem => problem[..Math.Min(problem.Length, 200)])))}\n"
            + $"respelled: {(JsonWalk.Same(JsonSchemaSubset.Respelled(schema, document), document) ? "the document as it was" : "another document")}\n";
    });

    /// <summary>
    /// A schema is read for what it says of a document, as an expression's path is typed: the kinds a value may be -
    /// a number standing for a whole number too - what each member is, and what each item is, through a reference and
    /// through each shape of an anyOf. A member no closed object names is none, and where nothing says what a value is,
    /// it and its members and items may be anything. An enum's whole number is an integer however it is written - by the
    /// one reading of a whole number (<see cref="JsonSchemaSubset.IsWholeNumber"/>), never by whether a long holds it.
    /// </summary>
    [Fact]
    public void AReading_SaysTheKindsMembersAndItemsASchemaAllows()
    {
        var reading = JsonSchemaSubset.Read(Schema("""
            {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "title": { "type": "string" },
                "count": { "type": ["integer", "null"] },
                "score": { "type": "number" },
                "items": { "type": "array", "items": { "$ref": "#/$defs/item" } },
                "loose": { "type": "array" },
                "either": { "anyOf": [ { "type": "string" }, { "$ref": "#/$defs/item" } ] },
                "level": { "enum": ["low", 3, null] },
                "rate": { "enum": [1.0, 2, 1e20] },
                "free": { "description": "anything" }
              },
              "$defs": {
                "item": { "type": "object", "additionalProperties": false, "properties": { "ok": { "type": "boolean" } } }
              }
            }
            """));

        Assert.Equal(["object"], reading.Kinds);
        Assert.Equal(["string"], reading.Member("title")!.Kinds);
        Assert.Equal(["integer", "null"], reading.Member("count")!.Kinds);
        Assert.Equal(["integer", "number"], reading.Member("score")!.Kinds);
        Assert.Null(reading.Member("titel"));

        // Items through a reference, and a member of each.
        var item = reading.Member("items")!.Items!;

        Assert.Equal(["object"], item.Kinds);
        Assert.Equal(["boolean"], item.Member("ok")!.Kinds);
        Assert.Null(item.Member("oke"));
        Assert.Null(reading.Member("title")!.Items);
        Assert.Null(reading.Member("title")!.Member("x"));

        // A list whose items are not said holds items of any kind.
        Assert.Null(reading.Member("loose")!.Items!.Kinds);

        // Each shape of an anyOf is one way the value may be: a member is one of the shape that holds it.
        var either = reading.Member("either")!;

        Assert.Equal(["object", "string"], either.Kinds);
        Assert.Equal(["boolean"], either.Member("ok")!.Kinds);

        // An enum's values say its kinds; a schema that says no kind says any, and its members may be anything.
        Assert.Equal(["string", "integer", "null"], reading.Member("level")!.Kinds);
        Assert.Null(reading.Member("free")!.Kinds);

        // A whole number however it is written - 1.0, 1e20 - is an integer, as the document check reads a value's kind.
        Assert.Equal(["integer"], reading.Member("rate")!.Kinds);
        Assert.Null(reading.Member("free")!.Member("anything")!.Kinds);
    }

    /// <summary>
    /// A reading is joined with another as either, has a kind taken out of it, and is made of kinds alone or as a list
    /// of what its items are - the readings an expression's operators yield. A schema the subset refuses types nothing:
    /// reading it is refused, as holding a document to it is.
    /// </summary>
    [Fact]
    public void AReading_IsJoinedNarrowedAndMadeOfKinds_AndNoneIsMadeOfASchemaTheSubsetRefuses()
    {
        var text = JsonSchemaSubset.Reading.Of("string", "null");
        var list = JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Reading.Of("boolean"));

        Assert.Equal(["string", "null"], text.Kinds);
        Assert.Equal(["string"], text.Without("null").Kinds);
        Assert.Equal(["array", "string", "null"], list.Or(text).Kinds);
        Assert.Equal(["boolean"], list.Or(text).Items!.Kinds);
        Assert.True(text.MayBe("null"));
        Assert.False(text.MayBe("boolean"));
        Assert.True(JsonSchemaSubset.Reading.Anything.MayBe("boolean"));
        Assert.Null(JsonSchemaSubset.Reading.Anything.Kinds);
        Assert.Equal(["object", "array", "string", "integer", "number", "boolean"], JsonSchemaSubset.Reading.Anything.Without("null").Kinds);

        var refused = Assert.Throws<ArgumentException>("schema", () => JsonSchemaSubset.Read(Schema("""{"type":"object"}""")));

        Assert.Equal(
            "The schema is not one this engine reads, so nothing is typed by it: $: an object holds additionalProperties: false, saying every property is one it names. (Parameter 'schema')",
            refused.Message);
    }

    /// <summary>
    /// A value that may be any of several readings answers as they do together: a member where any of them holds it, an item
    /// where any is a list, each kind any may be, and a kind taken out of every one; and one reading is itself, none nothing.
    /// </summary>
    [Fact]
    public void AReadingOfAnyOfSeveral_AnswersAsTheyDoTogether()
    {
        var named = JsonSchemaSubset.Read(Schema("""{"type":"object","additionalProperties":false,"properties":{"ok":{"type":"boolean"}}}"""));
        var counted = JsonSchemaSubset.Read(Schema("""{"type":"object","additionalProperties":false,"properties":{"ok":{"type":"integer"},"count":{"type":"number"}}}"""));
        var texts = JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Reading.Of("string", "null"));
        var any = JsonSchemaSubset.Reading.AnyOf([named, counted, texts])!;

        Assert.Equal(["object", "array"], any.Kinds);
        Assert.Equal(["integer", "boolean"], any.Member("ok")!.Kinds);
        Assert.Equal(["integer", "number"], any.Member("count")!.Kinds);
        Assert.Null(any.Member("other"));
        Assert.Equal(["string", "null"], any.Items!.Kinds);
        Assert.Equal(["string"], any.Items!.Without("null").Kinds);
        Assert.Null(named.Or(counted).Items);
        Assert.Equal(["object"], any.Without("array").Kinds);
        Assert.Null(any.Or(JsonSchemaSubset.Reading.Anything).Kinds);
        Assert.Null(any.Or(JsonSchemaSubset.Reading.Anything).Member("other")!.Kinds);
        Assert.Same(named, JsonSchemaSubset.Reading.AnyOf([named]));
        Assert.Null(JsonSchemaSubset.Reading.AnyOf([]));
    }

    /// <summary>
    /// The names a value may hold a member by are those every schema of one shape names, of the ones asked, and a shape no
    /// schema closes leaves every name open; a value that may be any of several holds what any of them does, and one that is
    /// no object holds none.
    /// </summary>
    [Fact]
    public void TheMembersAReadingNames_AreThoseOfTheNamesAskedASchemaNames_AndAnOpenShapeLeavesAnyName()
    {
        var names = new HashSet<string>(["a", "b", "c"], StringComparer.Ordinal);
        var closed = JsonSchemaSubset.Read(Schema("""{"type":"object","additionalProperties":false,"properties":{"a":{"type":"string"},"z":{"type":"string"}}}"""));
        var either = JsonSchemaSubset.Read(Schema("""
            {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "either": {
                  "anyOf": [
                    { "type": "object", "additionalProperties": false, "properties": { "b": { "type": "string" }, "d": { "type": "string" }, "e": { "type": "string" }, "f": { "type": "string" } } },
                    { "type": "string" }
                  ]
                }
              }
            }
            """)).Member("either")!;

        Assert.Equal(["a"], closed.MembersNamed(names, out var open));
        Assert.False(open);
        Assert.Equal(["b"], either.MembersNamed(names, out open));
        Assert.False(open);
        Assert.Equal(["a", "b"], closed.Or(either).MembersNamed(names, out open).Order(StringComparer.Ordinal));
        Assert.False(open);
        Assert.Equal(["a"], closed.Or(JsonSchemaSubset.Reading.Anything).MembersNamed(names, out open));
        Assert.True(open);
        Assert.Empty(JsonSchemaSubset.Reading.Of("string").MembersNamed(names, out open));
        Assert.False(open);
    }

    /// <summary>
    /// A value that may be any of a reading and of one joined before it, joined so 10, 1,000 and 100,000 times, is asked for
    /// a member, an item and what it is without a kind at every joining in work linear in them, the last first - each reading
    /// asked each thing once - and however deep the joining no stack is spent. Red where what was asked is asked again of
    /// each reading a value may be any of (Walks.Joined.OfEach).
    /// </summary>
    [Fact]
    public void ReadingsJoinedOneByOne_AreEachAskedAThingOnce_InWorkLinearInThem()
    {
        var named = JsonSchemaSubset.Read(Schema("""{"type":"object","additionalProperties":false,"properties":{"ok":{"type":"boolean"}}}"""));
        var listed = JsonSchemaSubset.Reading.ListOf(JsonSchemaSubset.Reading.Of("integer"));

        LinearWork.HoldsAtAnySize(
            size =>
            {
                var joined = new List<JsonSchemaSubset.Reading> { named.Or(listed) };

                for (var at = 1; at < size; at++)
                {
                    joined.Add(joined[^1].Or(named));
                }

                return () =>
                {
                    for (var at = size - 1; at >= 0; at--)
                    {
                        Assert.Equal(["boolean"], joined[at].Member("ok")!.Kinds);
                        Assert.Equal(["integer"], joined[at].Items!.Kinds);
                        Assert.Equal(["object"], joined[at].Without("array").Kinds);
                    }
                };
            },
            "readings joined one by one");
    }

    /// <summary>
    /// The names a schema names among those asked are found by the fewer: a schema of 10, 1,000 and 100,000 properties asked
    /// for one name by as many lists, and as many lists' names asked of as many schemas of one property each, take work
    /// linear in either. Red where a schema's properties, or the names asked, are gone through whichever are more
    /// (JsonSchemaSubset.Reading.MembersNamed).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheNamesASchemaNames_AreFoundByTheFewer_InWorkLinearInEither(bool wide)
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                string[] all = [.. Enumerable.Range(1, size).Select(at => $"p{at:D7}")];
                var names = new HashSet<string>(wide ? ["p0000001"] : all, StringComparer.Ordinal);
                var reading = JsonSchemaSubset.Read(new System.Text.Json.Nodes.JsonObject
                {
                    ["type"] = "object",
                    ["additionalProperties"] = false,
                    ["properties"] = new System.Text.Json.Nodes.JsonObject(
                        (wide ? all : ["p0000001"]).Select(name => KeyValuePair.Create<string, System.Text.Json.Nodes.JsonNode?>(name, new System.Text.Json.Nodes.JsonObject { ["type"] = "string" }))),
                });

                return () =>
                {
                    for (var at = 0; at < size; at++)
                    {
                        Assert.Equal(["p0000001"], reading.MembersNamed(names, out _));
                    }
                };
            },
            wide ? "one name asked of a wide schema" : "many names asked of a schema of one property");

    /// <summary>A document's problems are named from where it stands in a larger one: its root's path given, every path after it.</summary>
    [Fact]
    public void ADocumentsProblems_AreNamedFromWhereItStands()
    {
        var schema = Schema("""{"type":"object","additionalProperties":false,"required":["a"],"properties":{"a":{"type":"array","items":{"type":"string"}},"b c":{"type":"string"}}}""");

        Assert.Equal(
            ["$.output: 'a' is required and missing", "$.output[\"b c\"]: 1 is not a string"],
            JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"b c":1}"""), "$.output"));
        Assert.Equal(["$.output.a[1]: 2 is not a string"], JsonSchemaSubset.Problems(schema, JsonNode.Parse("""{"a":["x",2]}"""), "$.output"));
        Assert.Equal(JsonSchemaSubset.Problems(schema, JsonNode.Parse("{}"), "$"), JsonSchemaSubset.Problems(schema, JsonNode.Parse("{}")));
    }

    /// <summary>
    /// A text an enum or a const holds in another case is spelled as the schema spells it - through a reference, in a
    /// list's items, under the first shape of an anyOf that the spelled document answers - where exactly one value
    /// matches it so; every other value, and the document given, is left as it was.
    /// </summary>
    [Fact]
    public void AValueInAnotherCase_IsSpelledAsTheSchemaSpellsIt()
    {
        var schema = Schema("""
            {
              "type": "object", "additionalProperties": false,
              "properties": {
                "level": { "$ref": "#/$defs/level" },
                "levels": { "type": "array", "items": { "$ref": "#/$defs/level" } },
                "kind": { "const": "review" },
                "either": { "anyOf": [ { "type": "integer" }, { "enum": ["Yes", "no"] } ] },
                "alike": { "enum": ["ab", "AB"] },
                "count": { "enum": [1, 2] },
                "free": { "type": "string" }
              },
              "$defs": { "level": { "enum": ["high", "low"] } }
            }
            """);
        var given = JsonNode.Parse("""{"level":"HIGH","levels":["Low","high"],"kind":"REVIEW","either":"yes","alike":"AB","count":1,"free":"HIGH"}""");

        var spelled = JsonSchemaSubset.Respelled(schema, given);

        Assert.Equal("""{"level":"high","levels":["low","high"],"kind":"review","either":"Yes","alike":"AB","count":1,"free":"HIGH"}""", spelled!.ToJsonString());
        Assert.Equal("""{"level":"HIGH","levels":["Low","high"],"kind":"REVIEW","either":"yes","alike":"AB","count":1,"free":"HIGH"}""", given!.ToJsonString());
        Assert.Empty(JsonSchemaSubset.Problems(schema, spelled));
        Assert.Null(JsonSchemaSubset.Respelled(schema, null));
        Assert.Equal("""{"either":"maybe","alike":"Ab"}""", JsonSchemaSubset.Respelled(schema, JsonNode.Parse("""{"either":"maybe","alike":"Ab"}"""))!.ToJsonString());
        Assert.Throws<ArgumentException>("schema", () => JsonSchemaSubset.Respelled(Schema("""{"type":"object"}"""), given));
    }

    /// <summary>Every schema a schema holds is walked, itself first: its properties', its items', its anyOf's shapes and its definitions, each in its order.</summary>
    [Fact]
    public void EverySchemaASchemaHolds_IsWalked_ItselfFirst()
    {
        var schema = Schema("""
            {
              "title": "root", "type": "object", "additionalProperties": false,
              "properties": {
                "a": { "title": "a", "type": "array", "items": { "title": "a-item", "type": "string" } },
                "b": { "title": "b", "anyOf": [ { "title": "b-1", "type": "null" }, { "title": "b-2", "$ref": "#/$defs/d" } ] }
              },
              "$defs": { "d": { "title": "d", "type": "string" } }
            }
            """).AsObject();

        Assert.Equal(["root", "a", "a-item", "b", "b-1", "b-2", "d"], JsonSchemaSubset.SchemasIn(schema).Select(each => each["title"]!.GetValue<string>()));
    }
}
