using System.Globalization;
using DssHarness.Core.Output;

namespace DssHarness.Core.Codebase;

/// <summary>One place an answer lists under its file: the declaration it stands in, its line, and what is said of it there.</summary>
/// <param name="Path">The file, relative to the tree; empty for a declaration that stands in none.</param>
/// <param name="Holder">The declaration it stands in, as the answer names it; empty where none does.</param>
/// <param name="Line">The line; 0 where no line makes it.</param>
/// <param name="How">What is said of it: what it does, or how it is reached; empty for nothing.</param>
/// <param name="To">The last line, where the place is more than one.</param>
internal sealed record GraphListed(string Path, (string? Type, string Name) Holder, int Line, string How = "", int To = 0)
{
    /// <summary>What it does that with; no name where that needs no word.</summary>
    public (string? Type, string Name) Of { get; init; } = (null, string.Empty);

    /// <summary>Whether a search of the text found it.</summary>
    public bool Hit { get; init; }

    /// <summary>The lines of the declaration it stands in, for whoever goes on to read it; none where the answer gives no line's text.</summary>
    public (int From, int To) Within { get; init; }
}

public static partial class GraphLines
{
    /// <summary>What is said of the place a declaration itself stands at.</summary>
    internal const string Declared = "declared";

    /// <summary>
    /// <paramref name="places"/> as every answer lists places: a file once, beneath it each declaration of it once by its name, and after that what is said of its lines, each thing
    /// once with all its lines. No text of a line and no signature. A name that begins with a dot is of the type named before it - of a
    /// declaration, or of what one uses -, and lines with no word before them do what those before them do. By path, then by the first line of each declaration.
    /// </summary>
    /// <param name="places">The places.</param>
    /// <param name="textOf">
    /// The text of a file's line, where the answer gives it (null for one that was not read): each declaration is then a line with its own lines after its name, and beneath it each place, by its line, with what is done there and the
    /// text, so nobody opens the file to see what a use is.
    /// </param>
    internal static List<GraphEntry> ByFile(IEnumerable<GraphListed> places, Func<string, int, string?>? textOf = null)
    {
        var entries = new List<GraphEntry>();

        foreach (var file in places.GroupBy(place => place.Path, StringComparer.Ordinal).OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            var printed = file.Key.Length == 0 ? "in no file here" : ReportText.Printable(file.Key);
            var block = file.Key.Length == 0 ? null : CodeGraphIds.FileId(file.Key);
            entries.Add(new(printed, Lines: 0, GoesOn: printed, Node: block) { NamesFile = true });
            string? around = null;
            string? of = null;

            foreach (var holder in file.GroupBy(place => place.Holder).OrderBy(holder => holder.Min(place => place.Line)).ThenBy(holder => holder.Key.Name, StringComparer.Ordinal))
            {
                string? did = null;

                if (textOf is not null)
                {
                    entries.AddRange(Told(holder, file.Key, printed, block, ref around, ref of));
                    continue;
                }

                // Of one line all it does; then the lines that do the same, once.
                var said = holder.GroupBy(place => (place.Line, place.To))
                    .Select(line => (line.Key, Does: line.GroupBy(place => place.How, StringComparer.Ordinal).OrderBy(how => how.Key, StringComparer.Ordinal)
                        .Select(how => (How: how.Key, Of: how.Select(place => place.Of).Distinct().OrderBy(one => one.Type, StringComparer.Ordinal).ThenBy(one => one.Name, StringComparer.Ordinal).ToList())).ToList()))
                    .GroupBy(line => string.Join('\0', line.Does.Select(does => $"{does.How}\0{string.Join('\0', does.Of)}")), StringComparer.Ordinal)
                    .OrderBy(same => same.Min(line => line.Key))
                    .Select(same => string.Join(' ', new[] { string.Join(", ", same.First().Does.Select(Said).Where(Holds)) }
                        .Concat(same.Select(line => line.Key).Where(line => line.Line > 0).Order().Select(line => Lines(line.Line, line.To))).Where(Holds)))
                    .Where(Holds).ToList();
                var text = string.Join(' ', new[] { Named(holder.Key, ref around), string.Join("; ", said) }.Where(Holds));

                if (Holds(text))
                {
                    entries.Add(new("  " + text, GoesOn: printed, Node: block, Hit: holder.Any(place => place.Hit)));
                }

                string Said((string How, List<(string? Type, string Name)> Of) does)
                {
                    var names = string.Join(' ', does.Of.Select(one => Named(one, ref of)).Where(Holds));
                    var how = did == does.How && Holds(names) ? string.Empty : does.How;
                    did = does.How;
                    return string.Join(' ', new[] { how, names }.Where(Holds));
                }
            }
        }

        return entries;

        // A declaration with the text of each of its places: what stands on its own first line, and nowhere else, needs no line of its own for its name.
        IEnumerable<GraphEntry> Told(IGrouping<(string? Type, string Name), GraphListed> holder, string path, string printed, string? block, ref string? around, ref string? of)
        {
            var told = new List<GraphEntry>();
            var declared = holder.Where(place => place.How == Declared).Select(place => Lines(place.Line, place.To)).ToList();
            var span = holder.Select(place => place.Within).FirstOrDefault(within => within.From > 0);
            var name = string.Join(' ', new[] { Named(holder.Key, ref around), declared.Count > 0 ? $"{Declared} {string.Join(' ', declared)}" : span.From > 0 ? Lines(span.From, span.To) : string.Empty }.Where(Holds));

            if (Holds(name))
            {
                told.Add(new("  " + name, GoesOn: printed, Node: block));
            }

            foreach (var line in holder.Where(place => place.How != Declared && place.Line > 0).GroupBy(place => place.Line).OrderBy(line => line.Key))
            {
                var does = new List<string>();

                foreach (var how in line.GroupBy(place => place.How, StringComparer.Ordinal).OrderBy(how => how.Key, StringComparer.Ordinal))
                {
                    var names = new List<string>();

                    foreach (var one in how.Select(place => place.Of).Distinct().OrderBy(one => one.Type, StringComparer.Ordinal).ThenBy(one => one.Name, StringComparer.Ordinal))
                    {
                        names.Add(Named(one, ref of));
                    }

                    does.Add(string.Join(' ', names.Prepend(how.Key).Where(Holds)));
                }

                var what = string.Join(", ", does.Where(Holds));
                var text = textOf!(path, line.Key) is { } written ? $" | {ReportText.Printable(written.Trim())}" : string.Empty;
                told.Add(new($"    {line.Key.ToString(CultureInfo.InvariantCulture)}{(Holds(what) ? " " + what : string.Empty)}{text}", GoesOn: printed, Node: block, Hit: line.Any(place => place.Hit)));
            }

            return told;
        }

        static bool Holds(string word) => word.Length > 0;
    }

    /// <summary>A name after the type it is in, that type left out where the name <paramref name="before"/> was of it.</summary>
    internal static string Named((string? Type, string Name) one, ref string? before)
    {
        var same = one.Type is not null && one.Type == before;
        before = one.Type ?? before;
        return ReportText.Printable(same || one.Type is { Length: 0 } ? $".{one.Name}" : one.Type is null ? one.Name : $"{one.Type}.{one.Name}");
    }

    /// <summary>Lines as every answer writes them: one by its number, more by their first and last.</summary>
    internal static string Lines(int from, int to) => to > from ? $"{from.ToString(CultureInfo.InvariantCulture)}-{to.ToString(CultureInfo.InvariantCulture)}" : from.ToString(CultureInfo.InvariantCulture);
}
