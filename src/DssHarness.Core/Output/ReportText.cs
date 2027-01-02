using System.Globalization;
using System.Text;

namespace DssHarness.Core.Output;

/// <summary>How a message names things in a line of text: one spelling for each, whichever command writes it.</summary>
public static class ReportText
{
    /// <summary>The letters that, before a final <c>y</c>, leave a noun whole in its plural: <c>key(s)</c>.</summary>
    private const string Vowels = "aeiou";

    /// <summary>The endings, each a hiss, that a plural adds <c>es</c> to: <c>process(es)</c>.</summary>
    private static readonly string[] Hisses = ["s", "x", "z", "ch", "sh"];

    /// <summary>
    /// <paramref name="words"/> - another's, git's, the file system's, .NET's, a program's, or the harness's own an inner
    /// failure carries - ended as the sentence a message ends with: with exactly one full stop, whatever stops and blanks they
    /// end with taken off first, so words that end with one and words that end with none end a message alike. The one owner
    /// of how a message that ends with another's words ends; every such message ends through it.
    /// </summary>
    /// <param name="words">The words the message ends with.</param>
    public static string Sentence(string words)
    {
        ArgumentNullException.ThrowIfNull(words);

        return $"{words.TrimEnd().TrimEnd('.')}.";
    }

    /// <summary>
    /// <paramref name="words"/> as they stand where a message goes on after them within its sentence - before a semicolon, a
    /// comma, a bracket's end: without the full stop and the blanks they end with, so none is said as <c>.;</c>; an ellipsis
    /// says they were cut short, and stays. What follows a whole sentence as a sentence of its own stands behind
    /// <see cref="Sentence"/> instead.
    /// </summary>
    /// <param name="words">The words the message goes on after; none where it is null.</param>
    public static string Clause(string? words)
    {
        var said = words?.TrimEnd() ?? string.Empty;
        return said.EndsWith('.') && !said.EndsWith("..", StringComparison.Ordinal) ? said[..^1] : said;
    }

    /// <summary>
    /// Clauses, any of which may be another's words, said one after another behind a semicolon: <c>a; b; c</c>, each but the
    /// last as a message goes on after it (<see cref="Clause"/>) and the last as it came; one alone as it is, and none as
    /// nothing. The one owner of joining words this tool did not write itself, so no full stop ever stands before the semicolon.
    /// </summary>
    /// <param name="clauses">The clauses, in the order they are said.</param>
    public static string Apart(params IEnumerable<string?> clauses)
    {
        ArgumentNullException.ThrowIfNull(clauses);
        return Between("; ", clauses);
    }

    /// <summary>A time limit as a message says it: whole minutes as such (<c>5 minutes</c>), anything else in seconds (<c>90 s</c>).</summary>
    /// <param name="limit">The limit.</param>
    public static string Limit(TimeSpan limit)
        => limit.TotalMinutes >= 1 && limit.TotalMinutes == Math.Floor(limit.TotalMinutes)
            ? $"{limit.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minute{(limit.TotalMinutes == 1 ? string.Empty : "s")}"
            : $"{limit.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture)} s";

    /// <summary>
    /// What failed for each of <paramref name="failed"/>, said in one line however many there are - a full disk would
    /// otherwise say it once for every item a command meets: one as <paramref name="one"/> says it, given the item and why;
    /// more as <paramref name="many"/> does, given how many (<see cref="Counted"/> of <paramref name="noun"/>), every one of
    /// them (<see cref="Names.All"/>) - the line is the one place the list is kept - and why: the first reason, and how
    /// many other reasons there were where they differ.
    /// </summary>
    /// <param name="failed">Each item that failed, with why, in the order they are named.</param>
    /// <param name="noun">What an item is, as one of them is called, to count them by.</param>
    /// <param name="one">The line for one item, given it and why.</param>
    /// <param name="many">The line for more, given how many, the items named, and why.</param>
    /// <returns>No line where nothing failed, and one otherwise.</returns>
    public static IReadOnlyList<string> FailedInOneLine(
        IReadOnlyList<(string Item, string Why)> failed,
        string noun,
        Func<string, string, string> one,
        Func<string, string, string, string> many)
        => FailedInOneLine(failed, noun, one, many, Names.All);

    /// <summary>
    /// What failed for each of <paramref name="failed"/>, said in one line as the other overload says it, naming as many of
    /// the items as fit the line and saying the rest are in <paramref name="whole"/> (<see cref="Names.Line"/>): never a
    /// few of them and a count, where the whole list is kept elsewhere for the line to point at.
    /// </summary>
    /// <param name="failed">Each item that failed, with why, in the order they are named.</param>
    /// <param name="noun">What an item is, as one of them is called, to count them by.</param>
    /// <param name="one">The line for one item, given it and why.</param>
    /// <param name="many">The line for more, given how many, the items named, and why.</param>
    /// <param name="whole">Where every item is kept, as the line says it after <c>all in</c>: a record's path, a <c>--json</c> member.</param>
    /// <returns>No line where nothing failed, and one otherwise.</returns>
    public static IReadOnlyList<string> FailedInOneLine(
        IReadOnlyList<(string Item, string Why)> failed,
        string noun,
        Func<string, string, string> one,
        Func<string, string, string, string> many,
        string whole)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(whole);

        return FailedInOneLine(failed, noun, one, many, items => Names.Line(items, whole));
    }

    /// <summary>The one line of what failed, its items named by <paramref name="named"/>.</summary>
    private static IReadOnlyList<string> FailedInOneLine(
        IReadOnlyList<(string Item, string Why)> failed,
        string noun,
        Func<string, string, string> one,
        Func<string, string, string, string> many,
        Func<IReadOnlyList<string>, string> named)
    {
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(many);

        if (failed.Count == 0)
        {
            return [];
        }

        if (failed.Count == 1)
        {
            return [one(failed[0].Item, failed[0].Why)];
        }

        var others = failed.Select(item => item.Why).Distinct(StringComparer.Ordinal).Count() - 1;
        var why = others == 0 ? failed[0].Why : Clauses([failed[0].Why, Counted(others, "other reason")]);

        return [many(Counted(failed.Count, noun), named([.. failed.Select(item => item.Item)]), why)];
    }

    /// <summary>
    /// A list as a message says one: its items comma-separated, the last apart, <paramref name="last"/> before it -
    /// <c>a, b and c</c>, <c>'x' or 'y'</c>; one item alone as it is, and none as nothing. The one owner of how the tool says
    /// a list with a word before its last item; every message, help text and refusal that says one says it through this - a
    /// fixed last item ("the rest", "a reason step", "where a record does not say") among its items, a list an item says
    /// itself through this too - but where its items are clauses (<see cref="Clauses(IEnumerable{string}, string)"/>) and where they are the members of a
    /// type union a schema spells (<see cref="Union"/>), and where an item says its own list with commas, which its commas
    /// would run together, each such site saying why it joins otherwise. A list said with commas alone, as a set is named
    /// after "one of" or "known:", ends with no word and is not one of these.
    /// </summary>
    /// <param name="items">The items, in the order they are said.</param>
    /// <param name="last">The word before the last: <c>and</c>, <c>or</c>.</param>
    public static string Listed(IEnumerable<string> items, string last)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentException.ThrowIfNullOrWhiteSpace(last);

        var list = items.ToArray();

        return list.Length switch
        {
            0 => string.Empty,
            1 => list[0],
            _ => $"{string.Join(", ", list[..^1])} {last} {list[^1]}",
        };
    }

    /// <summary>
    /// Clauses of one sentence as a message says them one after another: each after the first behind a comma and
    /// <paramref name="word"/> - <c>a, and b, and c</c>, <c>a, or b</c>; one alone as it is, and none as nothing. The one owner
    /// of joining clauses, each of which may hold its own commas and lists, so none runs into the next as a list's items
    /// would (<see cref="Listed"/>).
    /// </summary>
    /// <param name="clauses">The clauses, in the order they are said.</param>
    /// <param name="word">The word before each clause after the first: <c>and</c>, <c>or</c>.</param>
    public static string Clauses(IEnumerable<string> clauses, string word)
    {
        ArgumentNullException.ThrowIfNull(clauses);
        ArgumentException.ThrowIfNullOrWhiteSpace(word);
        return string.Join($", {word} ", clauses);
    }

    /// <summary>
    /// Clauses one after another where a clause may hold clauses of its own - joined with a comma and a word
    /// (<see cref="Clauses(IEnumerable{string}, string)"/>), or a semicolon - so each after the first stands behind a
    /// semicolon and <c>and</c>: <c>a; and b; and c</c>; one alone as it is, and none as nothing. The other form this owner
    /// joins clauses in, its separator its own (<see cref="ClausesApart"/>): every message that says clauses so says them
    /// through this, or a clause after its words through <see cref="ClauseAfter"/>, never spelling the separator itself.
    /// </summary>
    /// <param name="clauses">The clauses, in the order they are said.</param>
    public static string Clauses(IEnumerable<string> clauses)
    {
        ArgumentNullException.ThrowIfNull(clauses);
        return Between(ClausesApart, clauses);
    }

    /// <summary>The clauses with <paramref name="apart"/> between them, each but the last without the stop it ends with (<see cref="Clause"/>).</summary>
    private static string Between(string apart, IEnumerable<string?> clauses)
    {
        var said = clauses.ToList();
        return string.Join(apart, said.Select((clause, at) => at < said.Count - 1 ? Clause(clause) : clause));
    }

    /// <summary>
    /// <paramref name="sentence"/> with <paramref name="clause"/> after it, as clauses that may hold clauses of their own
    /// stand one after another (<see cref="Clauses(IEnumerable{string})"/>): <c>a; and b</c>; the sentence alone where
    /// there is no clause - what a step's words gain where a lock it took could not be let go, what a plan's words gain
    /// where workers stand beyond a limit.
    /// </summary>
    /// <param name="sentence">The words said first.</param>
    /// <param name="clause">The clause said after them; null where there is none.</param>
    public static string ClauseAfter(string sentence, string? clause)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        return clause is null ? sentence : Clauses([sentence, clause]);
    }

    /// <summary>What stands between clauses that may hold clauses of their own (<see cref="Clauses(IEnumerable{string})"/>).</summary>
    private const string ClausesApart = "; and ";

    /// <summary>
    /// A type union as a schema spells one and a message says it: its members joined by or - <c>string or integer or null</c>
    /// - each member a type that may be a union itself, never a list said in words (<see cref="Listed"/>), whose commas would
    /// run a nested union into the outer one. The one owner of how a type union is said, every refusal and answer that says a
    /// schema's type saying it through this.
    /// </summary>
    /// <param name="members">The union's members, in the order the schema gives them.</param>
    public static string Union(IEnumerable<string> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        return string.Join(" or ", members);
    }

    /// <summary>
    /// The word a message says of every one of <paramref name="count"/> things together: <c>both</c> of two, <c>all</c> of
    /// more - <c>'a' and 'b' both build in</c>, <c>providers 1, 2 and 3 are all named</c>. The one owner of a count's word, with
    /// <see cref="None"/>, <see cref="NoneOf"/>, <see cref="AnyOf"/> and <see cref="Times"/>, so no message says both of three
    /// or 2 times: every message that says a count's word says it through these. A count that may be below one - a key's
    /// value as a definition holds it, a stored count no printing or call made - has no word, and is said as the number it
    /// is where it stands, which says why.
    /// </summary>
    /// <param name="count">How many there are, two or more.</param>
    public static string All(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 2);
        return count == 2 ? "both" : "all";
    }

    /// <summary>
    /// The word a message says of not one of <paramref name="count"/> things: <c>neither</c> of two, <c>no</c> of more -
    /// <c>so neither result would describe its own leg</c>, <c>so no result would</c> (<see cref="All"/>).
    /// </summary>
    /// <param name="count">How many there are, two or more.</param>
    public static string None(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 2);
        return count == 2 ? "neither" : "no";
    }

    /// <summary>
    /// The word a message says in place of not one of <paramref name="count"/> things named before it: <c>neither</c> of two,
    /// <c>none</c> of more - <c>neither of which a sweep applies</c>, <c>so none is blamed alone</c> (<see cref="None"/>, which
    /// says the word before a noun).
    /// </summary>
    /// <param name="count">How many there are, two or more.</param>
    public static string NoneOf(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 2);
        return count == 2 ? "neither" : "none";
    }

    /// <summary>
    /// The words a message says in place of whichever one of <paramref name="count"/> things named before it: <c>either</c> of
    /// two, <c>any one of them</c> of more - <c>taking out either made it pass</c> (<see cref="NoneOf"/>).
    /// </summary>
    /// <param name="count">How many there are, two or more.</param>
    public static string AnyOf(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 2);
        return count == 2 ? "either" : "any one of them";
    }

    /// <summary>
    /// How many times something is given, as a message says it: <c>once</c>, <c>twice</c>, then the number in digits, the same
    /// under every culture - <c>3 times</c> (<see cref="All"/>).
    /// </summary>
    /// <param name="count">How many times, one or more.</param>
    public static string Times(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return count switch
        {
            1 => "once",
            2 => "twice",
            _ => $"{count.ToString(CultureInfo.InvariantCulture)} times",
        };
    }

    /// <summary>
    /// How many of something there are, as a message says it: the number in digits alone, the same under every
    /// culture, then what is counted with the letters that would make it plural in brackets, so one wording reads
    /// true of one and of many - <c>3 path(s)</c>, <c>2 copy(ies)</c>, <c>4 process(es)</c>.
    /// </summary>
    /// <param name="count">How many there are.</param>
    /// <param name="noun">What is counted, as one of them is called: <c>path</c>, <c>mutation worker</c>.</param>
    public static string Counted(long count, string noun)
    {
        ArgumentException.ThrowIfNullOrEmpty(noun);

        return $"{count.ToString(CultureInfo.InvariantCulture)} {noun}({PluralLetters(noun)})";
    }

    /// <summary>
    /// The letters a count puts in brackets after <paramref name="noun"/>: <c>ies</c> where it ends in a consonant
    /// and <c>y</c>, <c>es</c> where it ends in a hiss, and <c>s</c> otherwise.
    /// </summary>
    private static string PluralLetters(string noun)
    {
        if (noun.Length > 1 && noun[^1] == 'y' && char.IsLetter(noun[^2]) && !Vowels.Contains(char.ToLowerInvariant(noun[^2])))
        {
            return "ies";
        }

        return Hisses.Any(hiss => noun.EndsWith(hiss, StringComparison.Ordinal)) ? "es" : "s";
    }

    /// <summary>
    /// A commit as a message names one: abbreviated as git abbreviates it in the repository the operation works in
    /// (<see cref="CommitIds"/>), and whole where no repository is known. Only a line a person reads abbreviates it: a
    /// record or a <c>--json</c> document carries the whole id.
    /// </summary>
    /// <param name="commit">The commit's id.</param>
    public static string Commit(string commit)
    {
        ArgumentNullException.ThrowIfNull(commit);

        return CommitIds.Current?.Shown(commit) ?? commit;
    }

    /// <summary>
    /// Text as it can appear in a one-line message. A control character in a file name, such as
    /// a newline, would split the line or reach the terminal raw, so such text is quoted and escaped (<see cref="Quoted"/>).
    /// </summary>
    /// <param name="text">The text.</param>
    public static string Printable(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return text.Any(char.IsControl) ? Quoted(text) : text;
    }

    /// <summary>
    /// <paramref name="text"/> as code of a forge's Markdown, on one line and as it is whatever it holds: fenced by more back quotes than stand together in it, so none ends
    /// it, and nothing in it is a link, a mark-up or a name that is notified. The one owner of a name in text a forge shows.
    /// </summary>
    /// <param name="text">The text.</param>
    public static string AsCode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var shown = Printable(text);
        var (longest, run) = (0, 0);

        foreach (var each in shown)
        {
            run = each == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        var fence = new string('`', longest + 1);

        return longest == 0 ? $"{fence}{shown}{fence}" : $"{fence} {shown} {fence}";
    }

    /// <summary>
    /// Text of any number of lines as a terminal is given it, whoever wrote it - an agent, a file, a record: its lines and its
    /// tabs as they are, and every other control character as the escape <see cref="Quoted"/> writes it as (<c>\u001b</c>), so
    /// none moves the cursor, clears, colours or hides what stands beside it, or reaches the clipboard. Text that holds none is
    /// itself. The one owner of the rule for text shown as it reads, beside <see cref="Printable"/>, which keeps a name to one
    /// line: every line the tool writes of its own goes through it (<see cref="TextRunEvents"/>), and every answer in text that
    /// holds others' words. A <c>--json</c> document holds them as they were written, JSON's own escapes keeping them.
    /// </summary>
    /// <param name="text">The text.</param>
    public static string Visible(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        StringBuilder? shown = null;

        for (var at = 0; at < text.Length; at++)
        {
            var character = text[at];

            if (!char.IsControl(character) || character is '\n' or '\t' || (character == '\r' && at + 1 < text.Length && text[at + 1] == '\n'))
            {
                _ = shown?.Append(character);
                continue;
            }

            Escape(shown ??= new StringBuilder(text, 0, at, text.Length + 8), character);
        }

        return shown?.ToString() ?? text;
    }

    /// <summary>
    /// Text in double quotes on one line, whatever it holds: a newline, a carriage return and a tab written as
    /// <c>\n</c>, <c>\r</c> and <c>\t</c>, a quote and a backslash escaped, every other control character as
    /// <c>\uXXXX</c>, and everything else as it is - what <see cref="Printable"/> gives text that holds a control character,
    /// and what a name no plain spelling holds is written as wherever it is quoted. The one rule of the escapes with the
    /// double quote as its mark (QuotedBy), the only form ever written: a single-quoted one is read (<see cref="Unquoted"/>)
    /// and never written, so every answer, id and record keeps one form.
    /// </summary>
    /// <param name="text">The text.</param>
    public static string Quoted(string text) => QuotedBy(text, '"');

    /// <summary>
    /// The one rule of the quoted form (<see cref="Quoted"/>), with <paramref name="mark"/> as its quote mark: the text in
    /// that mark on one line, a newline, a carriage return and a tab written as <c>\n</c>, <c>\r</c> and <c>\t</c>, a
    /// backslash and the mark itself escaped, every other control character as <c>\uXXXX</c>, and everything else as it is
    /// - the other mark among it. A single-quoted form is only ever read (<see cref="Unquoted"/>): <see cref="Quoted"/>
    /// writes the double one alone.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="mark">The quote mark the form is written with.</param>
    private static string QuotedBy(string text, char mark)
    {
        ArgumentNullException.ThrowIfNull(text);

        var builder = new StringBuilder().Append(mark);

        foreach (var character in text)
        {
            if (character == mark)
            {
                builder.Append('\\').Append(mark);
                continue;
            }

            if (character == '\\')
            {
                builder.Append("\\\\");
            }
            else if (char.IsControl(character))
            {
                Escape(builder, character);
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.Append(mark).ToString();
    }

    /// <summary>A control character as its escape: <c>\n</c>, <c>\r</c>, <c>\t</c>, and every other as <c>\uXXXX</c>.</summary>
    private static void Escape(StringBuilder builder, char control)
        => _ = control switch
        {
            '\n' => builder.Append("\\n"),
            '\r' => builder.Append("\\r"),
            '\t' => builder.Append("\\t"),
            _ => builder.Append("\\u").Append(((int)control).ToString("x4", CultureInfo.InvariantCulture)),
        };

    /// <summary>
    /// The text <paramref name="quoted"/> is the quoted form of, in either quote mark - a double-quoted text as Quoted writes
    /// it, or a single-quoted one as the same rule writes it with ' as its mark (QuotedBy): its escapes read back - \n, \r,
    /// \t, \\, \uXXXX and the backslash before its own mark - and null where it is no form that rule writes with its mark: no
    /// mark or two different marks around it, its own mark unescaped inside it, an escape the rule never writes (\" inside
    /// single quotes among them), or a \u of a character the rule writes as it is. Read once, in time linear in it; the one
    /// reader of the escapes.
    /// </summary>
    /// <param name="quoted">The text as a quoted form writes it.</param>
    public static string? Unquoted(string quoted)
    {
        ArgumentNullException.ThrowIfNull(quoted);

        if (quoted.Length < 2 || quoted[0] is not ('"' or '\'') || quoted[^1] != quoted[0])
        {
            return null;
        }

        var mark = quoted[0];
        var text = new StringBuilder(quoted.Length);

        for (var at = 1; at < quoted.Length - 1; at++)
        {
            if (quoted[at] == mark)
            {
                return null;
            }

            if (quoted[at] != '\\')
            {
                text.Append(quoted[at]);
                continue;
            }

            if (++at >= quoted.Length - 1)
            {
                return null;
            }

            if (quoted[at] == mark)
            {
                text.Append(mark);
                continue;
            }

            switch (quoted[at])
            {
                case 'n':
                    text.Append('\n');
                    break;
                case 'r':
                    text.Append('\r');
                    break;
                case 't':
                    text.Append('\t');
                    break;
                case '\\':
                    text.Append('\\');
                    break;
                case 'u' when at + 4 < quoted.Length - 1 && int.TryParse(quoted.AsSpan(at + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code):
                    text.Append((char)code);
                    at += 4;
                    break;
                default:
                    return null;
            }
        }

        var read = text.ToString();
        return string.Equals(QuotedBy(read, mark), quoted, StringComparison.Ordinal) ? read : null;
    }

    /// <summary>
    /// The text <paramref name="printed"/> is the printable form of (<see cref="Printable"/>): the text a quoted form
    /// stands for, where reading its escapes back (<see cref="Unquoted"/>) gives text whose printable form it is - and else
    /// <paramref name="printed"/> itself, so a name that only looks quoted, of no control character, is read as it is
    /// written, and a single-quoted text, which is never the form <see cref="Printable"/> writes, too.
    /// </summary>
    /// <param name="printed">The text as a line writes it.</param>
    public static string Unprinted(string printed)
    {
        ArgumentNullException.ThrowIfNull(printed);

        return Unquoted(printed) is { } read && string.Equals(Printable(read), printed, StringComparison.Ordinal) ? read : printed;
    }
}
