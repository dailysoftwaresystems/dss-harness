using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Configuration;

/// <summary>One step from a value of <c>config.json</c> to one it holds: a member by its name, or an item of a list by its place.</summary>
/// <param name="Member">The member, its case aside as the file's reader leaves it; <see langword="null"/> for an item.</param>
/// <param name="Item">The item's place, from none.</param>
public sealed record ConfigStep(string? Member, int Item = 0);

/// <summary>
/// Sets one value of <c>config.json</c> in the text a person keeps: every other byte of it - its comments, its order, its
/// indentation, its line ends, its byte order mark - stays as it is.
/// </summary>
/// <remarks>
/// The file read and written whole again (<see cref="IConfigStore.Save"/>) would lose every comment and reorder every key,
/// which is for a file this tool makes and never for one a person has written in since.
/// </remarks>
public static class ConfigText
{
    private const string Indent = "  ";

    private static ReadOnlySpan<byte> Mark => [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// <paramref name="file"/> with <paramref name="value"/> at the end of <paramref name="path"/>: in the place of what is
    /// there, or as the last member of the nearest object of the path that is, in the members between that are not. It is
    /// written over lines, indented as the members beside it are, except where what it replaces or joins is on one line.
    /// </summary>
    /// <param name="file">The file's bytes, which the configuration's reader reads (<see cref="IConfigStore.Load"/>).</param>
    /// <param name="path">Where the value goes, from the root. Every item it names is there, and the last step is a member.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The file holds another kind of value along the path, or no such item.</exception>
    public static byte[] With(byte[] file, IReadOnlyList<ConfigStep> path, JsonNode value)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);

        var mark = file.AsSpan().StartsWith(Mark) ? Mark.Length : 0;
        var json = file.AsSpan(mark);
        var edit = EditOf(json, path, value);

        return [.. file.AsSpan(0, mark), .. json[..edit.From], .. Encoding.UTF8.GetBytes(edit.Text), .. json[edit.To..]];
    }

    private static Edit EditOf(ReadOnlySpan<byte> json, IReadOnlyList<ConfigStep> path, JsonNode value)
    {
        var reader = new Utf8JsonReader(json, JsonDepth.Reader with { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        reader.Read();

        for (var at = 0; at < path.Count; at++)
        {
            // A member said to be null is one that says nothing: the members the path goes on with stand in its place.
            if (reader.TokenType == JsonTokenType.Null)
            {
                return Replaced(json, ref reader, Within(path, at, value));
            }

            if (Into(json, ref reader, path[at]) is { } held)
            {
                return Added(json, held, path[at].Member!, Within(path, at + 1, value));
            }
        }

        return Replaced(json, ref reader, value);
    }

    /// <summary>
    /// Moves <paramref name="reader"/>, at an object or a list, to the value of it <paramref name="step"/> names, and answers
    /// null; where the object has no such member, what one that joins it needs to know of it.
    /// </summary>
    private static Held? Into(ReadOnlySpan<byte> json, ref Utf8JsonReader reader, ConfigStep step)
    {
        if (reader.TokenType != (step.Member is null ? JsonTokenType.StartArray : JsonTokenType.StartObject))
        {
            throw new InvalidOperationException($"'{step.Member ?? $"item {step.Item}"}' is looked for in a {reader.TokenType}.");
        }

        if (step.Member is not { } member)
        {
            for (var item = 0; reader.Read() && reader.TokenType != JsonTokenType.EndArray; item++)
            {
                if (item == step.Item)
                {
                    return null;
                }

                reader.Skip();
            }

            throw new InvalidOperationException($"The list has no item {step.Item}.");
        }

        var held = new Held((int)reader.TokenStartIndex, Close: 0, Last: null, Margin: null);

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = (int)reader.TokenStartIndex;
            var found = string.Equals(reader.GetString(), member, StringComparison.OrdinalIgnoreCase);

            reader.Read();

            if (found)
            {
                return null;
            }

            reader.Skip();
            held = held with { Last = (int)reader.BytesConsumed, Margin = MarginBefore(json, name) ?? held.Margin };
        }

        return held with { Close = (int)reader.TokenStartIndex };
    }

    /// <summary><paramref name="value"/> in the place of the value <paramref name="reader"/> is at.</summary>
    private static Edit Replaced(ReadOnlySpan<byte> json, ref Utf8JsonReader reader, JsonNode value)
    {
        var from = (int)reader.TokenStartIndex;

        reader.Skip();

        var to = (int)reader.BytesConsumed;
        var line = json[from..to].IndexOf((byte)'\n');

        if (line < 0)
        {
            return new Edit(from, to, JsonSerializer.Serialize(value, JsonConfigOptions.OnOneLine));
        }

        var outer = MarginOfLine(json, from);

        return new Edit(from, to, OverLines(value, LineEnd(json), outer, Step(outer, MarginOfLine(json, from + line + 1))));
    }

    /// <summary><paramref name="value"/> as the last member of the object <paramref name="held"/> says, named <paramref name="name"/>.</summary>
    private static Edit Added(ReadOnlySpan<byte> json, Held held, string name, JsonNode value)
    {
        var said = $"{JsonSerializer.Serialize(name, JsonConfigOptions.OnOneLine)}: ";

        // What its members stand after: the brace that opens it, or the comma after the last of them, which may be there.
        var comma = held.Last is { } last ? CommaAfter(json, last, held.Close) : held.Open + 1;
        var from = comma ?? held.Last!.Value;
        var before = comma is null ? "," : string.Empty;

        if (!json[held.Open..held.Close].Contains((byte)'\n'))
        {
            return new Edit(from, from, $"{before} {said}{JsonSerializer.Serialize(value, JsonConfigOptions.OnOneLine)}{(held.Open + 1 == held.Close ? " " : string.Empty)}");
        }

        var end = LineEnd(json);
        var outer = MarginOfLine(json, held.Open);
        var margin = held.Margin ?? outer + Step(outer, outer);
        var over = OverLines(value, end, margin, Step(outer, margin));

        if (held.Last is null)
        {
            return new Edit(from, from, $"{end}{margin}{said}{over}");
        }

        // After what follows the last member on its line, a comment of it among that, so the comment stays beside its member.
        var to = RestOfLine(json, from, held.Close);

        return new Edit(
            from,
            to,
            $"{before}{Encoding.UTF8.GetString(json[from..to])}{end}{margin}{said}{over}{(to == held.Close ? end + outer : string.Empty)}");
    }

    /// <summary><paramref name="value"/> in each member <paramref name="path"/> names from <paramref name="from"/> on.</summary>
    private static JsonNode Within(IReadOnlyList<ConfigStep> path, int from, JsonNode value)
    {
        var within = value.DeepClone();

        for (var at = path.Count - 1; at >= from; at--)
        {
            within = new JsonObject { [path[at].Member!] = within };
        }

        return within;
    }

    /// <summary><paramref name="value"/> as the configuration writes it, its lines after the first indented past <paramref name="margin"/> by <paramref name="step"/>.</summary>
    private static string OverLines(JsonNode value, string end, string margin, string step)
        => string.Join(
            end + margin,
            JsonSerializer.Serialize(value, JsonConfigOptions.Default).Split(JsonConfigOptions.NewLine).Select(line =>
            {
                var text = line.TrimStart(' ');

                return string.Concat(Enumerable.Repeat(step, (line.Length - text.Length) / Indent.Length)) + text;
            }));

    /// <summary>What one level is indented by, where a line is by <paramref name="outer"/> and one it holds by <paramref name="inner"/>.</summary>
    private static string Step(string outer, string inner)
        => inner.Length > outer.Length && inner.StartsWith(outer, StringComparison.Ordinal) ? inner[outer.Length..]
            : outer.EndsWith('\t') ? "\t"
            : Indent;

    /// <summary>How the file ends its lines, as its first one is.</summary>
    private static string LineEnd(ReadOnlySpan<byte> json)
        => json.IndexOf((byte)'\n') is > 0 and var first && json[first - 1] == '\r' ? "\r\n" : JsonConfigOptions.NewLine;

    /// <summary>The white space the line of <paramref name="at"/> starts with, where nothing else is before it there.</summary>
    private static string? MarginBefore(ReadOnlySpan<byte> json, int at)
    {
        var line = LineOf(json, at);

        return json[line..at].IndexOfAnyExcept((byte)' ', (byte)'\t') < 0 ? Encoding.UTF8.GetString(json[line..at]) : null;
    }

    private static string MarginOfLine(ReadOnlySpan<byte> json, int at)
    {
        var line = json[LineOf(json, at)..];
        var margin = line.IndexOfAnyExcept((byte)' ', (byte)'\t');

        return Encoding.UTF8.GetString(line[..(margin < 0 ? line.Length : margin)]);
    }

    private static int LineOf(ReadOnlySpan<byte> json, int at) => json[..at].LastIndexOf((byte)'\n') + 1;

    /// <summary>Where the comma after <paramref name="from"/> ends, with only white space and comments before it or <paramref name="close"/>; null where there is none.</summary>
    private static int? CommaAfter(ReadOnlySpan<byte> json, int from, int close)
    {
        for (var at = from; at < close;)
        {
            if (json[at] == ',')
            {
                return at + 1;
            }

            at = Past(json, at);
        }

        return null;
    }

    /// <summary>Where the line of <paramref name="from"/> ends, or <paramref name="close"/> before it, past each comment begun on it.</summary>
    private static int RestOfLine(ReadOnlySpan<byte> json, int from, int close)
    {
        var at = from;

        while (at < close && json[at] is not ((byte)'\n' or (byte)'\r'))
        {
            at = Past(json, at);
        }

        return at;
    }

    /// <summary>What is after the comment at <paramref name="at"/> - a line's, before its end - or after the byte there, where none is.</summary>
    private static int Past(ReadOnlySpan<byte> json, int at)
    {
        if (json[at] != '/')
        {
            return at + 1;
        }

        return json[at + 1] == '/'
            ? at + json[at..].IndexOfAny((byte)'\n', (byte)'\r')
            : at + json[at..].IndexOf("*/"u8) + 2;
    }

    /// <summary>A change of the text: what is from one byte to before another gives way to this.</summary>
    private readonly record struct Edit(int From, int To, string Text);

    /// <summary>What a member that joins an object needs to know of it.</summary>
    /// <param name="Open">Where its brace opens.</param>
    /// <param name="Close">Where its brace closes.</param>
    /// <param name="Last">Where its last member ends; null where it has none.</param>
    /// <param name="Margin">What its last member that starts a line is indented by; null where none does.</param>
    private sealed record Held(int Open, int Close, int? Last, string? Margin);
}
