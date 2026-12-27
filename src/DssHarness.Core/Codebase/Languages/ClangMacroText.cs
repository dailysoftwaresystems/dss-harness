using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>Where a word of a file of C or C++ stands, to its preprocessor.</summary>
internal enum ClangWordKind
{
    /// <summary>In the file's code.</summary>
    Code,

    /// <summary>In a directive that defines nothing: a condition, an include.</summary>
    Directive,

    /// <summary>The macro a directive defines, or takes back.</summary>
    Defined,

    /// <summary>In a macro's text, or among its parameters.</summary>
    Text,

    /// <summary>No word: what joins two of a macro's text (<c>##</c>).</summary>
    Joining,
}

/// <summary>A word a file writes, outside its comments and its quotes.</summary>
/// <param name="At">Where it begins, a byte of the file.</param>
/// <param name="Length">How many bytes it is.</param>
/// <param name="Line">Its line, from 1.</param>
/// <param name="Column">Where in its line it begins, from 1.</param>
/// <param name="Kind">Where it stands.</param>
internal readonly record struct ClangWord(int At, int Length, int Line, int Column, ClangWordKind Kind);

/// <summary>
/// The words of a file as its preprocessor meets them, whatever its conditions choose: what tells where a macro's name may be used, for no library tells each use. A text is
/// held with a character for each byte, so a place in it is one of the file's.
/// </summary>
internal static class ClangMacroText
{
    /// <summary>What <paramref name="bytes"/> hold, a character for each.</summary>
    internal static string Of(byte[] bytes) => System.Text.Encoding.Latin1.GetString(bytes);

    /// <summary>Each word of <paramref name="text"/>, and each joining of two in a macro's text, in order. A step for each.</summary>
    internal static IEnumerable<ClangWord> Words(string text)
    {
        var (at, line) = (0, 1);

        // Whether nothing but space stands before on the line, and what a word met now is.
        var (begins, kind) = (true, ClangWordKind.Code);
        var (isNamed, isDefining) = (true, false);

        // Where the line of what was yielded last begins, and how far a line's end was looked for.
        var (lineAt, seen) = (0, 0);

        while (at < text.Length)
        {
            var letter = text[at];

            if (letter == '\n')
            {
                (begins, kind, isNamed) = (true, ClangWordKind.Code, true);
                line++;
                at++;
            }
            else if (letter == '\\' && Spliced(text, at) is var spliced and > 0)
            {
                line++;
                at = spliced;
            }
            else if (letter is ' ' or '\t' or '\r' or '\f' or '\v')
            {
                at++;
            }
            else if (CommentEnd(text, at) is var comment and > 0)
            {
                line += Lines(text, at, comment);
                at = comment;
            }
            else if (letter == '#' && begins)
            {
                (begins, kind, isNamed) = (false, ClangWordKind.Directive, false);
                at++;
            }
            else if (letter == '#' && kind == ClangWordKind.Text && at + 1 < text.Length && text[at + 1] == '#')
            {
                yield return new(at, 2, line, ColumnOf(at), ClangWordKind.Joining);
                at += 2;
            }
            else if (IsLetter(letter))
            {
                begins = false;
                var start = at;
                at = char.IsAsciiDigit(letter) ? NumberEnd(text, at) : WordEnd(text, at);

                if (at < text.Length && text[at] == '"' && IsRaw(text.AsSpan(start, at - start)) && RawEnd(text, at) is var raw and > 0)
                {
                    line += Lines(text, at, raw);
                    at = raw;
                    continue;
                }

                if (!isNamed)
                {
                    // The directive's own name.
                    isNamed = true;
                    isDefining = text.AsSpan(start, at - start) is "define";
                    kind = isDefining || text.AsSpan(start, at - start) is "undef" ? ClangWordKind.Defined : ClangWordKind.Directive;
                    continue;
                }

                yield return new(start, at - start, line, ColumnOf(start), kind);

                if (kind == ClangWordKind.Defined)
                {
                    kind = isDefining ? ClangWordKind.Text : ClangWordKind.Directive;
                }
            }
            else if (letter is '"' or '\'')
            {
                begins = false;
                var ends = QuoteEnd(text, at);
                line += Lines(text, at, ends);
                at = ends;
            }
            else
            {
                begins = false;
                at++;
            }
        }

        int ColumnOf(int place)
        {
            lineAt = text.AsSpan(seen, place - seen).LastIndexOf('\n') is var last and >= 0 ? seen + last + 1 : lineAt;
            seen = place;
            return place - lineAt + 1;
        }
    }

    /// <summary>
    /// The end of what a macro's use that ends at <paramref name="at"/> is given: past each pair of parentheses that follows it, however many. One that stands for another macro's name takes what
    /// follows it, and is told to end before that.
    /// </summary>
    internal static uint GivenEnd(string text, uint at)
    {
        while (Past(text, (int)at) is var opens && opens < text.Length && text[opens] == '(' && Closed(text, opens) is var closes and > 0)
        {
            at = (uint)closes;
        }

        return at;
    }

    /// <summary>What follows the space and the comments at <paramref name="at"/>.</summary>
    private static int Past(string text, int at)
    {
        while (at < text.Length)
        {
            if (char.IsWhiteSpace(text[at]))
            {
                at++;
            }
            else if (text[at] == '\\' && Spliced(text, at) is var spliced and > 0)
            {
                at = spliced;
            }
            else if (CommentEnd(text, at) is var ends and > 0)
            {
                at = ends;
            }
            else
            {
                break;
            }
        }

        return at;
    }

    /// <summary>What follows the parenthesis that closes the one at <paramref name="at"/>; -1 where none does.</summary>
    private static int Closed(string text, int at)
    {
        for (var depth = 0; at < text.Length;)
        {
            Work.Step();

            if (CommentEnd(text, at) is var comment and > 0)
            {
                at = comment;
            }
            else if (text[at] is '"' or '\'')
            {
                at = QuoteEnd(text, at);
            }
            else if (IsLetter(text[at]))
            {
                at = char.IsAsciiDigit(text[at]) ? NumberEnd(text, at) : WordEnd(text, at);
            }
            else
            {
                depth += text[at] switch { '(' => 1, ')' => -1, _ => 0 };
                at++;

                if (depth == 0)
                {
                    return at;
                }
            }
        }

        return -1;
    }

    /// <summary>What follows the comment at <paramref name="at"/>; -1 where none begins there.</summary>
    private static int CommentEnd(string text, int at)
        => text[at] != '/' || at + 1 >= text.Length || text[at + 1] is not ('/' or '*') ? -1
            : text[at + 1] == '*' ? text.IndexOf("*/", at + 2, StringComparison.Ordinal) is var closes and >= 0 ? closes + 2 : text.Length
            : LineEnd(text, at);

    private static bool IsLetter(char letter) => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '$' or >= '\u0080';

    private static int WordEnd(string text, int at)
    {
        while (at < text.Length && IsLetter(text[at]))
        {
            at++;
        }

        return at;
    }

    /// <summary>Where the number at <paramref name="at"/> ends, a quote between two of its digits in it.</summary>
    private static int NumberEnd(string text, int at)
    {
        while (at < text.Length && (IsLetter(text[at]) || (text[at] == '\'' && at + 1 < text.Length && IsLetter(text[at + 1]))))
        {
            at++;
        }

        return at;
    }

    /// <summary>Where the next line begins, where the backslash at <paramref name="at"/> ends one that goes on there; -1 where it does not.</summary>
    private static int Spliced(string text, int at)
    {
        do
        {
            at++;
        }
        while (at < text.Length && text[at] is ' ' or '\t' or '\r');

        return at < text.Length && text[at] == '\n' ? at + 1 : -1;
    }

    /// <summary>The end of the line <paramref name="at"/> stands on, with each it goes on in.</summary>
    private static int LineEnd(string text, int at)
    {
        while (at < text.Length && text[at] != '\n')
        {
            at = text[at] == '\\' && Spliced(text, at) is var spliced and > 0 ? spliced : at + 1;
        }

        return at;
    }

    /// <summary>What follows the quoted text at <paramref name="at"/>: the end of its line where it is never closed.</summary>
    private static int QuoteEnd(string text, int at)
    {
        var quote = text[at++];

        while (at < text.Length && text[at] != '\n')
        {
            if (text[at] == quote)
            {
                return at + 1;
            }

            at = text[at] != '\\' ? at + 1 : Spliced(text, at) is var spliced and > 0 ? spliced : Math.Min(at + 2, text.Length);
        }

        return at;
    }

    private static bool IsRaw(ReadOnlySpan<char> word) => word is "R" or "LR" or "uR" or "UR" or "u8R";

    /// <summary>What follows the raw text whose quote is at <paramref name="at"/>; -1 where it is none.</summary>
    private static int RawEnd(string text, int at)
    {
        // Its delimiter is of 16 characters at most.
        var opens = text.AsSpan(at + 1, Math.Min(17, text.Length - at - 1)).IndexOf('(');
        return opens < 0 ? -1 : text.IndexOf($"){text.AsSpan(at + 1, opens)}\"", at + 1 + opens, StringComparison.Ordinal) is var closes and >= 0 ? closes + opens + 2 : -1;
    }

    private static int Lines(string text, int from, int to) => text.AsSpan(from, to - from).Count('\n');
}

/// <summary>What the macros of a unit may join a name of: each word a macro's text writes, or a use is given.</summary>
internal sealed class ClangMacroPieces
{
    private readonly HashSet<string> _words = new(StringComparer.Ordinal);
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _met;
    private bool _joins;

    internal ClangMacroPieces() => _met = _words.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>Adds a word that is of the kind <paramref name="kind"/>.</summary>
    internal void Add(ReadOnlySpan<char> word, ClangWordKind kind)
    {
        if (kind == ClangWordKind.Joining)
        {
            _joins = true;
        }
        else
        {
            _ = _met.Add(word);
        }
    }

    /// <summary>Whether they may make <paramref name="name"/>: some text joins, and it is two or more of the words, one after another.</summary>
    internal bool Make(string name)
    {
        if (!_joins)
        {
            return false;
        }

        var isMade = new bool[name.Length + 1];
        isMade[0] = true;

        for (var from = 0; from < name.Length; from++)
        {
            for (var to = from + 1; isMade[from] && to <= name.Length; to++)
            {
                Work.Step();
                isMade[to] |= to - from < name.Length && _met.Contains(name.AsSpan(from, to - from));
            }
        }

        return isMade[^1];
    }
}

/// <summary>Where a declaration is written in its file: a macro's use that writes several is each one's.</summary>
/// <param name="Start">Where it begins, a byte of the file.</param>
/// <param name="End">Where it ends.</param>
/// <param name="Symbol">What it declares, among the unit's symbols.</param>
/// <param name="Outer">The one it stands within; null of none.</param>
internal sealed record ClangSpan(uint Start, uint End, int Symbol, ClangSpan? Outer)
{
    /// <summary>The places of <paramref name="uses"/> in <paramref name="text"/>, each with all it is given (<see cref="ClangMacroText.GivenEnd"/>) and with each that stands within it, in order.</summary>
    internal static List<(uint Start, uint End)> Together(string text, IReadOnlyList<(uint Start, uint End)> uses)
    {
        var together = new List<(uint Start, uint End)>();

        foreach (var (start, end) in uses.OrderBy(use => use.Start))
        {
            Work.Step();

            if (together.Count > 0 && start < together[^1].End)
            {
                together[^1] = (together[^1].Start, end > together[^1].End ? ClangMacroText.GivenEnd(text, end) : together[^1].End);
            }
            else
            {
                together.Add((start, ClangMacroText.GivenEnd(text, end)));
            }
        }

        return together;
    }

    /// <summary>
    /// What each of <paramref name="places"/>, in their order in the file and none half within another, may be of: each declaration that holds it and holds none that does too - of
    /// <c>int a = LIMIT, b;</c> both, for each begins at the line's type - and each that is written within it, as what a macro's use writes is.
    /// </summary>
    internal static List<IReadOnlyList<int>> Around(IReadOnlyList<ClangSpan> spans, IReadOnlyList<(uint Start, uint End)> places)
    {
        var sorted = spans.OrderBy(span => span.Start).ToList();
        var open = new List<ClangSpan>();
        var around = new List<IReadOnlyList<int>>();
        var next = 0;

        foreach (var (at, place) in places.Index())
        {
            Work.Step();

            if (at > 0 && places[at - 1] == place)
            {
                around.Add(around[^1]);
                continue;
            }

            for (; next < sorted.Count && sorted[next].Start < place.End; next++)
            {
                open.Add(sorted[next]);
            }

            _ = open.RemoveAll(span => span.End <= place.Start);
            var holding = open.Where(span => span.Start <= place.Start && span.End >= place.End && (span.Start, span.End) != place).ToHashSet<ClangSpan>(ReferenceEqualityComparer.Instance);
            var outer = holding.Select(span => span.Outer).OfType<ClangSpan>().ToHashSet<ClangSpan>(ReferenceEqualityComparer.Instance);
            around.Add([.. Work.Each(open).Where(span => !outer.Contains(span)).Select(span => span.Symbol).Distinct()]);
        }

        return around;
    }
}
