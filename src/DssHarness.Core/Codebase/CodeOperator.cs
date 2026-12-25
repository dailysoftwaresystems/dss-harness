namespace DssHarness.Core.Codebase;

/// <summary>
/// An operator a written symbol names, whatever white space its writer left before its sign: <c>Vec::operator==</c>,
/// <c>Money.operator +</c>, <c>Box.operator []=</c>, a conversion (<c>explicit operator int</c>), C++'s <c>operator new[]</c>.
/// Each language's implementation names one in its own spacing - C# with a blank before its sign, C++ and Dart with none - and a
/// source writes either, so an operator is compared and looked for by its name without white space. The one owner of where an
/// operator's name ends, its parameters after it: <c>operator()(int)</c> is the operator <c>operator()</c>, and
/// <c>operator(int)</c> is a function of that name.
/// </summary>
/// <param name="Word">Where the word <c>operator</c> stands in the symbol.</param>
/// <param name="End">Where its name ends: the symbol's end, or where its parameters begin.</param>
/// <param name="Name">Its name, from that word on, as the symbol writes it: <c>operator==</c>, <c>operator new[]</c>.</param>
internal readonly record struct CodeOperator(int Word, int End, string Name)
{
    /// <summary>The word every operator's name begins with, in each language that declares one.</summary>
    internal const string Keyword = "operator";

    /// <summary>Its name with no white space in it, which every spelling of one operator shares.</summary>
    public string Key => Tight(Name);

    /// <summary>The signs an operator is declared by in C#, C++ and Dart, each before every one it begins with.</summary>
    private static readonly string[] Signs =
    [
        ">>>=",
        "<=>", "<<=", ">>=", ">>>", "->*", "[]=",
        "==", "!=", "<=", ">=", "&&", "||", "++", "--", "+=", "-=", "*=", "/=", "%=", "^=", "&=", "|=", "<<", ">>", "->", "~/", "()", "[]",
        "+", "-", "*", "/", "%", "^", "&", "|", "~", "!", "=", "<", ">", ",",
    ];

    /// <summary>The characters every sign is written of, each once: what a sign's end is read by.</summary>
    internal static string SignCharacters { get; } = string.Concat(Signs.SelectMany(sign => sign).Distinct());

    /// <summary>
    /// The operator <paramref name="symbol"/> names, the last the word is written of: the word alone, beginning the symbol or a
    /// place of it, and a sign with nothing but parameters after it, a literal's suffix (<c>operator""_km</c>), or a name - a
    /// conversion's type, <c>new</c>, <c>checked</c>; null where it names none.
    /// </summary>
    /// <param name="symbol">A symbol, as a person, an agent or the graph writes one.</param>
    public static CodeOperator? In(string symbol)
    {
        for (var word = symbol.LastIndexOf(Keyword, StringComparison.Ordinal); word >= 0; word = word == 0 ? -1 : symbol.LastIndexOf(Keyword, word - 1, StringComparison.Ordinal))
        {
            var past = word + Keyword.Length;

            if ((word > 0 && !(symbol[word - 1] is '.' or ':' or '\\' or '/' or '#' || char.IsWhiteSpace(symbol[word - 1]))) || NameEnd(symbol, past) is not { } end)
            {
                continue;
            }

            return new CodeOperator(word, end, symbol[word..end]);
        }

        return null;
    }

    /// <summary>Whether <paramref name="sign"/>, with <paramref name="next"/> right after it, is the start of a longer sign: <c>operator=</c> is not what <c>operator==</c> writes.</summary>
    public static bool GoesOn(string sign, char next)
        => Signs.Any(longer => longer.Length > sign.Length && longer.StartsWith(sign, StringComparison.Ordinal) && longer[sign.Length] == next);

    /// <summary>The sign the operator's name <paramref name="name"/> ends with, white space within it left out; empty where it ends with none: a conversion's, a literal's suffix's.</summary>
    /// <param name="name">An operator's name, from the word <c>operator</c> on.</param>
    internal static string EndSign(string name)
    {
        var tight = Tight(name);
        return tight[(tight.AsSpan().LastIndexOfAnyExcept(Signed) + 1)..];
    }

    /// <summary>The characters an operator's sign is written of (<see cref="SignCharacters"/>).</summary>
    private static readonly System.Buffers.SearchValues<char> Signed = System.Buffers.SearchValues.Create(SignCharacters);

    /// <summary><paramref name="text"/> with no white space in it.</summary>
    internal static string Tight(string text) => string.Concat(text.Where(character => !char.IsWhiteSpace(character)));

    /// <summary>Where the name of the operator whose word ends at <paramref name="past"/> ends; null where what follows names none.</summary>
    private static int? NameEnd(string symbol, int past)
    {
        var at = past;

        for (; at < symbol.Length && char.IsWhiteSpace(symbol[at]); at++)
        {
        }

        if (at == symbol.Length || (at == past && CodebaseGraphQueries.WordCharacter(symbol[at])))
        {
            return null;
        }

        if (Signs.FirstOrDefault(sign => symbol.AsSpan(at).StartsWith(sign, StringComparison.Ordinal)) is { } found)
        {
            var end = at + found.Length;
            var after = symbol.AsSpan(end).TrimStart();

            return after.IsEmpty || after[0] == '(' ? end : null;
        }

        return CodebaseGraphQueries.WordCharacter(symbol[at]) || symbol.AsSpan(at).StartsWith("\"\"", StringComparison.Ordinal)
            ? symbol.IndexOf('(', at) is >= 0 and var parameters ? symbol[..parameters].TrimEnd().Length : symbol.Length
            : null;
    }
}
