namespace DssHarness.Core.Codebase;

/// <summary>
/// How a language compares the names its source declares: each as it is written, or - of the kinds of declaration it says - by
/// its fold: without regard to case, as SQL compares an identifier and MSBuild a property's name - a key in the scope a
/// <c>PropertyGroup</c> is; without regard to the case of the letters A to Z alone, as PHP compares a class's, a function's or a
/// method's name (<see cref="OfAsciiLetters"/>); or as Nim
/// compares an identifier, its first character as it is written, the rest without regard to case and an underscore within it
/// left out (<see cref="Styled"/>). Each language's reading holds its own, of each file it reads (<see cref="ICodeGraphExtractor.NameCaseOf"/>, the
/// fallback's that of a language no implementation reads), and every comparison of such a name reads
/// it: which of a file's declarations a written name names (<see cref="CodebaseGraphQueries.FileDeclarations"/>), which the
/// graph's naming finds by its language's rule, which declarations the link finds a key by (<see cref="CodeGraphLinker"/>'s
/// table of the keys a fold compares, by <see cref="Key"/>), and what a file's text is searched for where the graph does not tell
/// (<see cref="GraphSitesSearch.ComparedAs"/>) - each name and each text by this one fold (<see cref="Fold(string)"/>,
/// <see cref="Fold(char, bool)"/>, <see cref="Drops"/>).
/// </summary>
public sealed class NameCase
{
    private readonly Func<string, string?, string?, bool>? _caseless;

    /// <summary>Whether the fold is Nim's: a name's first character as it is written, and an underscore within it left out.</summary>
    private readonly bool _styled;

    /// <summary>Whether the fold lowers the letters A to Z alone, every other character as it is written, as PHP's does.</summary>
    private readonly bool _ascii;

    private NameCase(Func<string, string?, string?, bool>? caseless, bool styled = false, bool ascii = false)
    {
        (_caseless, _styled, _ascii) = (caseless, styled, ascii);
        Comparer = new FoldComparer(this);
    }

    /// <summary>
    /// Names compared by this fold (<see cref="Fold(string)"/>): two folded alike are one, and hash alike - what a table a
    /// language's reading keys by the names it looks up is made with, so the table holds the language's one rule. Each comparison
    /// reads the names once, folding each character where it stands, in time linear in them; nothing is copied.
    /// </summary>
    public IEqualityComparer<string> Comparer { get; }

    /// <summary>Every name compared as it is written.</summary>
    public static NameCase Exact { get; } = new(null);

    /// <summary>Every name compared without regard to case: a language whose every identifier is, as SQL's are.</summary>
    public static NameCase Caseless { get; } = new((_, _, _) => true);

    /// <summary>
    /// Every name compared as Nim compares an identifier: its first character as it is written, every other without regard to
    /// case, and an underscore within it left out - <c>fooBar</c>, <c>foo_bar</c> and <c>foobar</c> one name, <c>FooBar</c>
    /// another.
    /// </summary>
    public static NameCase Styled { get; } = new((_, _, _) => true, styled: true);

    /// <summary>The names of the kinds of declaration <paramref name="caseless"/> takes compared without regard to case; every other as it is written.</summary>
    /// <param name="caseless">
    /// Of a declaration's kind, the kind within it and the scope it is declared in (<see cref="GraphCard.Kind"/>,
    /// <see cref="GraphCard.SubKind"/>, <see cref="ExtractNode.Scope"/>), whether its name is.
    /// </param>
    public static NameCase Of(Func<string, string?, string?, bool> caseless)
    {
        ArgumentNullException.ThrowIfNull(caseless);
        return new(caseless);
    }

    /// <summary>
    /// The names of the kinds of declaration <paramref name="caseless"/> takes compared without regard to the case of the letters
    /// A to Z alone, every other character as it is written - as PHP compares a class's, a function's or a method's name, so
    /// <c>Apfel</c> and <c>apfel</c> are one name and <c>&#196;pfel</c> and <c>&#228;pfel</c> two; every other name as it is written.
    /// </summary>
    /// <param name="caseless">
    /// Of a declaration's kind, the kind within it and the scope it is declared in (<see cref="GraphCard.Kind"/>,
    /// <see cref="GraphCard.SubKind"/>, <see cref="ExtractNode.Scope"/>), whether its name is.
    /// </param>
    public static NameCase OfAsciiLetters(Func<string, string?, string?, bool> caseless)
    {
        ArgumentNullException.ThrowIfNull(caseless);
        return new(caseless, ascii: true);
    }

    /// <summary>
    /// This rule, of a file whose reading declares each name it makes in <paramref name="scope"/> without saying so on the
    /// node: a declaration that says no scope of its own is read as one of <paramref name="scope"/> - as a <c>.props</c> or a
    /// <c>.targets</c>'s XML reading makes a key of each child of a <c>PropertyGroup</c> alone, which MSBuild reads as a
    /// property, and which the link keeps in no scope, so no code's scope of that name
    /// holds it.
    /// </summary>
    /// <param name="scope">The scope every declaration of the file is read as declared in.</param>
    public NameCase Within(string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);

        var caseless = _caseless;
        return caseless is null ? this : new((kind, subKind, declared) => caseless(kind, subKind, declared ?? scope), _styled, _ascii);
    }

    /// <summary>
    /// Whether the name of a declaration of <paramref name="kind"/> and <paramref name="subKind"/>, declared in
    /// <paramref name="scope"/>, is compared by the fold rather than as it is written.
    /// </summary>
    /// <param name="kind">The declaration's kind.</param>
    /// <param name="subKind">Its kind within it; null where it has none.</param>
    /// <param name="scope">The scope it is declared in, by its qualified name (<see cref="ExtractNode.Scope"/>); null where it says none.</param>
    public bool IgnoresCaseOf(string kind, string? subKind, string? scope)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return _caseless?.Invoke(kind, subKind, scope) ?? false;
    }

    /// <summary>
    /// Whether some name is compared by the fold: a text, which says of no name it holds what it declares, is then searched so -
    /// a name it holds otherwise written may be one its language takes for the name sought, and a text that may still declare a
    /// name is never told it does not.
    /// </summary>
    public bool IgnoresAny => _caseless is not null;

    /// <summary>
    /// What a text of the file <paramref name="path"/> is searched by, as its name says what it is: the case of the reading
    /// that claims it, of that file (<see cref="ICodeGraphExtractor.NameCaseOf"/>) - of those that do, one whose some name
    /// ignores case - and, of a file no implementation claims, that of the
    /// language its name says it is code of, or, of one whose name says none, what its first line says runs it - never a snapshot's - where its text
    /// is given (the fallback's, <see cref="CodeGraphExtractors.Fallback"/>); each name as it is written where none says.
    /// </summary>
    /// <param name="path">The file, relative to the tree's root.</param>
    /// <param name="text">The file's text, its first line read for what runs it; null where it is not read.</param>
    public static NameCase OfFile(string path, CodeText? text = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        var claimants = CodeGraphExtractors.OfThisBuild.ClaimantsOf(path);

        return claimants.Count == 0 ? CodeGraphExtractors.OfThisBuild.Fallback.NameCaseOf(path, text)
            : claimants.Select(claimant => claimant.Extractor.NameCaseOf(path)).FirstOrDefault(names => names.IgnoresAny) ?? Exact;
    }

    /// <summary>
    /// Whether the fold leaves out <paramref name="character"/>, which a word character stands before or not as
    /// <paramref name="inWord"/> says: Nim's underscore within a name; no character of any other fold, which keeps each where it
    /// stands. What it leaves out of a name it leaves out of a text alike, so a word's edges are where they were - the character
    /// before a left out one and after it are word characters both.
    /// </summary>
    /// <param name="character">The character.</param>
    /// <param name="inWord">Whether the character before it is a word character (<see cref="CodebaseGraphQueries.WordCharacter"/>).</param>
    public bool Drops(char character, bool inWord) => _styled && inWord && character == '_';

    /// <summary>
    /// The fold of <paramref name="character"/>, which a word character stands before or not as <paramref name="inWord"/> says,
    /// where the fold keeps it: its lower case, invariantly - but, of Nim's, a name's first character, as it is written, and, of
    /// PHP's, the lower case of a letter A to Z alone, every other character as it is written.
    /// </summary>
    /// <param name="character">The character.</param>
    /// <param name="inWord">Whether the character before it is a word character (<see cref="CodebaseGraphQueries.WordCharacter"/>).</param>
    public char Fold(char character, bool inWord)
        => _ascii ? char.IsAsciiLetterUpper(character) ? (char)(character | 0x20) : character
            : _styled && !inWord ? character : char.ToLowerInvariant(character);

    /// <summary>
    /// Whether the fold leaves out some character (<see cref="Drops"/>), Nim's underscore within a name: a text seen by it then
    /// holds no character at such a place (<see cref="FoldedText{T}"/>).
    /// </summary>
    public bool LeavesOut => _styled;

    /// <summary>
    /// Folds <paramref name="characters"/> where they stand, each by the one written before it (<see cref="Fold(char, bool)"/>),
    /// those the fold leaves out (<see cref="Drops"/>) left out and the rest moved up over them: how many it keeps, and, where
    /// <paramref name="places"/> is asked, the place of each it keeps, said in it in order. Read once, in time linear in the run.
    /// </summary>
    /// <param name="characters">A run of a text, as it is written.</param>
    /// <param name="inWord">Whether a word character is written before its first; then whether one is written last of it, for the run after it.</param>
    /// <param name="places">Where the place of each character it keeps is said; empty where none is asked.</param>
    /// <param name="first">The place of the run's first character.</param>
    internal int Fold(Span<char> characters, ref bool inWord, Span<long> places, long first)
    {
        var kept = 0;

        for (var at = 0; at < characters.Length; at++)
        {
            var character = characters[at];

            if (!Drops(character, inWord))
            {
                if (!places.IsEmpty)
                {
                    places[kept] = first + at;
                }

                characters[kept++] = Fold(character, inWord);
            }

            inWord = CodebaseGraphQueries.WordCharacter(character);
        }

        return kept;
    }

    /// <summary>
    /// <paramref name="name"/> folded: each character the fold keeps folded (<see cref="Fold(char, bool)"/>), what it leaves out
    /// (<see cref="Drops"/>) left out, its first character read as one no word character stands before - read once, in time
    /// linear in it.
    /// </summary>
    /// <param name="name">The name, or a form a source writes it in.</param>
    public string Fold(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var folded = new char[name.Length];
        var count = 0;
        var inWord = false;

        foreach (var character in name)
        {
            if (!Drops(character, inWord))
            {
                folded[count++] = Fold(character, inWord);
            }

            inWord = CodebaseGraphQueries.WordCharacter(character);
        }

        return new string(folded, 0, count);
    }

    /// <summary>
    /// What every fold makes of <paramref name="name"/> alike - its lower case, invariantly, each underscore left out - so names
    /// any fold takes for one are one by it: what a written name's declarations are looked up by, each then compared by its own
    /// language's rule.
    /// </summary>
    /// <param name="name">The name.</param>
    public static string Key(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var key = new char[name.Length];
        var count = 0;

        foreach (var character in name)
        {
            if (character != '_')
            {
                key[count++] = char.ToLowerInvariant(character);
            }
        }

        return new string(key, 0, count);
    }

    /// <summary>Whether <paramref name="held"/> and <paramref name="asked"/> are one name by the fold: written alike, or each folded alike (<see cref="Fold(string)"/>).</summary>
    /// <param name="held">A name a declaration is spelt by, or a place of it.</param>
    /// <param name="asked">A name as it is written, or the place of it compared with <paramref name="held"/>.</param>
    public bool Same(ReadOnlySpan<char> held, ReadOnlySpan<char> asked)
        => held.SequenceEqual(asked) || Fold(held.ToString()) == Fold(asked.ToString());

    /// <summary>
    /// The next character <paramref name="name"/> holds from <paramref name="at"/> on that the fold keeps, folded
    /// (<see cref="Fold(char, bool)"/>), what it leaves out (<see cref="Drops"/>) stepped over; -1 past its end.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="at">Where to read on from; then the place after the character answered.</param>
    /// <param name="inWord">Whether a word character stands before <paramref name="at"/>; then before the place after.</param>
    private int NextKept(string name, ref int at, ref bool inWord)
    {
        while (at < name.Length)
        {
            var character = name[at++];
            var dropped = Drops(character, inWord);
            var folded = Fold(character, inWord);
            inWord = CodebaseGraphQueries.WordCharacter(character);

            if (!dropped)
            {
                return folded;
            }
        }

        return -1;
    }

    /// <summary>Names compared by a fold, each character folded where it stands (<see cref="Comparer"/>).</summary>
    /// <param name="names">The fold.</param>
    private sealed class FoldComparer(NameCase names) : IEqualityComparer<string>
    {
        /// <inheritdoc/>
        public bool Equals(string? x, string? y)
        {
            if (x is null || y is null)
            {
                return x is null && y is null;
            }

            int left = 0, right = 0;
            bool leftInWord = false, rightInWord = false;

            while (true)
            {
                var held = names.NextKept(x, ref left, ref leftInWord);

                if (held != names.NextKept(y, ref right, ref rightInWord))
                {
                    return false;
                }

                if (held < 0)
                {
                    return true;
                }
            }
        }

        /// <inheritdoc/>
        public int GetHashCode(string name)
        {
            ArgumentNullException.ThrowIfNull(name);

            var hash = new HashCode();
            var at = 0;
            var inWord = false;

            for (var kept = names.NextKept(name, ref at, ref inWord); kept >= 0; kept = names.NextKept(name, ref at, ref inWord))
            {
                hash.Add(kept);
            }

            return hash.ToHashCode();
        }
    }
}
