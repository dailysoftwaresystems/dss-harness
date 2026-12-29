using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Ci;

/// <summary>
/// The messages of one test as a person reads them one after another, each thing told once: a message that is a JSON document a
/// test dumped is said by the values in it that hold something, each by its place, a record of several JSON lines by how many
/// they are, and a clause of a message that one before it said is <see cref="Said"/>. What is left out is marked, and stands whole in the failure's item.
/// </summary>
internal sealed class FailureWords
{
    /// <summary>What stands where something was said before, or was left out.</summary>
    internal const string Said = "\u2026";

    /// <summary>The characters a clause holds past which it is told once: a shorter one is what a sentence is read by.</summary>
    private const int Telling = 40;

    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    /// <summary>The lines <paramref name="message"/> is told by, after those told of this test before.</summary>
    /// <param name="message">The message, whole.</param>
    public IReadOnlyList<string> Of(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (Dumped(message) is { } values)
        {
            // A dump says one reason in several of its members: each is told where it stands first.
            return [.. values.Select(value => (value.Place, Text: Once(value.Text))).Where(value => value.Text != Said).Select(value => $"{value.Place}: {value.Text}"), Said];
        }

        // Within one message a clause stands as often as it was written: what was expected and what came differ in one word.
        // What it tells is kept apart until it is told, so telling k messages reads what was told before of none of them again.
        var own = new HashSet<string>(StringComparer.Ordinal);
        List<string> lines = [.. WithoutRecords(message.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0)).Select(line => Once(line, own))];

        foreach (var clause in own)
        {
            Work.Step();
            _told.Add(clause);
        }

        return lines;
    }

    /// <summary>The lines of a message, with a record of several lines, each a JSON object, told by how many they are.</summary>
    private static IEnumerable<string> WithoutRecords(IEnumerable<string> lines)
    {
        var records = new List<string>();

        foreach (var line in lines)
        {
            if (line.AsSpan().TrimStart() is ['{', .., '}'] && Dumped(line) is not null)
            {
                records.Add(line);
                continue;
            }

            foreach (var told in Told())
            {
                yield return told;
            }

            yield return line;
        }

        foreach (var told in Told())
        {
            yield return told;
        }

        IReadOnlyList<string> Told()
        {
            IReadOnlyList<string> told = records.Count > 1 ? [$"{Said} {ReportText.Counted(records.Count, "line")} of JSON"] : [.. records];
            records.Clear();

            return told;
        }
    }

    /// <summary><paramref name="text"/> with each clause told before marked said, and each that was not told: from now on, or added to <paramref name="own"/>.</summary>
    private string Once(string text, HashSet<string>? own = null)
    {
        var said = new StringBuilder();
        var left = false;

        foreach (var clause in Clauses(text))
        {
            Work.Step();
            var words = clause.Trim();
            var told = words.Length > Telling && _told.Contains(words);

            if (words.Length > Telling && !told)
            {
                _ = (own ?? _told).Add(words);
            }

            if (told)
            {
                said.Append(left ? string.Empty : clause.StartsWith(' ') ? " " + Said : Said);
                left = true;
                continue;
            }

            said.Append(left && !clause.StartsWith(' ') ? " " : string.Empty).Append(clause);
            left = false;
        }

        return said.ToString();
    }

    /// <summary>The clauses of a line, each with what ends it: a full stop, a colon or a semicolon with a space after it.</summary>
    private static IEnumerable<string> Clauses(string text)
    {
        var from = 0;

        for (var at = 0; at + 1 < text.Length; at++)
        {
            if (text[at] is '.' or ':' or ';' && text[at + 1] == ' ')
            {
                yield return text[from..(at + 1)];
                from = at + 1;
            }
        }

        yield return text[from..];
    }

    /// <summary>
    /// Each value the JSON document <paramref name="message"/> is holds, by its place, in its order, but those that hold nothing: a
    /// null, a false, a zero, an empty text, list or object. Null where the message is no object and no list.
    /// </summary>
    private static List<(string Place, string Text)>? Dumped(string message)
    {
        JsonNode? root;

        if (message.AsSpan().TrimStart() is not ['{' or '[', ..])
        {
            return null;
        }

        try
        {
            root = JsonDepth.ParseNode(message);
        }
        catch (JsonException)
        {
            return null;
        }

        var values = new List<(string Place, string Text)>();
        var left = new Stack<(JsonPlace Place, JsonNode? Node)>([(JsonPlace.Root, root)]);

        while (left.TryPop(out var one))
        {
            switch (one.Node)
            {
                case JsonObject members:
                    foreach (var (name, value) in members.Reverse())
                    {
                        left.Push((one.Place.Member(name), value));
                    }

                    break;
                case JsonArray items:
                    for (var at = items.Count - 1; at >= 0; at--)
                    {
                        left.Push((one.Place.Item(at), items[at]));
                    }

                    break;
                case { } value when value.ToWords() is { Length: > 0 } text && text is not ("false" or "0"):
                    values.Add((one.Place.Path()[1..].TrimStart('.'), text.ReplaceLineEndings(" ")));
                    break;
            }
        }

        return values;
    }
}
