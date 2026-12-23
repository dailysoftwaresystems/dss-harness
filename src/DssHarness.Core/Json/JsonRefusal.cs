using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DssHarness.Core.Json;

/// <summary>
/// A document a reader refused, said with where it stands: the one owner of saying a <see cref="JsonException"/> - a
/// configuration file's (<see cref="Configuration.JsonConfigStore"/>), a machine's own settings'
/// (<see cref="Configuration.MachineSettings"/>), a host's description of itself
/// (<see cref="Hosts.HostInspector"/>), a request a host is sent (<see cref="Hosts.HostAgentService"/>) and a record of a
/// run a host keeps (<see cref="Hosts.HostRunJournal"/>) alike, and of a state file's (<see cref="FileSystem.JsonStateFile"/>)
/// the words, which says the place its own way.
/// </summary>
/// <remarks>
/// The serializer names a value of the wrong form, a key nothing reads, a member left out, a null and a key written twice by
/// the .NET type that would have held them, which says nothing to the person who wrote the file. Each is said here in the
/// document's own words instead: what stands there, and what is wanted - a text, a number, a list of what, an object of which
/// keys - read from that type, so every key of every document is said by one rule and none is listed. A refusal in words of
/// the tool's own is said as it is.
/// </remarks>
public static class JsonRefusal
{
    /// <summary>
    /// The refusal, with the place in the document and the line it concerns, said <c>(at &lt;path&gt;, line N)</c>,
    /// N counted from 1. A document that is no JSON at all is said in the serializer's own words, which carry both already.
    /// </summary>
    /// <param name="exception">What the reader refused.</param>
    /// <param name="options">What the document was read with, which knows the keys each object of it takes; null where the refusal is to name none.</param>
    /// <param name="text">The document, which tells what stands where the refusal is; null where the reader does not hold it.</param>
    public static string Said(JsonException exception, JsonSerializerOptions? options = null, string? text = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var said = Worded(exception, options, text);

        if (said is null && exception.Message.Contains("LineNumber", StringComparison.Ordinal))
        {
            return exception.Message;
        }

        said ??= exception.Message;

        return (exception.Path, exception.LineNumber) switch
        {
            ({ } path, { } line) => $"{said} (at {path}, line {line + 1})",
            ({ } path, null) => $"{said} (at {path})",
            (null, { } line) => $"{said} (line {line + 1})",
            _ => said,
        };
    }

    /// <summary>What the serializer refused in the words of a .NET type, in the document's own; null for a refusal that names none.</summary>
    internal static string? Worded(JsonException exception, JsonSerializerOptions? options = null, string? text = null)
    {
        var message = exception.Message;

        if (Between(message, "The JSON value could not be converted to ", ". Path: ", 0) is var (form, _))
        {
            var stands = text is null ? null : Standing(text, exception.LineNumber, exception.BytePositionInLine);
            var wanted = TypeOf(form) is { } type ? Wanted(type, options, stands == Number) : null;

            return (stands, wanted) switch
            {
                ({ } there, { } what) => $"{there} stands where this is wanted: {what}",
                ({ } there, null) => $"{there} stands where the key takes none",
                (null, { } what) => $"what stands there is not what is wanted: {what}",
                _ => "what stands there is of a form the key does not take",
            };
        }

        if (Between(message, "The JSON property '", "' could not be mapped to any .NET member contained in type '", 0) is var (key, unmapped))
        {
            var keys = Between(message, string.Empty, "'", unmapped) is var (holder, _) && TypeOf(holder) is { } type ? KeysOf(type, options) : [];

            return $"'{key}' is a key nothing reads there" + (keys.Count == 0 ? string.Empty : $"; the keys read are {Quoted(keys)}");
        }

        if (Between(message, "JSON deserialization for type '", "' was missing required properties including: ", 0) is var (_, missing))
        {
            return $"what must be given is missing: {message[missing..].TrimEnd('.')}";
        }

        if (Between(message, "Duplicate property '", "' encountered during deserialization of type '", 0) is var (twice, _))
        {
            return $"'{twice}' is written twice; write it once";
        }

        foreach (var opens in (IReadOnlyList<string>)["The property or field '", "The constructor parameter '"])
        {
            if (message.Contains("null values", StringComparison.Ordinal) && Between(message, opens, "' on type '", 0) is var (none, _))
            {
                return $"'{JsonNamingPolicy.CamelCase.ConvertName(none)}' is null; give it a value or remove it";
            }
        }

        return null;
    }

    /// <summary>What <paramref name="message"/> holds from <paramref name="from"/> between two marks, the first where it stands, and where the second ends.</summary>
    private static (string Held, int End)? Between(string message, string opens, string closes, int from)
    {
        if (string.CompareOrdinal(message, from, opens, 0, opens.Length) != 0)
        {
            return null;
        }

        var start = from + opens.Length;
        var end = message.IndexOf(closes, start, StringComparison.Ordinal);

        return end < 0 ? null : (message[start..end], end + closes.Length);
    }

    /// <summary>The words of a number, which a whole number's bounds are said beside.</summary>
    private const string Number = "a number";

    /// <summary>
    /// What stands in <paramref name="text"/> where the serializer stopped, by the last byte of the token it had read there; null
    /// where that is no value's.
    /// </summary>
    private static string? Standing(string text, long? line, long? position)
    {
        if (line is not { } wanted || position is not { } after)
        {
            return null;
        }

        var start = 0;

        for (var passed = 0L; passed < wanted; passed++)
        {
            var ended = text.IndexOf('\n', start);

            if (ended < 0)
            {
                return null;
            }

            start = ended + 1;
        }

        var end = text.IndexOf('\n', start);
        var bytes = Encoding.UTF8.GetBytes(text[start..(end < 0 ? text.Length : end)]);

        return after < 1 || after > bytes.Length ? null : (char)bytes[after - 1] switch
        {
            '{' => "an object",
            '[' => "a list",
            '"' => "a text",
            'e' => "true or false",
            'l' => "null",
            >= '0' and <= '9' => Number,
            _ => null,
        };
    }

    /// <summary>The type a message names as a type spells itself, of this tool's own and of what .NET holds values in; null where neither has it.</summary>
    private static Type? TypeOf(string named)
    {
        try
        {
            return Type.GetType(
                named,
                assemblyResolver: null,
                (_, name, _) => typeof(JsonRefusal).Assembly.GetType(name) ?? typeof(object).Assembly.GetType(name) ?? typeof(SortedDictionary<,>).Assembly.GetType(name),
                throwOnError: false);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>What <paramref name="type"/> is written as in a document; null where the type is read by words of its own.</summary>
    /// <param name="type">The type.</param>
    /// <param name="options">What the document is read with.</param>
    /// <param name="bounds">Whether a whole number is said with the numbers it may be: where a number stands already.</param>
    private static string? Wanted(Type type, JsonSerializerOptions? options, bool bounds)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        if (type.IsEnum)
        {
            return $"one of {Quoted(Enum.GetNames(type))}";
        }

        switch (Type.GetTypeCode(type))
        {
            case TypeCode.String:
                return "a text";
            case TypeCode.Boolean:
                return "true or false";
            case TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64:
                return bounds
                    ? string.Create(CultureInfo.InvariantCulture, $"a whole number from {type.GetField("MinValue")!.GetValue(null)} to {type.GetField("MaxValue")!.GetValue(null)}")
                    : "a whole number";
            case TypeCode.Single or TypeCode.Double or TypeCode.Decimal:
                return Number;
            case TypeCode.DateTime:
                return "a time";
        }

        if (HeldBy(type, typeof(IDictionary<,>), typeof(IReadOnlyDictionary<,>)) is [_, var value])
        {
            return $"an object of names, each with {Wanted(value, options, bounds: false) ?? "its value"}";
        }

        if (HeldBy(type, typeof(IEnumerable<>)) is [var item])
        {
            return $"a list, each item {Wanted(item, options, bounds: false) ?? "a value"}";
        }

        var keys = KeysOf(type, options);

        return keys.Count > 0 ? $"an object of the keys {Quoted(keys)}"
            : typeof(IEnumerable).IsAssignableFrom(type) || type.IsPrimitive || type.IsValueType ? null
            : "an object";
    }

    /// <summary>What <paramref name="type"/> holds, as the first of <paramref name="shapes"/> it is says; null where it is none.</summary>
    private static Type[]? HeldBy(Type type, params ReadOnlySpan<Type> shapes)
    {
        foreach (var shape in shapes)
        {
            foreach (var one in (IEnumerable<Type>)[type, .. type.GetInterfaces()])
            {
                if (one.IsGenericType && one.GetGenericTypeDefinition() == shape)
                {
                    return one.GetGenericArguments();
                }
            }
        }

        return null;
    }

    /// <summary>The keys an object read as <paramref name="type"/> takes, in the order it declares them; none where the reader's options are not known, or it is no object of keys.</summary>
    private static IReadOnlyList<string> KeysOf(Type type, JsonSerializerOptions? options)
        => options?.GetTypeInfo(type) is { Kind: JsonTypeInfoKind.Object } read
            ? [.. read.Properties.Where(property => property.Set is not null || property.AssociatedParameter is not null).Select(property => property.Name)]
            : [];

    private static string Quoted(IReadOnlyList<string> names) => string.Join(", ", names.Select(name => $"'{name}'"));
}
