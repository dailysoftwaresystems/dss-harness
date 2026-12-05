namespace DssHarness.Core.Git;

/// <summary>
/// git's own wildmatch as git weighs a pattern against a path with its names parted by <c>/</c> (<c>WM_PATHNAME</c>), case
/// folded where asked (<c>WM_CASEFOLD</c>): the rules a conditional include on the git directory is weighed by
/// (<see cref="GitMirrorSettings.GitDirectoryMatches"/>), byte for byte as git reads both. <c>?</c> one byte but a
/// <c>/</c>; <c>*</c> any run of bytes holding no <c>/</c>; <c>**</c> any run at all where it is a whole name of its own -
/// at the start or after a <c>/</c>, at the end or before one - and <c>**/</c> nothing as well, where it begins, else a
/// <c>*</c>; <c>[...]</c> a byte of a set but a <c>/</c>, negated by a first <c>!</c> or <c>^</c>, with ranges and the
/// named classes (<c>[:alpha:]</c> and the rest); <c>\</c> the next byte as itself. A set left open, a class of no name
/// git knows, or a <c>\</c> at the end, matches nothing, as git stops there.
/// </summary>
/// <remarks>
/// Matched by every state of the pattern at once, a step a byte of the path (a simulation of its automaton), never by
/// trying one way and going back: its time is the pattern's length times the path's, whatever either holds. Where a
/// pattern is folded git folds the byte of the path and each byte of the pattern it compares outside a set, ASCII alone,
/// and none it compares inside one but a range's ends, weighed again by the byte upper-cased - so it is here.
/// </remarks>
internal static class GitWildmatch
{
    private const byte Slash = (byte)'/';

    /// <summary>Whether <paramref name="pattern"/> matches the whole of <paramref name="text"/>, as git's wildmatch says.</summary>
    /// <param name="pattern">The pattern's bytes.</param>
    /// <param name="text">The path's bytes.</param>
    /// <param name="caseFold">Whether it is weighed with case folded, as <c>gitdir/i:</c> is.</param>
    internal static bool Matches(ReadOnlySpan<byte> pattern, ReadOnlySpan<byte> text, bool caseFold)
    {
        if (Tokens(pattern, caseFold) is not { } tokens)
        {
            return false;
        }

        var active = new bool[tokens.Count + 1];
        var next = new bool[tokens.Count + 1];
        active[0] = true;
        Closed(tokens, active);

        foreach (var raw in text)
        {
            var folded = caseFold ? Lower(raw) : raw;
            Array.Clear(next);
            var any = false;

            for (var at = 0; at < tokens.Count; at++)
            {
                if (!active[at])
                {
                    continue;
                }

                var token = tokens[at];
                var moved = token.Kind switch
                {
                    TokenKind.Byte => token.Byte == folded ? at + 1 : -1,
                    TokenKind.One => folded != Slash ? at + 1 : -1,
                    TokenKind.Set => folded != Slash && InSet(token.Set, folded, caseFold) ? at + 1 : -1,
                    TokenKind.Star => folded != Slash ? at : -1,
                    TokenKind.Stars or TokenKind.Directories => at,
                    _ => -1,
                };

                if (moved >= 0)
                {
                    next[moved] = true;
                    any = true;
                }

                // A run of whole names ends at a slash: what follows the pattern's **/ is weighed from the next byte.
                if (token.Kind == TokenKind.Directories && folded == Slash)
                {
                    next[at + 1] = true;
                    any = true;
                }
            }

            if (!any)
            {
                return false;
            }

            Closed(tokens, next);
            (active, next) = (next, active);
        }

        return active[tokens.Count];
    }

    /// <summary>
    /// Each state reached from those set in <paramref name="states"/> by matching nothing, set: a star's, past it; a
    /// <c>**/</c> where it begins, past it, and into its run. Every such move goes forward, so one pass in order reaches all.
    /// </summary>
    private static void Closed(List<Token> tokens, bool[] states)
    {
        for (var at = 0; at < tokens.Count; at++)
        {
            if (!states[at])
            {
                continue;
            }

            switch (tokens[at].Kind)
            {
                case TokenKind.Star or TokenKind.Stars:
                    states[at + 1] = true;
                    break;

                case TokenKind.DirectoriesStart:
                    states[at + 1] = true;
                    states[at + 2] = true;
                    break;
            }
        }
    }

    /// <summary>The pattern read into its tokens; null where git would stop at it, so it matches nothing.</summary>
    private static List<Token>? Tokens(ReadOnlySpan<byte> pattern, bool caseFold)
    {
        var tokens = new List<Token>();

        for (var at = 0; at < pattern.Length; at++)
        {
            var current = pattern[at];

            switch (current)
            {
                case (byte)'?':
                    tokens.Add(new Token(TokenKind.One));
                    break;

                case (byte)'\\':
                    if (at + 1 >= pattern.Length)
                    {
                        return null;
                    }

                    // As git compares it: the escaped byte as it is, never folded.
                    tokens.Add(new Token(TokenKind.Byte) { Byte = pattern[++at] });
                    break;

                case (byte)'[':
                    if (SetEnd(pattern, at) is not { } end)
                    {
                        return null;
                    }

                    tokens.Add(new Token(TokenKind.Set) { Set = pattern[(at + 1)..end].ToArray() });
                    at = end;
                    break;

                case (byte)'*':
                    var first = at;

                    while (at + 1 < pattern.Length && pattern[at + 1] == '*')
                    {
                        at++;
                    }

                    var afterStars = at + 1;
                    var whole = at > first
                        && (first == 0 || pattern[first - 1] == Slash)
                        && (afterStars == pattern.Length || pattern[afterStars] == Slash || (pattern[afterStars] == '\\' && afterStars + 1 < pattern.Length && pattern[afterStars + 1] == Slash));

                    if (!whole)
                    {
                        tokens.Add(new Token(TokenKind.Star));
                    }
                    else if (afterStars == pattern.Length)
                    {
                        tokens.Add(new Token(TokenKind.Stars));
                    }
                    else if (pattern[afterStars] == '\\')
                    {
                        // **\/ - any run that ends at a slash, the slash its own: git tries no empty one before an escaped slash.
                        tokens.Add(new Token(TokenKind.Directories));
                        at = afterStars + 1;
                    }
                    else
                    {
                        // **/ - nothing where it begins, or any run that ends at a slash, the slash its own.
                        tokens.Add(new Token(TokenKind.DirectoriesStart));
                        tokens.Add(new Token(TokenKind.Directories));
                        at = afterStars;
                    }

                    break;

                default:
                    tokens.Add(new Token(TokenKind.Byte) { Byte = caseFold ? Lower(current) : current });
                    break;
            }
        }

        return tokens;
    }

    /// <summary>
    /// Where the set that opens at <paramref name="open"/> closes, read as git reads one - a first <c>!</c> or <c>^</c>, then a
    /// first <c>]</c> as itself, a <c>\</c> taking the next byte, a <c>[:</c> that closes as <c>:]</c> a named class - or null
    /// where git stops at it: it never closes, or names a class git knows none of.
    /// </summary>
    private static int? SetEnd(ReadOnlySpan<byte> pattern, int open)
    {
        var at = open + 1;

        if (at < pattern.Length && pattern[at] is (byte)'!' or (byte)'^')
        {
            at++;
        }

        var first = true;

        while (at < pattern.Length)
        {
            var current = pattern[at];

            if (current == ']' && !first)
            {
                return at;
            }

            first = false;

            if (current == '\\')
            {
                if (at + 1 >= pattern.Length)
                {
                    return null;
                }

                at += 2;
                continue;
            }

            if (current == '[' && at + 1 < pattern.Length && pattern[at + 1] == ':')
            {
                var close = pattern[(at + 2)..].IndexOf((byte)']');

                if (close < 0)
                {
                    return null;
                }

                var name = pattern.Slice(at + 2, close);

                if (name.Length > 0 && name[^1] == ':')
                {
                    if (!Named(name[..^1], 0, caseFold: false).Known)
                    {
                        return null;
                    }

                    at += 2 + close + 1;
                    continue;
                }
            }

            at++;
        }

        return null;
    }

    /// <summary>
    /// Whether the byte <paramref name="folded"/> - folded already where <paramref name="caseFold"/> - is in the set whose
    /// body is <paramref name="body"/>, as git weighs one: negated by a first <c>!</c> or <c>^</c>.
    /// </summary>
    private static bool InSet(byte[] body, byte folded, bool caseFold)
    {
        var at = 0;
        var negated = body.Length > 0 && body[0] is (byte)'!' or (byte)'^';

        if (negated)
        {
            at++;
        }

        var matched = false;
        byte previous = 0;

        while (at < body.Length)
        {
            var current = body[at];
            byte kept = current;

            if (current == '\\')
            {
                kept = body[++at];
                matched |= folded == kept;
            }
            else if (current == '-' && previous != 0 && at + 1 < body.Length)
            {
                var upper = body[++at];

                if (upper == '\\')
                {
                    upper = body[++at];
                }

                matched |= (folded <= upper && folded >= previous)
                    || (caseFold && folded is >= (byte)'a' and <= (byte)'z' && (byte)(folded - 32) <= upper && (byte)(folded - 32) >= previous);
                kept = 0;
            }
            else if (current == '[' && at + 1 < body.Length && body[at + 1] == ':' && Array.IndexOf(body, (byte)']', at + 2) is var close and >= 0
                && close - 1 > at + 1 && body[close - 1] == ':')
            {
                matched |= Named(body.AsSpan()[(at + 2)..(close - 1)], folded, caseFold).Holds;
                at = close;
                kept = 0;
            }
            else
            {
                matched |= folded == current;
            }

            previous = kept;
            at++;
        }

        return matched != negated;
    }

    /// <summary>Whether <paramref name="name"/> is a class git knows, and whether <paramref name="folded"/> is in it, as git weighs it.</summary>
    private static (bool Known, bool Holds) Named(ReadOnlySpan<byte> name, byte folded, bool caseFold)
    {
        var c = (char)folded;

        return name switch
        {
            _ when name.SequenceEqual("alnum"u8) => (true, char.IsAsciiLetterOrDigit(c)),
            _ when name.SequenceEqual("alpha"u8) => (true, char.IsAsciiLetter(c)),
            _ when name.SequenceEqual("blank"u8) => (true, c is ' ' or '\t'),
            _ when name.SequenceEqual("cntrl"u8) => (true, c < 32 || c == 127),
            _ when name.SequenceEqual("digit"u8) => (true, char.IsAsciiDigit(c)),
            _ when name.SequenceEqual("graph"u8) => (true, c > 32 && c < 127),
            _ when name.SequenceEqual("lower"u8) => (true, char.IsAsciiLetterLower(c)),
            _ when name.SequenceEqual("print"u8) => (true, c >= 32 && c < 127),
            _ when name.SequenceEqual("punct"u8) => (true, c > 32 && c < 127 && !char.IsAsciiLetterOrDigit(c)),
            _ when name.SequenceEqual("space"u8) => (true, c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r'),
            _ when name.SequenceEqual("upper"u8) => (true, char.IsAsciiLetterUpper(c) || (caseFold && char.IsAsciiLetterLower(c))),
            _ when name.SequenceEqual("xdigit"u8) => (true, char.IsAsciiHexDigit(c)),
            _ => (false, false),
        };
    }

    /// <summary>The byte lower-cased where it is an ASCII capital, as git folds one.</summary>
    private static byte Lower(byte value) => value is >= (byte)'A' and <= (byte)'Z' ? (byte)(value + 32) : value;

    /// <summary>One token of a pattern.</summary>
    private readonly record struct Token(TokenKind Kind)
    {
        /// <summary>The byte a <see cref="TokenKind.Byte"/> compares, folded where the pattern is.</summary>
        public byte Byte { get; init; }

        /// <summary>The body of a <see cref="TokenKind.Set"/>, between its brackets.</summary>
        public byte[] Set { get; init; } = [];
    }

    /// <summary>What a token matches.</summary>
    private enum TokenKind
    {
        /// <summary>One byte, as itself.</summary>
        Byte,

        /// <summary>One byte but a slash: <c>?</c>.</summary>
        One,

        /// <summary>One byte of a set but a slash: <c>[...]</c>.</summary>
        Set,

        /// <summary>Any run of bytes holding no slash: <c>*</c>, or a <c>**</c> that is no whole name.</summary>
        Star,

        /// <summary>Any run of bytes at all: a <c>**</c> at the end, after a slash or at the start.</summary>
        Stars,

        /// <summary>Where a <c>**/</c> begins: it matches nothing from here, or a run that ends at a slash.</summary>
        DirectoriesStart,

        /// <summary>The run of a <c>**/</c>: any bytes, until a slash that ends it.</summary>
        Directories,
    }
}
