using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>.NET's document or element, as what a source is found to name one of is said.</summary>
    private const string Documented = ".NET's document or element";

    /// <summary>.NET's nodes, its document and its element: the types whose members a source is held to.</summary>
    private static readonly Type[] JsonTypes = [typeof(JsonNode), typeof(JsonObject), typeof(JsonArray), typeof(JsonValue), typeof(JsonDocument), typeof(JsonElement)];

    /// <summary>
    /// The members of <see cref="JsonTypes"/> that go down no tree one call per level and parse no text: each looks at one
    /// value and those it holds itself, or at the holders above it, or - those of an element, and a document's writing -
    /// goes down on the heap. Every other member is one that walks a tree (<see cref="Walking"/>), one .NET adds too.
    /// </summary>
    private static readonly HashSet<string> OneStep = new(StringComparer.Ordinal)
    {
        "JsonNode.AsArray", "JsonNode.AsObject", "JsonNode.AsValue", "JsonNode.GetElementIndex", "JsonNode.GetPropertyName", "JsonNode.GetValue", "JsonNode.GetValueKind", "JsonNode.ReplaceWith",
        "JsonNode.Add", "JsonNode.Clear", "JsonNode.Contains", "JsonNode.ContainsKey", "JsonNode.Create", "JsonNode.GetAt", "JsonNode.GetEnumerator", "JsonNode.GetValues", "JsonNode.IndexOf", "JsonNode.Insert",
        "JsonNode.Remove", "JsonNode.RemoveAll", "JsonNode.RemoveAt", "JsonNode.RemoveRange", "JsonNode.SetAt", "JsonNode.TryAdd", "JsonNode.TryGetPropertyValue", "JsonNode.TryGetValue",
        "JsonDocument.Dispose", "JsonDocument.WriteTo",
        "JsonElement.Clone", "JsonElement.EnumerateArray", "JsonElement.EnumerateObject", "JsonElement.GetArrayLength", "JsonElement.GetBoolean", "JsonElement.GetByte", "JsonElement.GetBytesFromBase64",
        "JsonElement.GetDateTime", "JsonElement.GetDateTimeOffset", "JsonElement.GetDecimal", "JsonElement.GetDouble", "JsonElement.GetGuid", "JsonElement.GetInt16", "JsonElement.GetInt32", "JsonElement.GetInt64",
        "JsonElement.GetProperty", "JsonElement.GetPropertyCount", "JsonElement.GetRawText", "JsonElement.GetSByte", "JsonElement.GetSingle", "JsonElement.GetString", "JsonElement.GetUInt16", "JsonElement.GetUInt32",
        "JsonElement.GetUInt64", "JsonElement.ToString", "JsonElement.TryGetByte", "JsonElement.TryGetBytesFromBase64", "JsonElement.TryGetDateTime", "JsonElement.TryGetDateTimeOffset", "JsonElement.TryGetDecimal",
        "JsonElement.TryGetDouble", "JsonElement.TryGetGuid", "JsonElement.TryGetInt16", "JsonElement.TryGetInt32", "JsonElement.TryGetInt64", "JsonElement.TryGetProperty", "JsonElement.TryGetSByte",
        "JsonElement.TryGetSingle", "JsonElement.TryGetUInt16", "JsonElement.TryGetUInt32", "JsonElement.TryGetUInt64", "JsonElement.ValueEquals", "JsonElement.WriteTo",
    };

    /// <summary>Every public member of <see cref="JsonTypes"/>, taken from the types themselves: a node's named by the node, whichever kind of one declares it.</summary>
    private static readonly HashSet<string> JsonMembers = JsonTypes
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .Select(method => $"{(type.IsAssignableTo(typeof(JsonNode)) ? nameof(JsonNode) : type.Name)}.{method.Name}"))
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The members that walk a tree of JSON or parse one: every one of <see cref="JsonMembers"/> that is not one step
    /// (<see cref="OneStep"/>), and the serializer's that take or give a node, an element or a document.
    /// </summary>
    private static readonly HashSet<string> Walking = JsonMembers.Except(OneStep, StringComparer.Ordinal)
        .Concat(typeof(JsonSerializer).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType).Any(JsonTypes.Contains))
            .Select(method => $"{nameof(JsonSerializer)}.{method.Name}"))
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>The names of <see cref="Walking"/>, whatever declares them: what is bound to tell.</summary>
    private static readonly HashSet<string> WalkingNames = Walking.Select(member => member[(member.IndexOf('.', StringComparison.Ordinal) + 1)..]).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The record of what launches write in git directories holds the keys the reader of release 0.8.4 knows, and no other: that release may run beside this
    /// one on one account, and refuses every git where the file holds a key it does not know. A new fact of a launch goes into the file beside it
    /// (<see cref="GitWorkRecords.LaunchesName"/>), whose reader passes over what it does not know. The list below grows only once no release that
    /// lacks the key can stand beside this one.
    /// </summary>
    [Fact]
    public void TheRecordOfGitDirectories_HoldsTheKeysTheReaderOfRelease084Knows_AndNoOther()
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        var types = new Queue<Type>([typeof(GitWorkRecordFile)]);

        while (types.TryDequeue(out var type))
        {
            foreach (var member in JsonStateFile.Options.GetTypeInfo(type).Properties)
            {
                var held = member.PropertyType.IsGenericType ? member.PropertyType.GetGenericArguments()[0] : member.PropertyType;

                if (keys.Add($"{type.Name}.{member.Name}") && held.Assembly == typeof(GitWorkRecordFile).Assembly)
                {
                    types.Enqueue(held);
                }
            }
        }

        Assert.Equal(
            [
                "GitWorkPin.commonDirectory", "GitWorkPin.gitDirectory", "GitWorkPin.hidden", "GitWorkPin.mark", "GitWorkPin.tree", "GitWorkPin.writesGit", "GitWorkPin.written",
                "GitWorkRecord.machine", "GitWorkRecord.namesGit", "GitWorkRecord.pins", "GitWorkRecord.processId", "GitWorkRecord.processStamp", "GitWorkRecord.sealed", "GitWorkRecord.system", "GitWorkRecord.writes",
                "GitWorkRecordFile.records",
                "IsolatedPath.directory", "IsolatedPath.path",
            ],
            keys);
    }

    /// <summary>
    /// A node, an element or a document of JSON is read, written, copied and compared at any depth, by the one owner of each
    /// (<c>JsonDepth</c>, <c>JsonWalk</c>): no other source of the tool, its core's, its C# reader's or its command line's, asks .NET's own - a node made text by
    /// <c>ToJsonString</c>, by <c>ToString</c> or within an interpolated text or a sum of texts, one cloned, compared or read as a record one call
    /// per level, a record made a node, or a text parsed, whose children .NET makes in time quadratic in the depth - and no writer is opened but with <c>JsonDepth.Writer</c>. The one other call names the place of a
    /// number a call's schema let by, which nests no deeper than that schema, and one reads a string alone. A text is read as a document by <c>JsonText</c>
    /// alone, so .NET's own document and element are named, as any type at all, only by the owner and by the files listed whose members are
    /// the configuration's own, read by its serializer, whose depth is what the repository's people write. Not looked for: a node
    /// handed to what makes text of any object, as <c>string.Join</c> does, and one within a record written with options
    /// <c>JsonDepth.Serializer</c> did not make. Read from every source of the tool as the
    /// compiler binds it; each member that walks a tree is found (<see cref="EachMemberThatWalksATreeOfJson_IsFound"/>).
    /// </summary>
    [Fact]
    public void EveryNodeAndDocumentOfJson_IsReadWrittenCopiedAndCompared_ByItsOneOwner()
    {
        var found = new List<string>();

        foreach (var tree in ToolCompiled.Value.SyntaxTrees)
        {
            foreach (var (node, asked) in JsonWalked(ToolCompiled.Value, tree))
            {
                var within = (node.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier ?? node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier)?.ValueText;
                found.Add(asked == Documented ? $"{Path.GetFileName(tree.FilePath)}: {asked}" : $"{Path.GetFileName(tree.FilePath)}: {within}: {asked}");
            }
        }

        // Each named, with nothing beside: one more is moved to its owner, one that is gone comes off.
        string[] named =
        [
            $"AgentModels.cs: {Documented}",
            $"AgentProviders.cs: {Documented}",
            "AgentTools.cs: WholeOf: JsonNode.GetPath",
            $"AgentWebSearchConfig.cs: {Documented}",
            $"ApiBody.cs: {Documented}",
            $"ClaudeApiRequest.cs: {Documented}",
            $"JsonDepth.Nodes.cs: {Documented}",
            "JsonDepth.Nodes.cs: Node: JsonNode.Parse",
            "JsonDepth.Nodes.cs: ReadAs: new Utf8JsonWriter",
            "JsonDepth.Nodes.cs: ValuesOf: JsonElement.Parse",
            "JsonDepth.cs: Write: JsonNode.WriteTo",
            "JsonDepth.cs: WithTexts: new Utf8JsonWriter",
            "JsonDepth.cs: Written: new Utf8JsonWriter",
            // A path's own literal: a text, a number, true, false or null.
            "JsonPathEvaluator.cs: Number: JsonSerializer.SerializeToElement",
            "JsonPathParser.cs: ReadingOperand: JsonSerializer.SerializeToElement",
            $"JsonText.cs: {Documented}",
            "JsonWalk.cs: Copy: JsonNode.DeepClone",
            "JsonWalk.cs: HashOf: JsonSerializer.Deserialize",
            "JsonWalk.cs: Same: JsonNode.DeepEquals",
            $"ZaiApiRequest.cs: {Documented}",
        ];

        Assert.True(
            found.ToHashSet(StringComparer.Ordinal).SetEquals(named),
            $"to be moved to JsonDepth, JsonText or JsonWalk:\n{string.Join('\n', found.Distinct().Except(named, StringComparer.Ordinal).Order(StringComparer.Ordinal))}\nnamed here and gone:\n{string.Join('\n', named.Except(found, StringComparer.Ordinal))}");
    }

    /// <summary>
    /// The guard above finds each member that walks a tree of JSON (<see cref="Walking"/>) in each shape it is asked in - a
    /// call, one past a null, one handed on as a delegate, a node made text by a sum or an interpolated text - and passes
    /// each that looks at one value. The members are the types' own: one .NET adds is red here until a line asks it, or it
    /// is named as one step; one it takes away, until it is named no more.
    /// </summary>
    [Fact]
    public void EachMemberThatWalksATreeOfJson_IsFound()
    {
        var token = TestContext.Current.CancellationToken;
        string[] lines =
        [
            "using System.Text.Json;",
            "using System.Text.Json.Nodes;",
            "public static class Control",
            "{",
            "    public static void Asks(JsonNode node, JsonObject held, JsonArray list, JsonElement element, Utf8JsonWriter writer, Stream stream, ref Utf8JsonReader reader)",
            "    {",
            "        _ = node.ToJsonString(); // found",
            "        _ = held.ToString(); // found",
            "        node.WriteTo(writer); // found",
            "        held.WriteTo(writer); // found",
            "        list.WriteTo(writer); // found",
            "        _ = held[\"a\"]?.DeepClone(); // found",
            "        Func<JsonNode> copy = node.DeepClone; // found",
            "        _ = JsonNode.DeepEquals(node, held); // found",
            "        _ = node.GetPath(); // found",
            "        _ = JsonNode.Parse(\"1\"); // found",
            "        _ = JsonNode.ParseAsync(stream); // found",
            "        _ = JsonDocument.Parse(\"1\"); // found",
            "        _ = JsonDocument.ParseAsync(stream); // found",
            "        _ = JsonDocument.ParseValue(ref reader); // found",
            "        _ = JsonDocument.TryParseValue(ref reader, out _); // found",
            "        _ = JsonElement.Parse(\"1\"); // found",
            "        _ = JsonElement.ParseValue(ref reader); // found",
            "        _ = JsonElement.TryParseValue(ref reader, out _); // found",
            "        _ = JsonElement.DeepEquals(element, element); // found",
            "        _ = JsonSerializer.Deserialize<string>(node); // found",
            "        _ = JsonSerializer.Deserialize<JsonNode>(\"1\"); // found",
            "        _ = JsonSerializer.SerializeToNode(1); // found",
            "        var one = JsonSerializer.SerializeToElement(1); // found",
            "        _ = JsonSerializer.SerializeToDocument(1); // found",
            "        _ = $\"{held}\"; // found",
            "        _ = \"a\" + held; // found",
            "        _ = JsonSerializer.Deserialize<string>(\"1\");",
            "        _ = 1.ToString() + node.AsObject().Count;",
            "        held.Add(\"b\", list.Contains(node));",
            "        _ = node.GetValue<string>() + int.Parse(\"1\");",
            "    }",
            "}",
        ];
        var control = CSharpSyntaxTree.ParseText(string.Join('\n', lines), AsBuilt, "Control.cs", cancellationToken: token);
        var compilation = ToolCompiled.Value.AddSyntaxTrees(control);
        var found = JsonWalked(compilation, control).Where(each => each.Asked != Documented).ToList();

        Assert.Empty(compilation.GetSemanticModel(control).GetDiagnostics(cancellationToken: token).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Equal(
            lines.Index().Where(line => line.Item.EndsWith("// found", StringComparison.Ordinal)).Select(line => line.Index),
            found.Select(each => each.Node.GetLocation().GetLineSpan().StartLinePosition.Line));
        Assert.Empty(Walking.Except(found.Select(each => each.Asked), StringComparer.Ordinal));
        Assert.Empty(OneStep.Except(JsonMembers, StringComparer.Ordinal));
    }

    /// <summary>What <paramref name="tree"/>, a source of <paramref name="compilation"/>, asks of .NET's JSON that is its owner's to ask, each with where: in the source's order.</summary>
    private static IEnumerable<(SyntaxNode Node, string Asked)> JsonWalked(CSharpCompilation compilation, SyntaxTree tree)
    {
        var token = TestContext.Current.CancellationToken;
        var model = compilation.GetSemanticModel(tree);

        foreach (var node in tree.GetRoot(token).DescendantNodes())
        {
            var asked = node switch
            {
                // Bound by its name, so one handed on as a delegate is found as one called is.
                SimpleNameSyntax name when WalkingNames.Contains(name.Identifier.ValueText) && model.GetSymbolInfo(name, token).Symbol is IMethodSymbol method => Walks(method),
                IdentifierNameSyntax { Identifier.ValueText: "JsonElement" or "JsonDocument" } spelt when model.GetSymbolInfo(spelt, token).Symbol is ITypeSymbol => Documented,
                InterpolationSyntax said when Holds(said.Expression) => "JsonNode.ToString",
                BinaryExpressionSyntax sum when sum.IsKind(SyntaxKind.AddExpression) && model.GetTypeInfo(sum, token).Type?.SpecialType == SpecialType.System_String
                    && (Holds(sum.Left) || Holds(sum.Right)) => "JsonNode.ToString",
                BaseObjectCreationExpressionSyntax made when model.GetTypeInfo(made, token).Type?.Name == "Utf8JsonWriter" && made.ArgumentList?.ToString().Contains("JsonDepth.Writer", StringComparison.Ordinal) != true => "new Utf8JsonWriter",
                _ => null,
            };

            if (asked is not null)
            {
                yield return (node, asked);
            }
        }

        bool Holds(ExpressionSyntax part) => model.GetTypeInfo(part, token).Type is { } type && IsANode(type);

        // A node's member is named by the node, whichever kind of node overrides it; the serializer's walks where it takes or gives one.
        static string? Walks(IMethodSymbol method)
        {
            var called = method.ReducedFrom ?? method;
            var name = $"{(IsANode(called.ContainingType) ? nameof(JsonNode) : called.ContainingType.Name)}.{called.Name}";

            return Walking.Contains(name)
                && (called.ContainingType.Name != nameof(JsonSerializer) || called.Parameters.Select(parameter => parameter.Type).Append(method.ReturnType).Any(type => IsANode(type) || type.Name is nameof(JsonElement) or nameof(JsonDocument)))
                    ? name
                    : null;
        }

        static bool IsANode(ITypeSymbol type)
        {
            for (var at = type; at is not null; at = at.BaseType)
            {
                if (at.Name == nameof(JsonNode))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
