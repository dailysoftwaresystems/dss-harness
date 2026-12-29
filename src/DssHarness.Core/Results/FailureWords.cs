using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Text;

namespace DssHarness.Core.Results;

/// <summary>
/// The messages of one test as a person reads them one after another, each thing told once: a message that is a JSON document a
/// test dumped is said by the values in it that hold something, each by its place, a record of several JSON lines by how many
/// they are, and a clause of a message that one before it said is <see cref="Said"/>. What is left out is marked, and stands whole in the failure's item.
/// </summary>
/// <remarks>
/// What was said before is told by <see cref="AnyMachines"/>: one failure on two machines names each one's own folders, run and
/// times, and is one failure all the same. What is said is always as the machine wrote it; only what is compared is not.
/// </remarks>
internal sealed class FailureWords
{
    /// <summary>What stands where something was said before, or was left out.</summary>
    internal const string Said = "\u2026";

    /// <summary>The characters a clause holds past which it is told once: a shorter one is what a sentence is read by.</summary>
    private const int Telling = 40;

    /// <summary>How many of a path's last names tell it, whatever holds them: a file, and what it stands in.</summary>
    private const int NamesOfAPath = 3;

    /// <summary>What stands, as two texts are compared, for what a machine alone gives.</summary>
    private const string Its = "\u2022";

    private static readonly Regex Run = LinearRegex.Compile(RunId.Pattern, RegexOptions.CultureInvariant);

    /// <summary>A path from a root, as a slash is written once every one is a forward one: where a word begins, never within an address, and up to what parts it from the next of a list.</summary>
    private static readonly Regex Rooted = LinearRegex.Compile(@"(?<before>^|[\s'""=(\[<>,;])(?:[A-Za-z]:/|/)(?<names>(?:[^'""\s;,:]|:[^/'""\s;,])+)", RegexOptions.CultureInvariant);

    /// <summary>The digits a folder's drawn name holds at the least: a shorter name may be a word.</summary>
    private const int DrawnDigits = 8;

    /// <summary>How long something took, where the words before it say that it is that: any other time may be what a test is about.</summary>
    private static readonly Regex Took = LinearRegex.Compile(@"(?<before>\bafter |\bduration: )[0-9]+(?:\.[0-9]+)?(?:ms|s|m|h)(?: ?[0-9]+(?:ms|s|m|h))*", RegexOptions.CultureInvariant);

    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    private readonly HashSet<string> _lines = new(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="text"/> as one machine's is compared with another's: every slash a forward one, a run's id and how long
    /// something took left out, and a path from a root by its last names alone, none of them before a folder that was drawn for it.
    /// </summary>
    /// <param name="text">The text, as a machine wrote it.</param>
    public static string AnyMachines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var paths = Rooted.Replace(SpeltPath.WindowsForward(text), path => $"{path.Groups["before"].Value}{Its}/{End(path.Groups["names"].Value)}");

        return Took.Replace(Run.Replace(paths, Its), took => took.Groups["before"].Value + Its);

        static string End(string path)
        {
            var names = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var from = Array.FindLastIndex(names, IsDrawn) + 1;

            return string.Join('/', names[Math.Max(from, names.Length - NamesOfAPath)..]);
        }

        // The name of a folder made for one use of it, as this tool's temporaries are named, has no meaning on another machine.
        static bool IsDrawn(string name) => name.Length >= DrawnDigits && FileContentHash.SpellsPrefix(name) && name.Any(char.IsAsciiDigit);
    }

    /// <summary>
    /// The lines of <paramref name="message"/> that no message told before it has, as <see cref="Of"/> tells them: what this
    /// machine's failure says and theirs did not. None where it says nothing of its own.
    /// </summary>
    /// <param name="message">The message, whole.</param>
    public IReadOnlyList<string> More(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        // A document is told by its values, each by its place, so one of its lines alone tells nothing.
        return Dumped(message) is { } values
            ? Values([.. values.Where(value => !_lines.Contains(AnyMachines($"{value.Place}: {value.Text}")))])
            : [.. Told([.. LinesOf(message).Where(line => !_lines.Contains(AnyMachines(line)))]).Where(line => line.Trim() != Said)];
    }

    /// <summary>The lines <paramref name="message"/> is told by, after those told of this test before.</summary>
    /// <param name="message">The message, whole.</param>
    public IReadOnlyList<string> Of(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (Dumped(message) is { } values)
        {
            return Values(values) is { Count: > 0 } told ? told : [Said];
        }

        return Told([.. LinesOf(message)]);
    }

    private static IEnumerable<string> LinesOf(string message) => message.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0);

    /// <summary>The values of a dump, each by its place: it says one reason in several of its members, and each is told where it stands first.</summary>
    private List<string> Values(IReadOnlyList<(string Place, string Text)> values)
    {
        foreach (var (place, text) in values)
        {
            _ = _lines.Add(AnyMachines($"{place}: {text}"));
        }

        // Its members are one machine's, so what one of them says again is told by its words as they are: a path or a time that differs
        // between two of them may be all that went wrong.
        var own = new HashSet<string>(StringComparer.Ordinal);
        var here = new HashSet<string>(StringComparer.Ordinal);
        List<string> told = [.. values.Select(value => (value.Place, Text: Once(value.Text, own, here))).Where(value => value.Text != Said).Select(value => $"{value.Place}: {value.Text}")];

        _told.UnionWith(own);

        return told.Count == 0 ? told : [.. told, Said];
    }

    private List<string> Told(IReadOnlyList<string> message)
    {
        // Within one message a clause stands as often as it was written: what was expected and what came differ in one word.
        // What it tells is kept apart until it is told, so telling k messages reads what was told before of none of them again.
        var own = new HashSet<string>(StringComparer.Ordinal);
        List<string> lines = [.. WithoutRecords(message).Select(line => Once(line, own))];

        foreach (var line in message)
        {
            Work.Step();
            _ = _lines.Add(AnyMachines(line));
        }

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

    /// <summary><paramref name="text"/> with each clause told before marked said, and each that was not told added to <paramref name="own"/>, as it is compared; told too is one <paramref name="here"/> holds as it is written, which it is then added to.</summary>
    private string Once(string text, HashSet<string> own, HashSet<string>? here = null)
    {
        var said = new StringBuilder();
        var left = false;

        foreach (var clause in Clauses(text))
        {
            Work.Step();
            var words = clause.Trim();
            var compared = words.Length > Telling ? AnyMachines(words) : null;
            var told = compared is not null && (_told.Contains(compared) || here?.Contains(words) == true);

            if (compared is not null && !told)
            {
                _ = own.Add(compared);
                _ = here?.Add(words);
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
