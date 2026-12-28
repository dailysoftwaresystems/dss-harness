using System.Globalization;
using System.Text;

namespace DssHarness.Core.Codebase.Pytest;

/// <summary>
/// pytest's configuration, as pytest reads it - the one owner of it, which the graph's readings of Python and of a Python
/// project's files and the runner's pytest shards read through alike: the tables a file holds pytest's options in, by its name
/// (<see cref="PytestTables"/>); the option a value sets (<see cref="PytestOption"/>); whether a file is pytest's configuration
/// (<see cref="PytestHolds"/>); the words of an option of the args kind (<see cref="ArgsWords"/>, <see cref="ShellWords"/>) and
/// those a file sets (<see cref="PytestArgs"/>); and the two forms the files pytest takes its options from are written in, each
/// string a file sets with the keys it stands under - TOML's (<see cref="Toml"/>) and the INI form of a setup.cfg, a pytest.ini
/// and a tox.ini (<see cref="Ini"/>) - by which what else a pyproject.toml or a setup.cfg sets is read too.
/// </summary>
/// <remarks>
/// Each form is read a line at a time: a value over several lines - an array, an inline table, a multi-line string, a continued
/// option - is read whole, arrays and tables nested however deep held on a stack of the reading's own; a string's value is
/// TOML's, a multi-line one's among them, and an INI file's options are configparser's. A value whose bracket or string never
/// closes is read to the file's end - a one-line string to its line's - and the line it begins on is marked dynamic
/// (<see cref="Unclosed"/>, <see cref="UnclosedOnItsLine"/>).
/// </remarks>
internal static class PytestConfiguration
{
    /// <summary>
    /// The kind of the marks the reading makes of a value whose bracket or string never closes, the sign of the limit that says them
    /// in the help of a reading of the graph that reads through it (<see cref="CodeGraphLimit.Signs"/>).
    /// </summary>
    internal const string Unclosed = "unclosed";

    /// <summary>The kind of the mark of a string of one line that never closes on it: what is not read for what it is ends with the line.</summary>
    internal const string UnclosedOnItsLine = "unclosed-on-its-line";

    /// <summary>
    /// One string a file sets: the keys it stands under, its value, the line it is written on, whether it is an element of
    /// an array, and - of a setup.cfg's - its option's name as written, which names a package where the option is one's.
    /// </summary>
    internal sealed record Entry(IReadOnlyList<string> Path, string Value, int Line, bool Element = false, string? Option = null);

    /// <summary>Whether the file claimed by <paramref name="claimed"/> (in lower case) is written in the INI form - a .ini's and a .cfg's - and not in TOML.</summary>
    internal static bool IniForm(string claimed) => claimed.EndsWith(".ini", StringComparison.Ordinal) || claimed.EndsWith(".cfg", StringComparison.Ordinal);

    /// <summary>
    /// The tables a file pytest reads its options from holds them in, by the name <paramref name="claimed"/> the file is claimed by
    /// (in lower case), each by its keys - an INI file's by its section's name - as pytest's <c>config/findpaths.py</c>
    /// (<c>load_config_dict_from_file</c>) looks for them, by the file's name and extension: a pytest.toml's and a .pytest.toml's
    /// <c>[pytest]</c>, by their names alone; any other TOML file's - a pyproject.toml's, and one of another name a workflow's
    /// claims give the reader, which a run is handed by <c>-c</c> - <c>[tool.pytest.ini_options]</c> and the native
    /// <c>[tool.pytest]</c>, read the pyproject way, never <c>[pytest]</c>; an INI file's - a pytest.ini's, a .pytest.ini's, a
    /// tox.ini's - <c>[pytest]</c> alone, never <c>[tool:pytest]</c>; a .cfg file's - a setup.cfg's - <c>[tool:pytest]</c> alone;
    /// and none of a file of any other extension, of which pytest reads nothing.
    /// </summary>
    internal static string[][] PytestTables(string claimed) => claimed switch
    {
        "pytest.toml" or ".pytest.toml" => [["pytest"]],
        _ when claimed.EndsWith(".toml", StringComparison.Ordinal) => [["tool", "pytest", "ini_options"], ["tool", "pytest"]],
        _ when claimed.EndsWith(".cfg", StringComparison.Ordinal) => [["tool:pytest"]],
        _ when claimed.EndsWith(".ini", StringComparison.Ordinal) => [["pytest"]],
        _ => [],
    };

    /// <summary>
    /// The name of pytest's option a value set under the keys <paramref name="path"/> sets, where it stands in one of
    /// <paramref name="tables"/> (<see cref="PytestTables"/>) - an INI file's in lower case, as its reader gives it;
    /// <see langword="null"/> for any other.
    /// </summary>
    internal static string? PytestOption(IReadOnlyList<string> path, string[][] tables)
        => tables.Any(table => path.Count == table.Length + 1 && path.Take(table.Length).SequenceEqual(table, StringComparer.Ordinal)) ? path[^1] : null;

    /// <summary>
    /// Whether <paramref name="path"/> - a table or a section the file heads, or the keys of a value it sets - makes the file
    /// <paramref name="claimed"/> pytest's configuration, as pytest 9.2.0's <c>config/findpaths.py</c> takes one: one of
    /// <paramref name="tables"/> (<see cref="PytestTables"/>) - even where it holds nothing - or anything below one; but a
    /// pyproject.toml's bare <c>[tool.pytest]</c>, which pytest takes only where something is set in it.
    /// </summary>
    internal static bool PytestHolds(IReadOnlyList<string> path, string claimed, string[][] tables)
        => !(claimed == "pyproject.toml" && path is ["tool", "pytest"])
            && tables.Any(table => path.Count >= table.Length && path.Take(table.Length).SequenceEqual(table, StringComparer.Ordinal));

    /// <summary>
    /// The files pytest takes its configuration from, in the order it takes the first of one directory (<see cref="ExtractSettings.Rank"/>):
    /// each of them where it is pytest's - a pytest.toml and a pytest.ini even where it sets nothing.
    /// </summary>
    internal static IReadOnlyList<string> Ranked { get; } = ["pytest.toml", ".pytest.toml", "pytest.ini", ".pytest.ini", "pyproject.toml", "tox.ini", "setup.cfg"];

    /// <summary>Where the file claimed by <paramref name="claimed"/> (in lower case) ranks among those; after them all where it is of another name, which pytest takes only where it is handed it.</summary>
    internal static int RankOf(string claimed) => Ranked.TakeWhile(name => name != claimed).Count();

    /// <summary>
    /// The naming the file at <paramref name="path"/> has pytest collect by, as a run that takes it reads it: its python_files, its
    /// python_classes and its python_functions, each pytest's own where it sets none (<see cref="PytestNaming"/>). <see langword="null"/>
    /// where pytest reads no file of its extension, one cannot be read, or a pattern is one the reader cannot match.
    /// </summary>
    /// <param name="path">The file's path, whose name says how pytest reads it.</param>
    /// <param name="lines">Its lines.</param>
    /// <param name="holds">Whether it is pytest's configuration where it is found and not handed: by its name alone, or by a table of pytest's it holds.</param>
    internal static IReadOnlyList<IReadOnlyList<string>>? NamingOf(string path, IReadOnlyList<string> lines, out bool holds)
    {
        var claimed = CodeGraphIds.FileName(path).ToLowerInvariant();
        var tables = PytestTables(claimed);
        var written = new List<IReadOnlyList<string>>();

        _ = IniForm(claimed) ? Ini(lines, written) : Toml(lines, tables.Select(table => table.Length + 1).DefaultIfEmpty(0).Max(), [], written);
        holds = RankOf(claimed) < RankOf("pyproject.toml") || written.Exists(key => PytestHolds(key, claimed, tables));

        if (tables.Length == 0)
        {
            return null;
        }

        var naming = new List<IReadOnlyList<string>>();

        foreach (var (option, own) in PytestNaming.Settings.Zip(PytestNaming.Defaults))
        {
            var words = PytestArgs(path, lines, option, out var set);

            if (words is null || (option == PytestNaming.Files && words.Exists(PytestNaming.Unmatchable)))
            {
                return null;
            }

            naming.Add(set ? words : own);
        }

        return naming;
    }

    /// <summary>
    /// The words of an option of pytest's of the args kind - its <c>addopts</c>, its <c>testpaths</c>, its <c>pythonpath</c>,
    /// its naming's - as pytest reads them by <paramref name="entry"/>: an element of an array as written, and one string each
    /// word it writes (<see cref="ShellWords"/>); <see langword="null"/> where a quote never closes, which pytest refuses. The
    /// one reading of them.
    /// </summary>
    internal static List<string>? ArgsWords(Entry entry) => entry.Element ? [entry.Value] : ShellWords(entry.Value);

    /// <summary>
    /// The words of the option <paramref name="option"/> - its <c>addopts</c>, its <c>testpaths</c> or its <c>norecursedirs</c> -
    /// pytest's configuration in the file <paramref name="path"/> sets, whose lines are <paramref name="lines"/>, in the order it
    /// sets them: read as the graph's reading of the file reads its options, in the tables pytest reads by the file's name
    /// (<see cref="PytestTables"/>) - those of a file of any name a run is handed by <c>-c</c> among them - each element of an
    /// array as written, and each word a string writes (<see cref="ArgsWords"/>); none where it sets none, which
    /// <paramref name="set"/> tells from a value of no word - an empty string or an empty array - that it sets all the same.
    /// <see langword="null"/> where a value of the file never closes, or a quote of the option's, which pytest refuses: what it
    /// sets is then not read.
    /// </summary>
    /// <param name="path">The file's path, whose name says how pytest reads it.</param>
    /// <param name="lines">Its lines.</param>
    /// <param name="option">The option, as pytest names it.</param>
    /// <param name="set">Whether the file sets the option, whatever it sets it to.</param>
    internal static List<string>? PytestArgs(string path, IReadOnlyList<string> lines, string option, out bool set)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(option);

        var claimed = CodeGraphIds.FileName(path).ToLowerInvariant();
        var tables = PytestTables(claimed);
        var unclosed = new List<ExtractDynamic>();
        var assigned = new List<IReadOnlyList<string>>();
        var words = new List<string>();
        set = false;

        // An option stands under its table's keys and its own name: no value under more is one.
        var most = tables.Select(table => table.Length + 1).DefaultIfEmpty(0).Max();

        foreach (var entry in IniForm(claimed) ? Ini(lines, assigned) : Toml(lines, most, unclosed, assigned))
        {
            if (PytestOption(entry.Path, tables) != option)
            {
                continue;
            }

            set = true;

            if (ArgsWords(entry) is not { } written)
            {
                return null;
            }

            words.AddRange(written);
        }

        // An array that holds no string sets its option all the same, as the keys the file assigns say.
        set |= assigned.Any(keys => PytestOption(keys, tables) == option);
        return unclosed.Count > 0 ? null : words;
    }

    /// <summary>
    /// The words <paramref name="value"/> writes, as pytest reads a string of paths and of options - Python's <c>shlex.split</c>, which
    /// it splits <c>addopts</c> and <c>PYTEST_ADDOPTS</c> by too: parted by blanks and
    /// line breaks; a run quoted in single or double quotes part of one word, without its quotes, a blank in it its own; a backslash
    /// outside quotes taking the character after it as written, and in double quotes a quote or a backslash after it; no <c>#</c> a
    /// comment. <see langword="null"/> where a quote never closes or a backslash ends the value, which <c>shlex</c> refuses.
    /// </summary>
    internal static List<string>? ShellWords(string value)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var begun = false;
        var quote = '\0';

        for (var at = 0; at < value.Length; at++)
        {
            var c = value[at];

            if (quote == '\'')
            {
                if (c == '\'')
                {
                    quote = '\0';
                }
                else
                {
                    word.Append(c);
                }

                continue;
            }

            if (quote == '"')
            {
                if (c == '"')
                {
                    quote = '\0';
                }
                else if (c == '\\' && at + 1 < value.Length && value[at + 1] is '"' or '\\')
                {
                    word.Append(value[++at]);
                }
                else
                {
                    word.Append(c);
                }

                continue;
            }

            if (c is ' ' or '\t' or '\r' or '\n')
            {
                if (begun)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    begun = false;
                }

                continue;
            }

            begun = true;

            if (c is '\'' or '"')
            {
                quote = c;
            }
            else if (c == '\\')
            {
                if (++at >= value.Length)
                {
                    return null;
                }

                word.Append(value[at]);
            }
            else
            {
                word.Append(c);
            }
        }

        if (quote != '\0')
        {
            return null;
        }

        if (begun)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    // ---- TOML ----

    /// <summary>
    /// Each string a TOML file sets, by the keys it stands under - its table's, then its own, then an inline table's; an array's
    /// elements each under the array's keys - in the order the file writes them: none under more keys than <paramref name="most"/>,
    /// the most any value its reader reads stands under (<see cref="Under"/>). A value whose bracket or string never closes is
    /// marked on <paramref name="dynamic"/>. The keys of each table it heads and of each value it sets that closes - a string or
    /// not, an empty array among them - are added to <paramref name="written"/>, in that order too.
    /// </summary>
    internal static List<Entry> Toml(IReadOnlyList<string> lines, int most, List<ExtractDynamic> dynamic, List<IReadOnlyList<string>> written)
    {
        var entries = new List<Entry>();
        IReadOnlyList<string>? table = [];

        for (var line = 0; line < lines.Count;)
        {
            var text = lines[line];
            var at = Blank(text, 0);

            if (at >= text.Length || text[at] == '#')
            {
                line++;
                continue;
            }

            if (text[at] == '[')
            {
                // [table] and [[array of tables]]: the keys every key after it stands under.
                var array = at + 1 < text.Length && text[at + 1] == '[';
                table = Under([], Key(text, at + (array ? 2 : 1), ']', out _) ?? [], most);

                if (table is not null)
                {
                    written.Add(table);
                }

                line++;
                continue;
            }

            if (Key(text, at, '=', out var equal) is not { } key)
            {
                line++;
                continue;
            }

            // A value that never closes is none the file sets whole, and says nothing of what its keys hold.
            var marks = dynamic.Count;
            line = Value(lines, line, equal + 1, Under(table, key, most), most, entries, dynamic);

            if (dynamic.Count == marks && Under(table, key, most) is { } assigned)
            {
                written.Add(assigned);
            }
        }

        return entries;
    }

    /// <summary>
    /// The keys <paramref name="key"/>, written under <paramref name="path"/>, is in all; <see langword="null"/> where they are
    /// more than <paramref name="most"/>, the most any value its reader reads stands under, so nothing under them is either,
    /// and they are never copied into each key below them.
    /// </summary>
    private static IReadOnlyList<string>? Under(IReadOnlyList<string>? path, IReadOnlyList<string> key, int most)
        => path is not null && path.Count + key.Count <= most ? [.. path, .. key] : null;

    /// <summary>
    /// The keys written from <paramref name="at"/> in <paramref name="text"/> to <paramref name="end"/> - bare, or quoted as a basic or
    /// a literal string, joined by dots - and where <paramref name="end"/> stands; none where the keys are not so written.
    /// </summary>
    private static List<string>? Key(string text, int at, char end, out int past)
    {
        var keys = new List<string>();
        past = -1;

        for (at = Blank(text, at); at < text.Length;)
        {
            string key;

            if (text[at] is '"' or '\'')
            {
                if (Quoted(text, at, out var closed) is not { } quoted)
                {
                    return null;
                }

                key = quoted;
                at = closed;
            }
            else
            {
                var start = at;

                while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is '_' or '-'))
                {
                    at++;
                }

                if (at == start)
                {
                    return null;
                }

                key = text[start..at];
            }

            keys.Add(key);
            at = Blank(text, at);

            if (at < text.Length && text[at] == end)
            {
                past = at;
                return keys;
            }

            if (at >= text.Length || text[at] != '.')
            {
                return null;
            }

            at = Blank(text, at + 1);
        }

        return null;
    }

    /// <summary>One array or inline table a TOML value is inside: the keys of what it holds (<see cref="Under"/>), whether it is a table, and - for a table - the key of the value being read and whether a key is awaited.</summary>
    private sealed class Nest(IReadOnlyList<string>? path, bool table)
    {
        public IReadOnlyList<string>? Path { get; } = path;

        public bool Table { get; } = table;

        public IReadOnlyList<string> Key { get; set; } = [];

        public bool Awaits { get; set; } = table;
    }

    /// <summary>
    /// Reads the value that begins at <paramref name="at"/> on <paramref name="line"/>, set under <paramref name="path"/>
    /// (<see cref="Under"/>, none under more keys than <paramref name="most"/>): each string it holds added to
    /// <paramref name="entries"/> where it has keys that may be read, its arrays and inline tables on a stack of their own; answers
    /// the line after the value.
    /// </summary>
    private static int Value(IReadOnlyList<string> lines, int line, int at, IReadOnlyList<string>? path, int most, List<Entry> entries, List<ExtractDynamic> dynamic)
    {
        void Add(IReadOnlyList<string>? keys, string value, int written, bool element)
        {
            if (keys is not null)
            {
                entries.Add(new Entry(keys, value, written, element));
            }
        }

        var nests = new Stack<Nest>();
        var begins = line;

        while (line < lines.Count)
        {
            var text = lines[line];
            at = Blank(text, at);

            // A line's end, or a comment: the value goes on past it only inside an array or a table.
            if (at >= text.Length || text[at] == '#')
            {
                if (nests.Count == 0)
                {
                    return line + 1;
                }

                line++;
                at = 0;
                continue;
            }

            var top = nests.Count > 0 ? nests.Peek() : null;
            var c = text[at];

            if (top is { Table: true, Awaits: true } && c != '}')
            {
                if (c == ',')
                {
                    at++;
                    continue;
                }

                if (Key(text, at, '=', out var equal) is not { } key)
                {
                    // No key where one is awaited: what stands here is passed over to the table's end.
                    at = text.Length;
                    continue;
                }

                top.Key = key;
                top.Awaits = false;
                at = equal + 1;
                continue;
            }

            var here = top is null ? path : top.Table ? Under(top.Path, top.Key, most) : top.Path;
            var done = false;

            switch (c)
            {
                case '[':
                    nests.Push(new Nest(here, table: false));
                    at++;
                    break;

                case '{':
                    nests.Push(new Nest(here, table: true));
                    at++;
                    break;

                case ']' or '}':
                    if (nests.Count > 0)
                    {
                        nests.Pop();
                    }

                    at++;
                    done = nests.Count == 0;
                    break;

                case ',':
                    if (top is { Table: true })
                    {
                        top.Awaits = true;
                    }

                    at++;
                    break;

                case '"' or '\'':
                    if (at + 2 < text.Length && text[at + 1] == c && text[at + 2] == c)
                    {
                        // A multi-line string: read to its close however many lines it takes, its value a string as a one-line string's is.
                        var (closes, past, written) = Multiline(lines, line, at + 3, c);

                        if (written is null)
                        {
                            // What follows it is read as it - pytest's options among it, whose modules may be any file of the project.
                            dynamic.Add(new ExtractDynamic(begins + 1, "a string that never closes: the rest of the file is read as it", Unclosed) { Unread = true });
                            return lines.Count;
                        }

                        Add(here, written, line + 1, top is { Table: false });
                        (line, at) = (closes, past);
                        done = nests.Count == 0;
                        break;
                    }

                    if (Quoted(text, at, out var closed) is { } value)
                    {
                        Add(here, value, line + 1, top is { Table: false });
                        at = closed;
                    }
                    else
                    {
                        // A one-line string that never closes on its line, which TOML refuses: the rest of its line read as it.
                        dynamic.Add(new ExtractDynamic(line + 1, "a string that never closes on its line: the rest of the line is read as it", UnclosedOnItsLine) { Unread = true });
                        at = text.Length;
                    }

                    done = nests.Count == 0;
                    break;

                default:
                    // A number, a boolean, a date: no string, and so no root.
                    while (at < text.Length && text[at] is not (',' or ']' or '}' or '#') && !char.IsWhiteSpace(text[at]))
                    {
                        at++;
                    }

                    done = nests.Count == 0;
                    break;
            }

            if (done)
            {
                return line + 1;
            }
        }

        if (nests.Count > 0)
        {
            // What follows it is read as its value - pytest's options among it, whose modules may be any file of the project.
            dynamic.Add(new ExtractDynamic(begins + 1, "a bracket that never closes: the rest of the file is read as its value", Unclosed) { Unread = true });
        }

        return lines.Count;
    }

    /// <summary>
    /// The multi-line string whose quote is <paramref name="quote"/> and whose text begins at <paramref name="at"/> on
    /// <paramref name="line"/>, as TOML reads it: a line break right after its opener none of its value; one or two quotes anywhere in
    /// it its own, the closer the last three of a run of them; a basic one's escapes decoded (<see cref="Escape"/>), and a backslash
    /// that ends a line's text taking every blank and line break after it to the next character; a literal one's text as written.
    /// Answers the line its closer stands on and the place past it, with its value; past the last line, with none, where it never
    /// closes.
    /// </summary>
    private static (int Line, int At, string? Value) Multiline(IReadOnlyList<string> lines, int line, int at, char quote)
    {
        var value = new StringBuilder();
        var first = line;

        // Whether the line break before the line being read is none of the value: the one right after the opener, and those a
        // backslash that ends a line's text takes.
        var opened = at >= lines[line].Length;
        var trimming = false;

        for (; line < lines.Count; line++, at = 0)
        {
            var text = lines[line];

            if (line > first)
            {
                if (!opened && !trimming)
                {
                    value.Append('\n');
                }

                opened = false;
            }

            for (; at < text.Length; at++)
            {
                var c = text[at];

                if (trimming && c is ' ' or '\t')
                {
                    continue;
                }

                trimming = false;

                if (c == quote)
                {
                    var run = 1;

                    while (at + run < text.Length && text[at + run] == quote)
                    {
                        run++;
                    }

                    if (run >= 3)
                    {
                        value.Append(quote, run - 3);
                        return (line, at + run, value.ToString());
                    }

                    value.Append(quote, run);
                    at += run - 1;
                    continue;
                }

                if (quote == '"' && c == '\\')
                {
                    if (Blank(text, at + 1) >= text.Length)
                    {
                        trimming = true;
                        break;
                    }

                    at = Escape(text, at, value);
                    continue;
                }

                value.Append(c);
            }
        }

        return (lines.Count, 0, null);
    }

    /// <summary>
    /// The one-line string that begins with its quote at <paramref name="at"/> in <paramref name="text"/>, as TOML reads it - a basic
    /// one's escapes decoded, a literal one's text as written - and where it ends; none where it never closes on its line.
    /// </summary>
    private static string? Quoted(string text, int at, out int past)
    {
        var quote = text[at];
        var value = new StringBuilder();
        past = -1;

        for (var index = at + 1; index < text.Length; index++)
        {
            var c = text[index];

            if (c == quote)
            {
                past = index + 1;
                return value.ToString();
            }

            if (quote == '"' && c == '\\' && index + 1 < text.Length)
            {
                index = Escape(text, index, value);
                continue;
            }

            value.Append(c);
        }

        return null;
    }

    /// <summary>
    /// Decodes the escape whose backslash is at <paramref name="at"/> in <paramref name="text"/> onto <paramref name="value"/>, as a basic
    /// string's is - one of TOML's short escapes, a code point of two, four or eight hexadecimal digits, and any other character as
    /// itself; answers the place of the last character it took.
    /// </summary>
    private static int Escape(string text, int at, StringBuilder value)
    {
        if (at + 1 >= text.Length)
        {
            value.Append('\\');
            return at;
        }

        var escaped = text[++at];
        var digits = escaped switch { 'x' => 2, 'u' => 4, 'U' => 8, _ => 0 };

        if (digits > 0 && Hex(text, at + 1, digits) is { } code)
        {
            value.Append(char.ConvertFromUtf32(code));
            return at + digits;
        }

        value.Append(escaped switch { 'b' => '\b', 't' => '\t', 'n' => '\n', 'f' => '\f', 'r' => '\r', 'e' => '\u001b', _ => escaped });
        return at;
    }

    /// <summary>The code point the <paramref name="count"/> hexadecimal digits at <paramref name="at"/> write; none where they are not so many digits, or no code point.</summary>
    private static int? Hex(string text, int at, int count)
        => at + count <= text.Length && int.TryParse(text.AsSpan(at, count), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) && code is >= 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF)
            ? code
            : null;

    /// <summary>The first place at or past <paramref name="at"/> in <paramref name="text"/> that holds no blank.</summary>
    private static int Blank(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t')
        {
            at++;
        }

        return at;
    }

    // ---- setup.cfg ----

    /// <summary>
    /// Each option a setup.cfg sets, by its section and its name - the name in lower case and its dashes underscores, as setuptools
    /// reads it - with its value whole, and the line it is written on, as Python's configparser reads one: a line whose text begins
    /// with <c>#</c> or <c>;</c> a comment, and a blank one, neither ending a value; a line indented deeper than the one before it that
    /// continued none continuing its option; a section's header, a line whose text begins with <c>[</c>, its name the text from there
    /// to its last <c>]</c> as written, added to <paramref name="written"/> whether or not it holds an option; an option's name and
    /// its value parted by its first <c>=</c> or <c>:</c>.
    /// </summary>
    internal static List<Entry> Ini(IReadOnlyList<string> lines, List<IReadOnlyList<string>> written)
    {
        var entries = new List<Entry>();
        var section = string.Empty;
        string? option = null;
        var value = new StringBuilder();
        var at = 0;

        // How deep the last line that continued no option is indented: a line deeper continues the option it set.
        var indent = 0;

        void Flush()
        {
            if (option is not null)
            {
                entries.Add(new Entry([section, option.ToLowerInvariant().Replace('-', '_')], value.ToString(), at, Option: option));
            }

            option = null;
            value.Clear();
        }

        for (var line = 0; line < lines.Count; line++)
        {
            var text = lines[line];
            var trimmed = text.Trim();

            if (trimmed.Length == 0 || trimmed[0] is '#' or ';')
            {
                continue;
            }

            var level = text.Length - text.TrimStart().Length;

            if (option is not null && level > indent)
            {
                value.Append('\n').Append(trimmed);
                continue;
            }

            Flush();
            indent = level;

            if (trimmed[0] == '[' && trimmed.LastIndexOf(']') is var close and > 1)
            {
                section = trimmed[1..close];
                written.Add([section]);
                continue;
            }

            var separator = trimmed.IndexOfAny(['=', ':']);

            if (separator <= 0)
            {
                continue;
            }

            option = trimmed[..separator].Trim();
            value.Append(trimmed[(separator + 1)..].Trim());
            at = line + 1;
        }

        Flush();
        return entries;
    }
}
