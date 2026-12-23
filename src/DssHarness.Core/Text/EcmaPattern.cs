using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DssHarness.Core.Text;

/// <summary>
/// An ECMA-262 regular expression - a schema's <c>pattern</c>, the expression pnpm's run is given between slashes - read as
/// ECMA-262 reads it and run by .NET's linear-time engine (<see cref="LinearRegex"/>), or refused where the two read it
/// apart: the one reading of such a pattern, so every reader of one reads it alike (<see cref="Read"/>).
/// </summary>
internal static class EcmaPattern
{
    /// <summary>
    /// ECMA-262's white space and line terminators, written as a class's members: tab, line feed, vertical tab,
    /// form feed, carriage return, every space separator, the byte order mark, and the line and paragraph
    /// separators.
    /// </summary>
    private const string Space = @"\t\n\v\f\r\p{Zs}\uFEFF\p{Zl}\p{Zp}";

    /// <summary>
    /// An ECMA-262 pattern as .NET runs it the way ECMA-262 reads it, or why it cannot be read - the one reading every reader
    /// of one shares: a schema's two checks (<c>JsonSchemaSubset</c>), so a pattern the subset check passes is one the
    /// document check runs, and the expression pnpm's run is given between slashes (<c>RunnerStart.PnpmSelected</c>), which
    /// pnpm 11.29.0 reads with no flags (its exec/commands/src/regexpCommand.ts' <c>new RegExp</c>), as this reading reads an
    /// identity escape and a number past the groups. ECMA-262's pattern is written in .NET's
    /// grammar and matched by .NET's linear-time engine (<see cref="LinearRegex"/>), in time linear in the text however the
    /// pattern nests, with no timeout: <c>\d</c> and <c>\w</c>, and their complements, are ASCII's, in a class or out;
    /// <c>\s</c> and <c>\S</c> ECMA-262's white space and its complement; the end anchor <c>$</c> the end of the text alone,
    /// where .NET would also take the place before a final line feed; <c>.</c> takes no line terminator, where .NET takes all
    /// but the line feed; a class closes at its first <c>]</c>, <c>[]</c> the empty class and <c>[^]</c> any character, and a
    /// <c>[</c> within it is a character, where .NET reads class subtraction; an identity escape - <c>\q</c> - is its
    /// character, as ECMA-262 reads one; a number escaped past the groups the pattern holds is the character its octal
    /// digits code, as ECMA-262's Annex B reads it, where .NET would read a group; and a <c>\c</c> before what no control
    /// escape takes is a backslash, as Annex B reads it, where .NET would read a control character (<see cref="Control"/>).
    /// </summary>
    /// <remarks>
    /// What .NET reads one way and ECMA-262 another, where no such writing gives ECMA-262's meaning, is refused: a pattern
    /// that means one thing here and another to whoever else reads the schema is one nobody can rely on. So are the groups
    /// ECMA-262 does not write - inline options, comments, atomic and conditional groups - since they change what <c>$</c>
    /// and <c>.</c> mean; .NET's own escapes - the anchors <c>\A</c>, <c>\Z</c>, <c>\z</c> and <c>\G</c> outside a class,
    /// and in a class or out the categories <c>\p{..}</c> and <c>\P{..}</c>, the bell <c>\a</c> and the escape character
    /// <c>\e</c> - which ECMA-262 reads as the letter escaped; a word boundary, <c>\b</c> or <c>\B</c> outside a class, which
    /// ECMA-262 draws between ASCII's word characters and the linear engine between Unicode's; .NET's spellings of a
    /// backreference beside ECMA-262's <c>\k&lt;name&gt;</c> - <c>\k'name'</c>, <c>\&lt;name&gt;</c>, <c>\'name'</c> and a
    /// group's number in angle brackets - which ECMA-262 reads as characters or refuses; and a group's name given twice,
    /// which .NET reads as one group and a provider refuses outright, so a schema the subset passes would be no schema to
    /// whoever is sent it. The escapes are refused rather than read as ECMA-262 reads them: nobody writes <c>\A</c> to mean
    /// the letter, and ECMA-262 read with its <c>u</c> flag, as a provider may read a schema's patterns, refuses each of
    /// them - or, for <c>\p{..}</c>, reads the category .NET does.
    /// <para>
    /// What the linear engine lacks - a backreference, a lookahead or a lookbehind - is refused as that engine says it,
    /// naming the pattern as the schema writes it: a pattern matched by backtracking could hold a check for as long as it
    /// liked, and one cut short by a timeout would answer nothing.
    /// </para>
    /// </remarks>
    /// <param name="pattern">The pattern as its writer writes it.</param>
    /// <param name="problem">Why it cannot be read; <see langword="null"/> where it can.</param>
    internal static Regex? Read(string pattern, out string? problem)
    {
        var read = new StringBuilder(pattern.Length);

        // Every capturing group the pattern holds, wherever it stands: a number escaped is a backreference only where the
        // pattern holds that many groups, and a reference can come before its group.
        var groups = GroupsIn(pattern);

        // Each group's name, once: .NET reads a name given twice as one group, which a provider refuses outright.
        var names = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < pattern.Length; index++)
        {
            switch (pattern[index])
            {
                case '\\':
                    if (EscapeNotEcma(pattern.AsSpan(index + 1), inClass: false) is { } dotnet)
                    {
                        problem = ReadApart(dotnet);
                        return null;
                    }

                    var escaped = index + 1 < pattern.Length ? pattern[index + 1] : '\0';

                    if (escaped is >= '1' and <= '9')
                    {
                        index = CopyNumbered(pattern, index, groups, read);
                        break;
                    }

                    if (Shorthand(escaped, inClass: false) is { } written)
                    {
                        read.Append(written);
                        index++;
                        break;
                    }

                    // A control escape is written by its code; a '\c' that is none is a backslash, its 'c' and what follows
                    // read on as the pattern's own (Control).
                    if (escaped == 'c')
                    {
                        var control = Control(pattern.AsSpan(index + 2), inClass: false);

                        read.Append(control ?? @"\\");
                        index += control is null ? 0 : 2;
                        break;
                    }

                    // Any other escape is copied whole, so the character it escapes is never read as an anchor or a dot.
                    read.Append(pattern, index, Math.Min(2, pattern.Length - index));
                    index++;
                    break;

                case '[':
                    index = CopyClass(pattern, index, read, out problem);

                    if (problem is not null)
                    {
                        return null;
                    }

                    break;

                case '(' when index + 1 < pattern.Length && pattern[index + 1] == '?':
                    if (GroupNotEcma(pattern.AsSpan(index + 2)) is { } group)
                    {
                        problem = $"'(?{group}' is not ECMA-262, the dialect a pattern is written in";
                        return null;
                    }

                    // A lookbehind is no group; anything else '(?<' opens that the check above takes is a named one.
                    if (pattern.AsSpan(index + 2) is ['<', not ('=' or '!'), ..])
                    {
                        var name = pattern[(index + 3)..pattern.IndexOf('>', index + 3)];

                        if (!names.Add(name))
                        {
                            problem = $"'(?<{name}>' names group '{name}' a second time, which a provider reading ECMA-262, the dialect a pattern is written in, refuses";
                            return null;
                        }
                    }

                    read.Append('(');
                    break;

                case '$':
                    read.Append(@"\z");
                    break;

                case '.':
                    read.Append(@"[^\n\r\p{Zl}\p{Zp}]");
                    break;

                default:
                    read.Append(pattern[index]);
                    break;
            }
        }

        if (LinearRegex.TryCompile(read.ToString(), RegexOptions.None, pattern, out var regex, out var refused))
        {
            problem = null;
            return regex;
        }

        // The linear engine's own sentence, which names the pattern as the schema writes it, said after the place's path.
        problem = char.ToLowerInvariant(refused[0]) + refused[1..].TrimEnd('.');
        return null;
    }

    /// <summary>
    /// How many capturing groups <paramref name="pattern"/> holds, as ECMA-262 counts them: every <c>(</c> that is neither
    /// escaped, in a class, nor followed by <c>?</c>, and every named group, <c>(?&lt;name&gt;</c>.
    /// </summary>
    private static int GroupsIn(string pattern)
    {
        var groups = 0;

        for (var index = 0; index < pattern.Length; index++)
        {
            switch (pattern[index])
            {
                case '\\':
                    index++;
                    break;

                case '[':
                    index = ClassEnd(pattern, index);
                    break;

                case '(' when index + 1 < pattern.Length && pattern[index + 1] == '?':
                    if (pattern.AsSpan(index + 2) is ['<', not ('=' or '!'), ..])
                    {
                        groups++;
                    }

                    break;

                case '(':
                    groups++;
                    break;
            }
        }

        return groups;
    }

    /// <summary>
    /// Where the class that opens at <paramref name="index"/> closes, as ECMA-262 closes one: at its first unescaped
    /// <c>]</c>, the one right after <c>[</c> or <c>[^</c> among them; the pattern's end where it never closes.
    /// </summary>
    private static int ClassEnd(string pattern, int index)
    {
        index++;

        if (index < pattern.Length && pattern[index] == '^')
        {
            index++;
        }

        for (; index < pattern.Length && pattern[index] != ']'; index++)
        {
            if (pattern[index] == '\\')
            {
                index++;
            }
        }

        return Math.Min(index, pattern.Length);
    }

    /// <summary>
    /// Copies a number escaped outside a class, from its backslash at <paramref name="index"/>, as ECMA-262 reads it, and
    /// answers the index of its last digit: a backreference where its number - every digit written - is a group's the
    /// pattern holds, copied for the linear engine to refuse; else, as Annex B reads it, a <c>8</c> or <c>9</c> its own
    /// character, or the character up to three octal digits code - <c>\12</c> beside one group is a line feed - and any
    /// digit after them a character of its own.
    /// </summary>
    private static int CopyNumbered(string pattern, int index, int groups, StringBuilder read)
    {
        var end = index + 1;

        while (end < pattern.Length && char.IsAsciiDigit(pattern[end]))
        {
            end++;
        }

        var digits = pattern.AsSpan(index + 1, end - index - 1);

        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= groups)
        {
            read.Append('\\').Append(digits);
            return end - 1;
        }

        var octal = 0;
        var code = 0;

        if (digits[0] is not ('8' or '9'))
        {
            // As many octal digits as stay within 0377: three where the first is 0 to 3, else two.
            var most = digits[0] <= '3' ? 3 : 2;

            while (octal < digits.Length && octal < most && digits[octal] is >= '0' and <= '7')
            {
                code = (code * 8) + (digits[octal] - '0');
                octal++;
            }

            read.Append(CultureInfo.InvariantCulture, $@"\u{code:X4}");
        }

        foreach (var digit in digits[octal..])
        {
            read.Append(digit);
        }

        return end - 1;
    }

    /// <summary>
    /// The class escapes ECMA-262 reads as ASCII's - <c>\d</c>, <c>\D</c>, <c>\w</c>, <c>\W</c> - and its white space, as
    /// .NET is to read them: outside a class a class of its own, and within one its members, or <see langword="null"/>
    /// where <paramref name="escaped"/> is none of them, or, within a class, <c>\S</c>, which no list of members spells
    /// (<see cref="CopyClass"/>). An identity escape of a letter or a digit .NET does not read - <c>\q</c> - is its
    /// character, by its code.
    /// </summary>
    private static string? Shorthand(char escaped, bool inClass)
    {
        var members = escaped switch
        {
            'd' => "0-9",
            'D' => @"\u0000-/:-￿",
            'w' => "0-9A-Za-z_",
            'W' => @"\u0000-/:-@[-^`{-￿",
            's' => Space,
            _ => null,
        };

        if (members is not null)
        {
            return inClass ? members : $"[{members}]";
        }

        if (escaped == 'S')
        {
            return inClass ? null : $"[^{Space}]";
        }

        // ECMA-262 reads an escape it does not define as the character escaped. .NET refuses a word character it does not
        // read as an escape of its own, and reads any other - punctuation, a space - as the character, as ECMA-262 does.
        var known = inClass ? EscapesInAClass : EscapesOutsideAClass;

        return (char.IsLetterOrDigit(escaped) || escaped == '_') && !known.Contains(escaped, StringComparison.Ordinal)
            ? $@"\u{(int)escaped:X4}"
            : null;
    }

    /// <summary>
    /// The character a <c>\c</c> and what follows it stand for as ECMA-262's Annex B reads them with no flags - the pattern
    /// pnpm 11.29.0's <c>new RegExp</c> is handed - written by its code, or <see langword="null"/> where they are no control
    /// escape and the backslash is the character itself, its <c>c</c> and what follows read on as the pattern's own
    /// (ExtendedAtom's and ClassAtomNoDash's <c>\ [lookahead = c]</c>): outside a class a control escape takes an ASCII
    /// letter (CharacterEscape's <c>c AsciiLetter</c>), within one a digit or <c>_</c> too (ClassControlLetter), each the
    /// character its code's remainder by 32 codes. .NET reads any character from <c>@</c> to <c>_</c> after <c>\c</c> as a
    /// control character and refuses the rest, so it is never handed a <c>\c</c>.
    /// </summary>
    /// <param name="rest">The pattern from the character after the escape's <c>c</c>.</param>
    /// <param name="inClass">Whether the escape is within a class, where a digit and <c>_</c> are control letters too.</param>
    private static string? Control(ReadOnlySpan<char> rest, bool inClass)
        => rest is [var letter, ..] && (char.IsAsciiLetter(letter) || (inClass && (char.IsAsciiDigit(letter) || letter == '_')))
            ? $@"\u{letter % 32:X4}"
            : null;

    /// <summary>
    /// The word characters a backslash leads outside a class that .NET reads as escapes of its own, each either read alike
    /// by ECMA-262, written otherwise (<see cref="Shorthand"/>, <see cref="CopyNumbered"/>, <see cref="Control"/>), or refused before
    /// (<see cref="EscapeNotEcma"/>): every other is to ECMA-262 the character itself.
    /// </summary>
    private const string EscapesOutsideAClass = "0123456789aAbBcdDefGknpPrsStuvwWxzZ";

    /// <summary>The word characters a backslash leads within a class that .NET reads as escapes of its own, as <see cref="EscapesOutsideAClass"/> are.</summary>
    private const string EscapesInAClass = "01234567abcdDefnpPrsStuvwWx";

    /// <summary>
    /// Copies a character class as ECMA-262 reads it and answers the index of its closing bracket. A class closes
    /// at its first unescaped <c>]</c>: <c>[^]</c> takes any one character, and <c>[]</c> is the empty class no character
    /// answers - each written as a class of every code unit or of none, since .NET would read that bracket as one of the
    /// class's characters. A <c>[</c> within is a character, and is escaped so .NET never reads <c>-[...]</c> as the
    /// subtraction ECMA-262 does not have. <c>\d</c>, <c>\w</c> and their complements within are ASCII's, written as the
    /// code units they hold; <c>\s</c> within is ECMA-262's white space; and a class holding <c>\S</c> - whose ECMA-262
    /// meaning no list of .NET class members spells - is written as the choice between its other members and every
    /// character but white space, or, negated, as the white space its other members do not hold. A <c>-</c> beside a class
    /// escape is a character, as ECMA-262's Annex B reads it, and is escaped so .NET never reads a range of it; a control
    /// escape is the character it codes, and a <c>\c</c> no control letter follows a backslash (<see cref="Control"/>). Within a
    /// class <c>$</c> and <c>.</c> are characters, so nothing else in it is rewritten; an escape .NET reads otherwise there is
    /// refused, as <see cref="Read"/> says.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="index">Where the class opens.</param>
    /// <param name="read">The pattern as .NET is to read it, the class appended.</param>
    /// <param name="problem">Why the class cannot be read; <see langword="null"/> where it can.</param>
    private static int CopyClass(string pattern, int index, StringBuilder read, out string? problem)
    {
        problem = null;

        if (index + 1 < pattern.Length && pattern[index + 1] == ']')
        {
            read.Append(@"[^\u0000-￿]");
            return index + 1;
        }

        index++;

        var negated = index < pattern.Length && pattern[index] == '^';
        var members = new StringBuilder();
        var notSpace = false;

        // Whether the member copied last is a class escape, which a '-' after it never makes a range of; and whether it is a
        // '-' as written, which a class escape after it never makes a range of either.
        var escapedLast = false;
        var hyphenLast = false;

        for (index += negated ? 1 : 0; index < pattern.Length && pattern[index] != ']'; index++)
        {
            if (pattern[index] == '\\' && index + 1 < pattern.Length)
            {
                if (EscapeNotEcma(pattern.AsSpan(index + 1), inClass: true) is { } dotnet)
                {
                    problem = ReadApart(dotnet);
                    return index;
                }

                // A control escape is a member written by its code; a '\c' that is none is a backslash, its 'c' and what
                // follows read on as the class's own (Control).
                if (pattern[index + 1] == 'c')
                {
                    var control = Control(pattern.AsSpan(index + 2), inClass: true);

                    members.Append(control ?? @"\\");
                    index += control is null ? 0 : 2;
                    (escapedLast, hyphenLast) = (false, false);
                    continue;
                }

                var escaped = pattern[++index];
                var classEscape = escaped is 'd' or 'D' or 'w' or 'W' or 's' or 'S';

                // A '-' just before a class escape is a character, never a range's: ECMA-262 makes no range of one.
                if (classEscape && hyphenLast)
                {
                    members.Length--;
                    members.Append(@"\-");
                }

                if (escaped == 'S')
                {
                    notSpace = true;
                }
                else
                {
                    members.Append(Shorthand(escaped, inClass: true) ?? $@"\{escaped}");
                }

                (escapedLast, hyphenLast) = (classEscape, false);
                continue;
            }

            var hyphen = pattern[index] == '-';

            members.Append(pattern[index] switch
            {
                '[' => @"\[",
                '-' when escapedLast => @"\-",
                var character => character.ToString(),
            });
            (escapedLast, hyphenLast) = (false, hyphen && !escapedLast);
        }

        if (index == pattern.Length)
        {
            // Unclosed: the pattern is refused where it is compiled.
            read.Append(negated ? "[^" : "[").Append(members);
            return index;
        }

        read.Append((negated, notSpace, members.Length) switch
        {
            (false, false, _) => $"[{members}]",
            (true, false, 0) => @"[\u0000-￿]",
            (true, false, _) => $"[^{members}]",
            (false, true, 0) => $"[^{Space}]",
            (false, true, _) => $"(?:[{members}]|[^{Space}])",
            (true, true, 0) => $"[{Space}]",
            (true, true, _) => $"[{Space}-[{members}]]",
        });

        return index;
    }

    /// <summary>
    /// What follows <c>(?</c> where ECMA-262 does not write it, or <see langword="null"/> where it does: a
    /// non-capturing group, a lookahead or lookbehind, or a group named as an identifier.
    /// </summary>
    private static string? GroupNotEcma(ReadOnlySpan<char> rest)
    {
        if (rest is [':' or '=' or '!', ..] or ['<', '=' or '!', ..])
        {
            return null;
        }

        // .NET names a group in word characters, so the names both read are identifiers without '$'.
        if (rest is ['<', ..] && rest.IndexOf('>') is var close and > 1 && IsIdentifier(rest[1..close]))
        {
            return null;
        }

        return rest.IsEmpty ? string.Empty : rest[..1].ToString();
    }

    /// <summary>
    /// The escape at the head of <paramref name="rest"/> - what follows a backslash - as written, where .NET reads it
    /// one way and ECMA-262 another, or <see langword="null"/> where the two read it alike or .NET cannot read it at all.
    /// </summary>
    /// <param name="rest">The pattern from the character after the backslash.</param>
    /// <param name="inClass">Whether the escape is within a class, where .NET reads the anchors' letters, a backspace and
    /// the backreferences' characters as ECMA-262 does.</param>
    private static string? EscapeNotEcma(ReadOnlySpan<char> rest, bool inClass)
    {
        switch (rest)
        {
            case ['p' or 'P' or 'a' or 'e', ..]:
            case ['A' or 'Z' or 'z' or 'G' or 'b' or 'B', ..] when !inClass:
                return $@"\{rest[0]}";

            case ['k', '\'' or '<', ..] or ['<' or '\'', ..] when !inClass:
                var opens = rest[0] == 'k' ? 1 : 0;
                var close = rest[opens] == '<' ? '>' : '\'';
                var name = rest[(opens + 1)..];
                var length = name.IndexOf(close);

                // Read as .NET reads a reference: a name or a number up to its closing mark. ECMA-262's own is
                // \k<name>, by a name alone; anything else .NET either reads as ECMA-262 does or cannot read.
                if (length < 1
                    || (!IsIdentifier(name[..length]) && !IsDigits(name[..length]))
                    || (opens == 1 && close == '>' && !char.IsAsciiDigit(name[0])))
                {
                    return null;
                }

                return $@"\{rest[..(opens + length + 2)]}";

            default:
                return null;
        }
    }

    /// <summary>Why a pattern holding <paramref name="written"/> is refused: the two dialects read it apart.</summary>
    /// <param name="written">What the pattern writes, as it writes it.</param>
    private static string ReadApart(string written)
        => $"'{written}' means one thing to .NET and another to ECMA-262, the dialect a pattern is written in";

    /// <summary>Whether text is ASCII digits alone, at least one.</summary>
    private static bool IsDigits(ReadOnlySpan<char> text)
        => !text.IsEmpty && !text.ContainsAnyExceptInRange('0', '9');

    /// <summary>Whether a group's name is one both dialects read: a letter or '_' in ASCII, then those or digits.</summary>
    private static bool IsIdentifier(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty || char.IsAsciiDigit(name[0]))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                return false;
            }
        }

        return true;
    }
}
