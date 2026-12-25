using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Codebase.ToolServers;

/// <summary>
/// The shape of the messages a language's tool takes and writes (<see cref="ToolServer"/>): how each begins and ends
/// (<see cref="Sent"/>, <see cref="Received"/>), how a question is written and by what its answer is known. A language whose
/// tool speaks one of its own writes it beside its resolver.
/// </summary>
public abstract class ToolProtocol
{
    /// <summary>How what it is asked is framed.</summary>
    public abstract ToolFraming Sent { get; }

    /// <summary>How what it writes is framed.</summary>
    public abstract ToolFraming Received { get; }

    /// <summary>The question <paramref name="method"/> of <paramref name="parameters"/>, whose answer names <paramref name="id"/>.</summary>
    /// <param name="id">The question's number, once each in a tool's life.</param>
    /// <param name="method">What is asked.</param>
    /// <param name="parameters">What it is asked of; null for none.</param>
    public abstract JsonObject Question(long id, string method, JsonNode? parameters);

    /// <summary>What the tool is told and gives no answer to.</summary>
    /// <param name="method">What it is told.</param>
    /// <param name="parameters">What of; null for none.</param>
    public abstract JsonObject Telling(string method, JsonNode? parameters);

    /// <summary>The answer to a question of the tool's own (<see cref="ToolMessage.Asking"/>); null where its tool asks none.</summary>
    /// <param name="id">What the tool named its question by.</param>
    /// <param name="method">What it asked.</param>
    /// <param name="reply">What is answered of it, or why it is not; null where nothing here knows the question.</param>
    public virtual JsonObject? Reply(JsonPart id, string method, ToolReply? reply) => null;

    /// <summary>What <paramref name="message"/>, one message of the tool's, is.</summary>
    /// <param name="message">The message.</param>
    /// <exception cref="InvalidDataException">It is none of the protocol's.</exception>
    public abstract ToolMessage Read(JsonPart message);

    /// <summary>The member <paramref name="name"/> of <paramref name="message"/>; null where it has none, or it is null.</summary>
    /// <param name="message">An object.</param>
    /// <param name="name">The member's name.</param>
    protected static JsonPart? Member(JsonPart message, string name)
        => message.ValueKind == JsonValueKind.Object && message.TryGetProperty(name, out var member) && member.ValueKind != JsonValueKind.Null ? member : null;

    /// <summary>The text <paramref name="value"/> is; null where it is none.</summary>
    /// <param name="value">A value, or none.</param>
    protected static string? Text(JsonPart? value) => value is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    /// <summary>What a message none of the protocol's is refused with: its members' names, never what they hold.</summary>
    /// <param name="message">The message.</param>
    protected static InvalidDataException None(JsonPart message)
        => new(message.ValueKind == JsonValueKind.Object
            ? $"a message of its is neither an answer nor a telling: it holds {string.Join(", ", message.EnumerateObject().Select(member => $"'{member.Name}'"))}"
            : "a message of its is no object");
}

/// <summary>What is said to a question of a tool's own (<see cref="ToolMessage.Asking"/>): an answer, or why there is none. A question nothing here knows has neither.</summary>
public sealed record ToolReply
{
    private ToolReply()
    {
    }

    /// <summary>The answer; null where it is nothing, or there is none.</summary>
    public JsonNode? Answer { get; private init; }

    /// <summary>Why it is not answered; null where it is.</summary>
    public string? Refused { get; private init; }

    /// <summary>It is answered with <paramref name="answer"/>, which may be nothing.</summary>
    /// <param name="answer">The answer.</param>
    public static ToolReply Of(JsonNode? answer) => new() { Answer = answer };

    /// <summary>It is not answered.</summary>
    /// <param name="why">Why.</param>
    public static ToolReply Refusing(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return new() { Refused = why };
    }
}

/// <summary>One message of a tool's (<see cref="ToolProtocol.Read"/>).</summary>
public abstract record ToolMessage
{
    private ToolMessage()
    {
    }

    /// <summary>The answer to the question <paramref name="Id"/>.</summary>
    /// <param name="Id">The question's number.</param>
    /// <param name="Result">What it answers; null where it answers nothing.</param>
    /// <param name="Refused">Why the tool did not answer it; null where it did.</param>
    public sealed record Answer(long Id, JsonPart? Result, string? Refused) : ToolMessage;

    /// <summary>What the tool tells of itself.</summary>
    /// <param name="Name">What it tells.</param>
    /// <param name="Parameters">What of; null for nothing.</param>
    public sealed record Told(string Name, JsonPart? Parameters) : ToolMessage;

    /// <summary>A question of the tool's own, which it waits for the answer of.</summary>
    /// <param name="Id">What the tool named it by.</param>
    /// <param name="Method">What it asks.</param>
    /// <param name="Parameters">What of; null for nothing.</param>
    public sealed record Asking(JsonPart Id, string Method, JsonPart? Parameters) : ToolMessage;
}

/// <summary>JSON-RPC 2.0 under a length header: the language server protocol's shape.</summary>
public sealed class LanguageServerProtocol : ToolProtocol
{
    /// <summary>JSON-RPC's code of an error of the one asked.</summary>
    private const int NotAnswered = -32603;

    /// <summary>JSON-RPC's code of a question the one asked does not know.</summary>
    private const int NotFound = -32601;

    /// <inheritdoc/>
    public override ToolFraming Sent => ToolFraming.ContentLength;

    /// <inheritdoc/>
    public override ToolFraming Received => ToolFraming.ContentLength;

    /// <inheritdoc/>
    public override JsonObject Question(long id, string method, JsonNode? parameters)
    {
        var question = Telling(method, parameters);
        question.Insert(1, "id", id);
        return question;
    }

    /// <inheritdoc/>
    public override JsonObject Telling(string method, JsonNode? parameters)
    {
        var telling = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };

        // JSON-RPC's parameters are an object or a list, never null: none is a member left out.
        if (parameters is not null)
        {
            telling["params"] = parameters;
        }

        return telling;
    }

    /// <inheritdoc/>
    public override JsonObject Reply(JsonPart id, string method, ToolReply? reply)
    {
        return reply switch
        {
            null => Refusal(NotFound, $"'{method}' is not answered here"),
            { Refused: { } why } => Refusal(NotAnswered, why),
            _ => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = JsonDepth.ParseNode(id.GetRawText()), ["result"] = reply.Answer },
        };

        JsonObject Refusal(int code, string why)
            => new() { ["jsonrpc"] = "2.0", ["id"] = JsonDepth.ParseNode(id.GetRawText()), ["error"] = new JsonObject { ["code"] = code, ["message"] = why } };
    }

    /// <inheritdoc/>
    public override ToolMessage Read(JsonPart message)
        => (Member(message, "id"), Text(Member(message, "method"))) switch
        {
            ({ } id, { } method) => new ToolMessage.Asking(id, method, Member(message, "params")),
            (null, { } method) => new ToolMessage.Told(method, Member(message, "params")),
            ({ ValueKind: JsonValueKind.Number } id, null) when id.TryGetInt64(out var asked)
                => new ToolMessage.Answer(asked, Member(message, "result"), Member(message, "error") is { } error ? Text(Member(error, "message")) ?? "it says no reason" : null),
            _ => throw None(message),
        };
}

/// <summary>TypeScript's own server's shape, up to TypeScript 6 (<c>tsserver</c>): a question a line, each answer and each event under a length header.</summary>
public sealed class TypeScriptServerProtocol : ToolProtocol
{
    /// <inheritdoc/>
    public override ToolFraming Sent => ToolFraming.Lines;

    /// <inheritdoc/>
    public override ToolFraming Received => ToolFraming.ContentLength;

    /// <inheritdoc/>
    public override JsonObject Question(long id, string method, JsonNode? parameters)
    {
        var question = new JsonObject { ["seq"] = id, ["type"] = "request", ["command"] = method };

        if (parameters is not null)
        {
            question["arguments"] = parameters;
        }

        return question;
    }

    /// <inheritdoc/>
    /// <remarks>Every message to it is a request: one it answers nothing to is numbered 0, which no question is.</remarks>
    public override JsonObject Telling(string method, JsonNode? parameters) => Question(0, method, parameters);

    /// <inheritdoc/>
    public override ToolMessage Read(JsonPart message)
        => Text(Member(message, "type")) switch
        {
            "event" when Text(Member(message, "event")) is { } name => new ToolMessage.Told(name, Member(message, "body")),
            "response" when Member(message, "request_seq") is { ValueKind: JsonValueKind.Number } asked && asked.TryGetInt64(out var id)
                => new ToolMessage.Answer(id, Member(message, "body"), Member(message, "success") is { ValueKind: JsonValueKind.True } ? null : Text(Member(message, "message")) ?? "it says no reason"),
            _ => throw None(message),
        };
}

/// <summary>The Dart analyzer's own shape (<c>dart language-server --protocol=analyzer</c>): one message a line both ways, each question named by a text.</summary>
public sealed class DartAnalyzerProtocol : ToolProtocol
{
    /// <inheritdoc/>
    public override ToolFraming Sent => ToolFraming.Lines;

    /// <inheritdoc/>
    public override ToolFraming Received => ToolFraming.Lines;

    /// <inheritdoc/>
    public override JsonObject Question(long id, string method, JsonNode? parameters)
    {
        var question = new JsonObject { ["id"] = id.ToString(CultureInfo.InvariantCulture), ["method"] = method };

        if (parameters is not null)
        {
            question["params"] = parameters;
        }

        return question;
    }

    /// <inheritdoc/>
    /// <remarks>It answers every question: one whose answer nothing waits for is numbered 0, which no question is.</remarks>
    public override JsonObject Telling(string method, JsonNode? parameters) => Question(0, method, parameters);

    /// <inheritdoc/>
    public override ToolMessage Read(JsonPart message)
        => Text(Member(message, "event")) is { } name ? new ToolMessage.Told(name, Member(message, "params"))
            : long.TryParse(Text(Member(message, "id")), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                ? new ToolMessage.Answer(id, Member(message, "result"), Member(message, "error") is { } error ? Text(Member(error, "message")) ?? "it says no reason" : null)
            : throw None(message);
}
