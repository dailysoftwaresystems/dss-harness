using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The one owner of how a value a question is filled with is said to the person asked, who reads no JSON: a scalar as every
/// template fills it (<see cref="FlowValue.AsTemplateText"/>), and a list or an object in plain words. Where its placeholder
/// ends its line, each item of a list stands on a line of its own, numbered from 1, and each member of an object on one, by
/// its name; within a sentence, and within an item or a member, a list is its items with a semicolon between them, and an
/// object its members by their names. A list or an object that holds nothing is said as <see cref="FlowChecks.None"/>.
/// </summary>
internal static class FlowAskedText
{
    /// <summary><paramref name="value"/> on lines of its own, where it is a list or an object that holds anything; null where it is not, and is said within the line.</summary>
    /// <param name="value">The value.</param>
    internal static string? Lines(FlowValue value)
        => value.IsMissing || value.IsNull ? null : value.ToNode() switch
        {
            JsonArray { Count: > 0 } list => string.Join('\n', list.Select((item, at) => Numbered(item, at + 1))),
            JsonObject { Count: > 0 } members => Members(members),
            _ => null,
        };

    /// <summary><paramref name="value"/> within a line.</summary>
    /// <param name="value">The value.</param>
    internal static string Within(FlowValue value)
        => value.IsMissing || value.IsNull || value.ToNode() is not (JsonArray or JsonObject) ? value.AsTemplateText() : Within(value.ToNode());

    /// <summary>One item of a list, the lines after its first set in below its text.</summary>
    private static string Numbered(JsonNode? item, int number)
    {
        var before = $"{number.ToString(CultureInfo.InvariantCulture)}. ";
        var text = item is JsonObject { Count: > 0 } members ? Members(members) : Within(item);

        return before + SetIn(text, before.Length);
    }

    /// <summary><paramref name="text"/> with each line after its first set in, so it is read as the text's own and never as the next part's.</summary>
    private static string SetIn(string text, int by)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\n" + new string(' ', by), StringComparison.Ordinal);

    private static string Members(JsonObject members)
        => string.Join('\n', members.Select(member => $"{member.Key}: {SetIn(Within(member.Value), 2)}"));

    /// <summary>
    /// <paramref name="node"/> within a line, at any depth, on a stack of its own: a list or an object inside another stands
    /// in parentheses, so where each ends is told.
    /// </summary>
    private static string Within(JsonNode? node)
    {
        var said = new StringBuilder();
        var open = new Stack<Held>();
        Begin(node);

        while (open.TryPeek(out var under))
        {
            Work.Step();

            if (!under.Parts.MoveNext())
            {
                _ = open.Pop();

                if (open.Count > 0)
                {
                    said.Append(')');
                }

                continue;
            }

            if (under.Any)
            {
                said.Append(under.Between);
            }

            under.Any = true;

            if (under.Parts.Current.Key is { } name)
            {
                said.Append(name).Append(": ");
            }

            Begin(under.Parts.Current.Value);
        }

        return said.ToString();

        void Begin(JsonNode? value)
        {
            var held = value switch
            {
                JsonArray { Count: > 0 } list => new Held(list.Select(item => (Key: (string?)null, Value: item)).GetEnumerator(), "; "),
                JsonObject { Count: > 0 } members => new Held(members.Select(member => (Key: (string?)member.Key, member.Value)).GetEnumerator(), ", "),
                _ => null,
            };

            if (held is null)
            {
                said.Append(value is JsonArray or JsonObject ? FlowChecks.None : FlowValue.Of(value).AsTemplateText());
                return;
            }

            if (open.Count > 0)
            {
                said.Append('(');
            }

            open.Push(held);
        }
    }

    /// <summary>A list or an object being said: what is left of it, and what stands between two of its parts.</summary>
    private sealed class Held(IEnumerator<(string? Key, JsonNode? Value)> parts, string between)
    {
        public IEnumerator<(string? Key, JsonNode? Value)> Parts => parts;

        public string Between => between;

        public bool Any { get; set; }
    }
}
