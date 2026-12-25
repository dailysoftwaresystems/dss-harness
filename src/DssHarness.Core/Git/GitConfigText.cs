using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>
/// How the tool writes a section of a git configuration file, so that git reads each value back exactly as it was given:
/// every value in double quotes, with the backslash, the double quote, the line break and the tab escaped as git's own
/// parser reads them. A path holds any of those on some system, and written bare a backslash would be read as an escape, a
/// <c>;</c> or a <c>#</c> as the start of a comment, and leading or trailing blanks dropped. And how the tool reads one,
/// as git's own parser does (<see cref="Read"/>), where the tool takes what a file the work wrote says without git.
/// </summary>
internal static class GitConfigText
{
    /// <summary>The section <paramref name="name"/>, holding <paramref name="entries"/> in the order given, as lines ending in a line feed.</summary>
    /// <param name="name">The section's name, such as <c>core</c>: written as given, so one of letters, digits, <c>-</c> and <c>.</c>.</param>
    /// <param name="entries">Each key, without its section, and its value.</param>
    public static string Section(string name, IEnumerable<(string Key, string Value)> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(entries);

        var text = new StringBuilder().Append('[').Append(name).Append("]\n");

        foreach (var (key, value) in entries)
        {
            text.Append('\t').Append(key).Append(" = ").Append(Quoted(value)).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// The subsection <paramref name="subsection"/> of the section <paramref name="name"/>, holding <paramref name="entries"/>
    /// in the order given, as lines ending in a line feed: its header <c>[name "subsection"]</c>, the subsection's
    /// <c>\</c> and <c>"</c> each after a <c>\</c>, as git's parser reads them back (<see cref="Read"/>).
    /// </summary>
    /// <param name="name">The section's name, such as <c>remote</c>: written as given, so one of letters, digits, <c>-</c> and <c>.</c>.</param>
    /// <param name="subsection">The subsection's name, as git reads it: any characters but a line feed.</param>
    /// <param name="entries">Each key, without its section, and its value.</param>
    /// <exception cref="ArgumentException"><paramref name="subsection"/> holds a line feed, which no header git reads holds.</exception>
    public static string Subsection(string name, string subsection, IEnumerable<(string Key, string Value)> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(subsection);
        ArgumentNullException.ThrowIfNull(entries);

        if (subsection.Contains('\n', StringComparison.Ordinal))
        {
            throw new ArgumentException("A subsection's name holds no line feed.", nameof(subsection));
        }

        var header = new StringBuilder().Append('[').Append(name).Append(" \"");

        foreach (var character in subsection)
        {
            header.Append(character is '\\' or '"' ? "\\" + character : character.ToString());
        }

        var section = Section(name, entries);

        return header.Append("\"]").Append(section.AsSpan(section.IndexOf('\n', StringComparison.Ordinal))).ToString();
    }

    /// <summary>
    /// One key as a configuration file holds it, under a header of its own, as lines ending in a line feed: its value quoted
    /// (<see cref="Quoted"/>), or its name alone where it has none, which git takes for true - so git reads it back as
    /// <paramref name="entry"/> says (<see cref="Read"/>).
    /// </summary>
    /// <param name="entry">The key, with its section and its subsection.</param>
    /// <exception cref="ArgumentException">It stands in no section, as a key before any header does, or its subsection holds a line feed.</exception>
    public static string Entry(GitConfigEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.Section.Length == 0)
        {
            throw new ArgumentException($"'{entry.Key}' stands before any section, and the tool writes no key under no header.", nameof(entry));
        }

        if (entry.Value is { } value)
        {
            return entry.Subsection is { } subsection ? Subsection(entry.Section, subsection, [(entry.Key, value)]) : Section(entry.Section, [(entry.Key, value)]);
        }

        var header = entry.Subsection is { } named ? Subsection(entry.Section, named, []) : Section(entry.Section, []);

        return $"{header}\t{entry.Key}\n";
    }

    /// <summary>
    /// Whether <paramref name="text"/>, a git configuration file's, may hold a header opening the section
    /// <paramref name="name"/> or one of its subsections - <c>[name]</c>, <c>[name "sub"]</c>, <c>[name.sub]</c> - as git's
    /// parser reads a header: <c>[</c> followed at once by the name, in any case, and by no character a section's name goes
    /// on with (a letter, a digit or <c>-</c>). A file holding no such spelling holds no key of the section, whatever its
    /// values, comments and other sections spell; one that holds it - a value or a comment spelling it among them - may.
    /// </summary>
    /// <param name="text">The configuration file's text.</param>
    /// <param name="name">The section's name: letters, digits and <c>-</c>.</param>
    public static bool MayOpenSection(string text, string name)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var opening = "[" + name;

        for (var at = text.IndexOf(opening, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(opening, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var after = at + opening.Length;

            if (after == text.Length || !(char.IsAsciiLetterOrDigit(text[after]) || text[after] == '-'))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Every key <paramref name="text"/> sets, in order, as git's own parser reads a configuration file (git's
    /// <c>config.c</c>): a byte order mark at its start passed; blanks, and comments from a <c>#</c> or a <c>;</c>, passed;
    /// a section's header - <c>[name]</c>, <c>[name "sub"]</c> with <c>\</c> taking the next character as it is, or the
    /// old <c>[name.sub]</c>, whose subsection is lowercased - and keys after it on the same line or the next, and before
    /// any, as git reads them too, in no section; a key's name,
    /// a letter then letters, digits and <c>-</c>, lowercased as a section's is; and its value after <c>=</c>, its blanks at
    /// either end dropped but those inside quotes, a <c>#</c> or <c>;</c> outside quotes starting a comment, a <c>"</c>
    /// opening or closing quotes, and <c>\</c> before a line feed going on to the next line, before <c>n</c>, <c>t</c>,
    /// <c>b</c>, <c>"</c> or <c>\</c> standing for that character - or no value at all, where no <c>=</c> follows the name.
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <returns>Each key, its section and subsection with it, and its value; null where it has none, which git takes for true.</returns>
    /// <exception cref="FormatException">The text is none git reads: git refuses the file, and nothing of it is taken.</exception>
    public static IReadOnlyList<GitConfigEntry> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return Entries(text);
    }

    /// <summary>
    /// Every key the configuration file of <paramref name="bytes"/> sets, as git reads it (<see cref="Read"/>): as UTF-8;
    /// or, where they are none - which git reads all the same, as bytes - each byte as the character of its own value, a
    /// byte order mark at the start passed, which reads every section's and key's name as git does, these being ASCII.
    /// Such a file that names a file to include (<see cref="Includes"/>) is refused: its name is bytes the tool cannot
    /// name a file by as git finds it, so neither can it weigh what that file includes in turn.
    /// </summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <exception cref="FormatException">They are none git reads; or no UTF-8, and they name a file to include.</exception>
    public static IReadOnlyList<GitConfigEntry> ReadBytes(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        if (Utf8Text.TryDecode(bytes, out var text, out var problem))
        {
            return Entries(text);
        }

        var marked = Utf8Text.OpensWithByteOrderMark(bytes) ? Encoding.UTF8.Preamble.Length : 0;
        var entries = Entries(Encoding.Latin1.GetString(bytes, marked, bytes.Length - marked));

        return entries.Any(Includes)
            ? throw new FormatException($"it {problem}, and names a file to include, which the tool cannot name as git finds it")
            : entries;
    }

    /// <summary>
    /// Whether <paramref name="entry"/> names a file to include, as git takes one whether its condition holds or not:
    /// <c>include.path</c>, or <c>includeIf.&lt;condition&gt;.path</c>.
    /// </summary>
    /// <param name="entry">A key a configuration file sets.</param>
    public static bool Includes(GitConfigEntry entry)
        => entry is { Section: "include", Subsection: null, Key: "path" } or { Section: "includeif", Subsection: not null, Key: "path" };

    /// <summary>Every key <paramref name="text"/> sets (<see cref="Read"/>).</summary>
    private static List<GitConfigEntry> Entries(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var entries = new List<GitConfigEntry>();
        var at = text.StartsWith('\uFEFF') ? 1 : 0;
        string? section = null;
        string? subsection = null;

        while (at < text.Length)
        {
            var character = text[at];

            if (character is ' ' or '\t' or '\r' or '\n')
            {
                at++;
                continue;
            }

            if (character is '#' or ';')
            {
                at = LineEnd(text, at);
                continue;
            }

            if (character == '[')
            {
                (section, subsection, at) = Header(text, at + 1);
                continue;
            }

            // A key before any section git reads too, by its own name alone.
            if (!char.IsAsciiLetter(character))
            {
                throw new FormatException($"a key starts with a letter, and '{character}' at {at} is none");
            }

            var start = at;

            while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] == '-'))
            {
                at++;
            }

            var key = text[start..at].ToLowerInvariant();

            while (at < text.Length && text[at] is ' ' or '\t')
            {
                at++;
            }

            // A line's end, alone, gives no value; a comment there is none git reads after a key.
            if (at >= text.Length || text[at] == '\n' || (text[at] == '\r' && at + 1 < text.Length && text[at + 1] == '\n'))
            {
                entries.Add(new GitConfigEntry(section ?? string.Empty, subsection, key, null));
                continue;
            }

            if (text[at] != '=')
            {
                throw new FormatException($"the key '{key}' is followed by '{text[at]}', where git reads '=' or the line's end");
            }

            (var value, at) = Value(text, at + 1);
            entries.Add(new GitConfigEntry(section ?? string.Empty, subsection, key, value));
        }

        return entries;
    }

    /// <summary>Where the line <paramref name="at"/> is in ends: at its line feed, or at the text's end.</summary>
    private static int LineEnd(string text, int at)
    {
        var feed = text.IndexOf('\n', at);

        return feed < 0 ? text.Length : feed;
    }

    /// <summary>A section's header from just after its <c>[</c>: its name, lowercased, its subsection, and where its <c>]</c> ends.</summary>
    /// <exception cref="FormatException">It is no header git reads.</exception>
    private static (string Section, string? Subsection, int At) Header(string text, int at)
    {
        var start = at;

        while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is '-' or '.'))
        {
            at++;
        }

        var name = text[start..at];

        if (name.Length == 0 || at >= text.Length)
        {
            throw new FormatException("a section's header is not ended");
        }

        if (text[at] == ']')
        {
            // The old form, [name.sub]: its subsection lowercased, as git does.
            var dot = name.IndexOf('.', StringComparison.Ordinal);

            return dot < 0
                ? (name.ToLowerInvariant(), null, at + 1)
                : (name[..dot].ToLowerInvariant(), name[(dot + 1)..].ToLowerInvariant(), at + 1);
        }

        if (text[at] is not (' ' or '\t'))
        {
            throw new FormatException($"'{text[at]}' in a section's header is none git reads");
        }

        while (at < text.Length && text[at] is ' ' or '\t')
        {
            at++;
        }

        if (at >= text.Length || text[at] != '"')
        {
            throw new FormatException("a subsection's name must be quoted");
        }

        var subsection = new StringBuilder();

        for (at++; ; at++)
        {
            if (at >= text.Length || text[at] == '\n')
            {
                throw new FormatException("a subsection's name is not ended");
            }

            if (text[at] == '"')
            {
                break;
            }

            if (text[at] == '\\')
            {
                at++;

                if (at >= text.Length || text[at] == '\n')
                {
                    throw new FormatException("a subsection's name is not ended");
                }
            }

            subsection.Append(text[at]);
        }

        at++;

        if (at >= text.Length || text[at] != ']')
        {
            throw new FormatException("a section's header is not ended by ']'");
        }

        return (name.ToLowerInvariant(), subsection.ToString(), at + 1);
    }

    /// <summary>A value from just after its <c>=</c>, as git's <c>parse_value</c> reads it, and where its line ends.</summary>
    /// <exception cref="FormatException">It is none git reads: a quote not closed on its line, or an escape git refuses.</exception>
    private static (string Value, int At) Value(string text, int at)
    {
        var value = new StringBuilder();
        var quoted = false;
        var comment = false;
        var spaces = 0;

        for (; at < text.Length; at++)
        {
            var character = text[at];

            if (character == '\n')
            {
                if (quoted)
                {
                    throw new FormatException("a value's quote is not closed on its line");
                }

                break;
            }

            if (comment)
            {
                continue;
            }

            if (!quoted && character is ' ' or '\t' or '\r')
            {
                if (value.Length > 0)
                {
                    spaces++;
                }

                continue;
            }

            if (!quoted && character is ';' or '#')
            {
                comment = true;
                continue;
            }

            value.Append(' ', spaces);
            spaces = 0;

            if (character == '\\')
            {
                at++;

                if (at >= text.Length)
                {
                    throw new FormatException("a value ends with a '\\'");
                }

                switch (text[at])
                {
                    case '\n':
                        continue;
                    case '\r' when at + 1 < text.Length && text[at + 1] == '\n':
                        // A carriage return and a line feed are one line's end to git.
                        at++;
                        continue;
                    case 'n':
                        value.Append('\n');
                        continue;
                    case 't':
                        value.Append('\t');
                        continue;
                    case 'b':
                        value.Append('\b');
                        continue;
                    case '\\' or '"':
                        value.Append(text[at]);
                        continue;
                    default:
                        throw new FormatException($"'\\{text[at]}' is no escape git reads in a value");
                }
            }

            if (character == '"')
            {
                quoted = !quoted;
                continue;
            }

            value.Append(character);
        }

        if (quoted)
        {
            throw new FormatException("a value's quote is not closed");
        }

        return (value.ToString(), at);
    }

    /// <summary><paramref name="value"/> as a git configuration file holds it: in double quotes, escaped where git's parser reads an escape.</summary>
    /// <param name="value">The value.</param>
    public static string Quoted(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var quoted = new StringBuilder("\"");

        foreach (var character in value)
        {
            quoted.Append(character switch
            {
                '\\' => @"\\",
                '"' => "\\\"",
                '\n' => @"\n",
                '\t' => @"\t",
                _ => character.ToString(),
            });
        }

        return quoted.Append('"').ToString();
    }
}

/// <summary>One key a git configuration file sets (<see cref="GitConfigText.Read"/>).</summary>
/// <param name="Section">Its section, lowercased; empty for a key before any section's header.</param>
/// <param name="Subsection">Its subsection as written; null where none.</param>
/// <param name="Key">Its name, lowercased.</param>
/// <param name="Value">Its value; null where none was given, which git takes for true.</param>
internal sealed record GitConfigEntry(string Section, string? Subsection, string Key, string? Value)
{
    /// <summary>Its whole name, as git names it: section, subsection where there is one, and key, parted by dots - the key alone before any section.</summary>
    public string Name => Section.Length == 0 ? Key : Subsection is null ? $"{Section}.{Key}" : $"{Section}.{Subsection}.{Key}";
}
