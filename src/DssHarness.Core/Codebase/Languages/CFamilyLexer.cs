using DssHarness.Core.Codebase.Languages.Scanning;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The lexical rules of C and C++ for the structural scanner: comments (<c>//</c>, its line continued by a backslash,
/// and <c>/* */</c>) kept apart; string and character literals - with their prefixes, raw strings (C++'s, and C's as
/// GCC's GNU dialects, its default, read them), and a C++ user-defined literal's suffix - as one token each, never read
/// as code, each string's value said where it is written
/// and how its escapes read (<see cref="ScanLiteral"/>), and in C++, which joins one to a text, a path's separator's as a
/// character too; a preprocessor line, its continuations and comments with it, as
/// one directive, marked where it opens, continues or ends a conditional; numbers with their separators; <c>::</c>,
/// <c>-&gt;</c> and <c>...</c> whole and every other punctuator alone, so <c>&gt;&gt;</c> closes two lists of type
/// arguments.
/// </summary>
internal static class CFamilyLexer
{
    /// <summary>The prefixes a string or a character literal may carry.</summary>
    private static readonly HashSet<string> LiteralPrefixes = new(StringComparer.Ordinal) { "L", "u", "U", "u8" };

    /// <summary>The prefixes of a wide string, whose octal and hex escapes are characters' codes and no bytes.</summary>
    private static readonly HashSet<string> WidePrefixes = new(StringComparer.Ordinal) { "L", "u", "U", "LR", "uR", "UR" };

    /// <summary>The prefixes of a raw string, before its quote.</summary>
    private static readonly HashSet<string> RawPrefixes = new(StringComparer.Ordinal) { "R", "LR", "uR", "UR", "u8R" };

    /// <summary>The longest delimiter a raw string may have.</summary>
    private const int MostRawDelimiter = 16;

    /// <summary>Scans <paramref name="text"/> by C's rules, and C++'s where <paramref name="cpp"/>.</summary>
    /// <param name="text">A file's text.</param>
    /// <param name="cpp">Whether it is C++, whose user-defined literals' suffixes C does not have.</param>
    public static ScannedText Scan(CodeText text, bool cpp)
    {
        var lines = text.LineIndex;
        var lexing = new Lexing(text, lines, cpp, directive: false);
        lexing.Run(0, text.Length);
        return new ScannedText(text, lexing.Tokens, lexing.Comments, literals: lexing.Literals);
    }

    /// <summary>
    /// The tokens of a directive's text from <paramref name="start"/> to <paramref name="end"/> - past its <c>#</c> and its
    /// name - scanned as code is, a <c>#</c> and <c>##</c> among them punctuators.
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <param name="lines">Where its lines begin.</param>
    /// <param name="start">Where the directive's text to read begins.</param>
    /// <param name="end">Where it ends.</param>
    /// <param name="cpp">Whether it is C++.</param>
    public static ScannedText ScanDirective(CodeText text, CodeLineIndex lines, long start, long end, bool cpp)
    {
        var lexing = new Lexing(text, lines, cpp, directive: true);
        lexing.Run(start, end);
        return new ScannedText(text, lexing.Tokens, lexing.Comments, literals: lexing.Literals);
    }

    /// <summary>
    /// The name of the directive at <paramref name="start"/> - the word after its <c>#</c> - and where the text after it
    /// begins; an empty name where none follows the <c>#</c>.
    /// </summary>
    public static (string Name, long After) DirectiveName(CodeText text, long start, long end)
    {
        var at = start + 1;

        while (at < end && IsSpace(text, at, end, out var width))
        {
            at += width;
        }

        var name = at;

        while (at < end && ScanLexing.IsNamePart(text[at]))
        {
            at++;
        }

        return (text.Slice(name, at), at);
    }

    /// <summary>Whether <paramref name="literal"/>, a literal of <paramref name="text"/>, is a character's and no string.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="literal">A token that is a string or a character literal.</param>
    public static bool IsCharacter(CodeText text, ScanToken literal)
    {
        var quote = literal.Start;

        // Past its prefix.
        while (text[quote] is not ('"' or '\''))
        {
            quote++;
        }

        return text[quote] == '\'';
    }

    private static Dictionary<string, ScanBranch> Branches { get; } = new(StringComparer.Ordinal)
    {
        ["if"] = ScanBranch.Opens,
        ["ifdef"] = ScanBranch.Opens,
        ["ifndef"] = ScanBranch.Opens,
        ["elif"] = ScanBranch.Alternative,
        ["elifdef"] = ScanBranch.Alternative,
        ["elifndef"] = ScanBranch.Alternative,
        ["else"] = ScanBranch.Alternative,
        ["endif"] = ScanBranch.Closes,
    };

    /// <summary>
    /// Whether the text at <paramref name="at"/> is white space the code is not cut by - a blank, or a backslash that ends a
    /// line, which joins it to the next - and how wide it is. A line break is no such space.
    /// </summary>
    private static bool IsSpace(CodeText text, long at, long end, out long width)
    {
        width = 1;

        if (text[at] is ' ' or '\t' or '\f' or '\v')
        {
            return true;
        }

        if (text[at] == '\\' && ScanLexing.LineBreakAt(text, at + 1, end) is var breaks and > 0)
        {
            width = 1 + breaks;
            return true;
        }

        return false;
    }

    /// <summary>One run of the lexer over a span of a text.</summary>
    private sealed class Lexing(CodeText text, CodeLineIndex lines, bool cpp, bool directive) : ScanLexing(lines)
    {
        public void Run(long start, long end)
        {
            var at = start;

            // Whether nothing but white space and comments stands before this point on its line: where a # begins a directive.
            var lineStart = !directive;

            while (at < end)
            {
                var character = text[at];

                if (LineBreakAt(text, at, end) is var breaks and > 0)
                {
                    at += breaks;
                    lineStart = !directive;
                    continue;
                }

                if (IsSpace(text, at, end, out var width))
                {
                    at += width;
                    continue;
                }

                if (CommentEnd(at, end) is var comment && comment > at)
                {
                    at = Comment(at, comment);
                    continue;
                }

                if (character == '#' && lineStart)
                {
                    at = Directive(at, end);
                    lineStart = false;
                    continue;
                }

                lineStart = false;

                if (IsNameStart(character))
                {
                    at = Name(at, end);
                }
                else if (char.IsAsciiDigit(character) || (character == '.' && at + 1 < end && char.IsAsciiDigit(text[at + 1])))
                {
                    at = Number(at, end);
                }
                else if (character is '"' or '\'')
                {
                    at = Literal(at, at, end);
                }
                else if (Punctuator(at, end) is var length and > 0)
                {
                    Add(ScanTokenKind.Punctuation, at, at + length);
                    at += length;
                }
                else
                {
                    // A character no token begins with - a control character, a surrogate apart from its pair - is passed over.
                    at++;
                }
            }
        }

        /// <summary>C's comments: <c>//</c> to its line's end, a backslash continuing it (<see cref="LineEnd"/>), <c>/* */</c> past its closer.</summary>
        protected override long CommentEnd(long at, long end)
            => at + 1 >= end || text[at] != '/' ? at
                : text[at + 1] == '/' ? LineEnd(at, end)
                : text[at + 1] == '*' ? (text.Find("*/", at + 2, end) is var close and >= 0 ? close + 2 : end)
                : at;

        /// <summary>Where the line <paramref name="at"/> is on ends: at a line break no backslash continues.</summary>
        private long LineEnd(long at, long end)
        {
            while (at < end)
            {
                if (text[at] == '\\' && LineBreakAt(text, at + 1, end) is var continued and > 0)
                {
                    at += 1 + continued;
                }
                else if (LineBreakAt(text, at, end) > 0)
                {
                    return at;
                }
                else
                {
                    at++;
                }
            }

            return end;
        }

        /// <summary>
        /// A preprocessor line from its <c>#</c>: to the line break no backslash continues and no comment or literal holds,
        /// its comments kept apart as every comment is.
        /// </summary>
        private long Directive(long start, long end)
        {
            var at = start + 1;

            while (at < end)
            {
                if (text[at] == '\\' && LineBreakAt(text, at + 1, end) is var continued and > 0)
                {
                    at += 1 + continued;
                }
                else if (LineBreakAt(text, at, end) > 0)
                {
                    break;
                }
                else if (CommentEnd(at, end) is var comment && comment > at)
                {
                    at = comment;
                }
                else if (text[at] is '"' or '\'' && !(text[at] == '\'' && IsNamePart(text[at - 1])))
                {
                    at = Quoted(at, text[at], end).Past;
                }
                else
                {
                    at++;
                }
            }

            var (name, _) = DirectiveName(text, start, at);
            Add(ScanTokenKind.Directive, start, at, Branches.GetValueOrDefault(name));
            return at;
        }

        private long Name(long start, long end)
        {
            var at = start;

            while (at < end && IsNamePart(text[at]))
            {
                at++;
            }

            var name = text.Slice(start, at);

            if (at < end && text[at] == '"' && RawPrefixes.Contains(name) && Raw(start, at, end) is var raw and > 0)
            {
                return raw;
            }

            if (at < end && text[at] is '"' or '\'' && LiteralPrefixes.Contains(name))
            {
                return Literal(start, at, end);
            }

            Add(ScanTokenKind.Name, start, at);
            return at;
        }

        /// <summary>A number as the preprocessor reads one: digits, letters, dots, an exponent's sign and the separators between digits.</summary>
        private long Number(long start, long end)
        {
            var at = start;

            while (at < end)
            {
                if (at + 1 < end && text[at] is 'e' or 'E' or 'p' or 'P' && text[at + 1] is '+' or '-')
                {
                    at += 2;
                }
                else if (text[at] == '\'' && at + 1 < end && IsNamePart(text[at + 1]))
                {
                    at += 2;
                }
                else if (IsNamePart(text[at]) || text[at] == '.')
                {
                    at++;
                }
                else
                {
                    break;
                }
            }

            Add(ScanTokenKind.Number, start, at);
            return at;
        }

        /// <summary>
        /// A literal whose quote is at <paramref name="quote"/>, its prefix from <paramref name="start"/>: a string's value
        /// what its quotes hold, its escapes read as its prefix says - a character literal, <c>'a'</c> or <c>'RIFF'</c>,
        /// is a number and no string, and in C++ a path's separator's value alone is kept, which a text is joined to
        /// (<see cref="IsCharacter"/>) - and a closed one's user-defined suffix (<c>"abc"s</c>) the token's.
        /// </summary>
        private long Literal(long start, long quote, long end)
        {
            var (at, closed) = Quoted(quote, text[quote], end);

            if (text[quote] == '"')
            {
                var escapes = WidePrefixes.Contains(text.Slice(start, quote)) ? ScanEscapes.CWide : ScanEscapes.C;
                KeepLiteral(start, new ScanLiteral([Part(quote + 1, closed ? at - 1 : at)], escapes) { LeftOpen = !closed });
            }
            else if (cpp && closed && at - quote <= 4 && text.Slice(quote + 1, at - 1) is "/" or "\\\\")
            {
                KeepLiteral(start, new ScanLiteral([Part(quote + 1, at - 1)], ScanEscapes.C));
            }

            at = closed ? Suffix(at, end) : at;
            Add(ScanTokenKind.Text, start, at);
            return at;
        }

        /// <summary>Past a C++ user-defined literal's suffix at <paramref name="at"/>, written against its literal - <c>"abc"s</c>, <c>"{}"_json</c>; <paramref name="at"/> in C, or where none is.</summary>
        private long Suffix(long at, long end)
        {
            if (!cpp || at >= end || !IsNameStart(text[at]))
            {
                return at;
            }

            while (at < end && IsNamePart(text[at]))
            {
                at++;
            }

            return at;
        }

        /// <summary>
        /// Past the literal whose quote is at <paramref name="quote"/>: to its closing quote, an escaped one and a line its
        /// backslash continues read past - or to the end of its line, where a literal left open ends - and whether a
        /// closing quote ended it.
        /// </summary>
        private (long Past, bool Closed) Quoted(long quote, char mark, long end)
        {
            var at = quote + 1;

            while (at < end)
            {
                if (text[at] == '\\')
                {
                    at += LineBreakAt(text, at + 1, end) is var continued and > 0 ? 1 + continued : 2;
                }
                else if (text[at] == mark)
                {
                    return (at + 1, true);
                }
                else if (LineBreakAt(text, at, end) > 0)
                {
                    return (at, false);
                }
                else
                {
                    at++;
                }
            }

            return (Math.Min(at, end), false);
        }

        /// <summary>
        /// A raw string - C++'s, and C's as GCC's GNU dialects, its default, read one - whose prefix is at
        /// <paramref name="start"/> and quote at <paramref name="quote"/>: to its
        /// <c>)delimiter"</c>, over any line, its value what the parentheses hold as written; 0 where what follows the
        /// quote is no delimiter and <c>(</c>.
        /// </summary>
        private long Raw(long start, long quote, long end)
        {
            var open = quote + 1;

            while (open < end && open - quote - 1 <= MostRawDelimiter && text[open] is not ('(' or ')' or '\\' or ' ' or '"' or '\t' or '\r' or '\n'))
            {
                open++;
            }

            if (open >= end || text[open] != '(' || open - quote - 1 > MostRawDelimiter)
            {
                return 0;
            }

            var closing = ")" + text.Slice(quote + 1, open) + "\"";
            var close = text.Find(closing, open + 1, end);
            var at = close < 0 ? end : Suffix(close + closing.Length, end);

            KeepLiteral(start, new ScanLiteral([Part(open + 1, close < 0 ? end : close)], ScanEscapes.None) { LeftOpen = close < 0 });
            Add(ScanTokenKind.Text, start, at);
            return at;
        }

        /// <summary>How long the punctuator at <paramref name="at"/> is: <c>::</c>, <c>-&gt;</c>, <c>...</c> and, in a directive, <c>##</c> whole; 0 where no punctuator is.</summary>
        private long Punctuator(long at, long end)
        {
            var character = text[at];

            if (at + 2 < end && character == '.' && text[at + 1] == '.' && text[at + 2] == '.')
            {
                return 3;
            }

            if (at + 1 < end && ((character == ':' && text[at + 1] == ':') || (character == '-' && text[at + 1] == '>') || (directive && character == '#' && text[at + 1] == '#')))
            {
                return 2;
            }

            return Alone(character);
        }
    }
}
