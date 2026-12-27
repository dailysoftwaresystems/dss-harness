using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The chains of names a Python file writes, by where each begins - <c>cart.add(1).total</c> is one, of <c>cart</c>, <c>add</c> and
/// <c>total</c> - which is the one place mypy says of every reference of a chain (<see cref="MypyReference"/>): its line, and its
/// column in bytes of UTF-8. A chain's answers come in its order, so each name is given its own by its turn, and only where they
/// are as many as the chain says: one for each name after the first, and one for the first where it names something of a module.
/// </summary>
internal sealed class PythonChains
{
    /// <summary>The words an expression's first name is never; a bracket after one opens a group, and calls nothing.</summary>
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "and", "as", "assert", "async", "await", "break", "class", "continue", "def", "del", "elif", "else", "except", "finally", "for", "from", "global", "if",
        "import", "in", "is", "lambda", "nonlocal", "not", "or", "pass", "raise", "return", "try", "while", "with", "yield",
    };

    private readonly Dictionary<(int Line, int Column), Chain> _chains = [];

    /// <summary>The lines that hold more than ASCII.</summary>
    private readonly HashSet<int> _wide = [];

    private PythonChains()
    {
    }

    /// <summary>The chains of <paramref name="text"/>, those of the code its formatted strings hold among them. A step a token, and one a character for the places.</summary>
    /// <param name="text">The file's text.</param>
    public static PythonChains Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var source = CodeText.Of(text);
        var chains = new Dictionary<long, Chain>();
        var whole = PythonLexer.Scan(source);
        var open = new Stack<InterpolatedText>([whole]);

        while (open.TryPop(out var scanned))
        {
            Read(scanned.Scan, chains);

            foreach (var (start, end) in scanned.Interpolations.Values.SelectMany(holes => holes))
            {
                open.Push(PythonLexer.Scan(source, start, end, whole.Lines, whole.Closes));
            }
        }

        // Where each begins, by one walk of the text: a line ends as Python ends one.
        var found = new PythonChains();
        var (line, column, at) = (1, 0, 0);

        foreach (var (start, chain) in chains.OrderBy(chain => chain.Key).Append(new(text.Length, null!)))
        {
            for (; at < start; at++)
            {
                Work.Step();
                var character = text[at];

                if (character == '\n' || (character == '\r' && (at + 1 >= text.Length || text[at + 1] != '\n')))
                {
                    (line, column) = (line + 1, 0);
                    continue;
                }

                if (character >= 0x80)
                {
                    found._wide.Add(line);
                }

                // A pair of surrogates is one character of four bytes, two for each.
                column += character < 0x80 ? 1 : character < 0x800 || char.IsSurrogate(character) ? 2 : 3;
            }

            if (chain is not null)
            {
                found._chains[(line, column)] = chain;
            }
        }

        return found;
    }

    /// <summary>
    /// What <paramref name="references"/> say of each name of the chains, by where the name begins in the text, counted from 0 in
    /// UTF-16; and the names of each chain mypy's answers cannot be given to, as they are not as many as its names or its line is
    /// one no column of is known. A name mypy said nothing of is in neither.
    /// </summary>
    /// <param name="references">A file's references, in mypy's order.</param>
    /// <param name="bytes">Whether a column counts bytes on every line; else on the lines that hold nothing but ASCII alone.</param>
    public (IReadOnlyDictionary<long, string> Told, IReadOnlySet<long> Unfit) Told(IReadOnlyList<MypyReference> references, bool bytes = true)
    {
        ArgumentNullException.ThrowIfNull(references);
        var answers = new Dictionary<(int, int), List<MypyReference>>();

        foreach (var reference in references)
        {
            Work.Step();
            var place = (reference.Line, reference.Column);
            (answers.TryGetValue(place, out var held) ? held : answers[place] = []).Add(reference);
        }

        var told = new Dictionary<long, string>();
        var unfit = new HashSet<long>();

        if (!bytes)
        {
            unfit.UnionWith(_chains.Where(chain => _wide.Contains(chain.Key.Line)).SelectMany(chain => Work.Each(chain.Value.Names)).Select(name => name.At));
        }

        foreach (var (place, held) in answers)
        {
            if ((!bytes && _wide.Contains(place.Item1)) || !_chains.TryGetValue(place, out var chain))
            {
                continue;
            }

            // The first name's own answer is there or not. Where the answers may be read either way, only what both say is told.
            var with = Turns(chain, held, 0);
            var without = chain.Headless ? null : Turns(chain, held, 1);

            if (with is null && without is null)
            {
                unfit.UnionWith(Work.Each(chain.Names).Select(name => name.At));
            }

            foreach (var (at, target) in with ?? without ?? [])
            {
                if (with is null || without is null || (without.TryGetValue(at, out var other) && other == target))
                {
                    told[at] = target;
                }
                else
                {
                    unfit.Add(at);
                }
            }
        }

        return (told, unfit);
    }

    /// <summary>Whether the line <paramref name="line"/> holds a character that is not ASCII.</summary>
    /// <param name="line">A line, from 1.</param>
    public bool IsWide(int line) => _wide.Contains(line);

    /// <summary>
    /// The names <paramref name="text"/> writes to the one that begins at <paramref name="at"/>, joined by dots, on its line - of a
    /// type expression, or a string that is one; null where they do not begin with a name there.
    /// </summary>
    /// <param name="text">A file's text.</param>
    /// <param name="at">Where the last name begins.</param>
    public static string? WrittenTo(string text, int at)
    {
        ArgumentNullException.ThrowIfNull(text);

        var end = at;

        for (; end < text.Length && Named(text[end]); end++)
        {
            Work.Step();
        }

        var names = new Stack<string>([text[at..end]]);

        while (true)
        {
            Work.Step();
            var before = Blank(at);

            if (before == 0 || text[before - 1] != '.')
            {
                return names.Peek().Length == 0 ? null : string.Join('.', names);
            }

            (end, at) = (Blank(before - 1), 0);

            for (at = end; at > 0 && Named(text[at - 1]); at--)
            {
                Work.Step();
            }

            if (at == end)
            {
                return null;
            }

            names.Push(text[at..end]);
        }

        static bool Named(char character) => char.IsLetterOrDigit(character) || character == '_' || char.IsSurrogate(character);

        // The place past the blanks before a place.
        int Blank(int from)
        {
            while (from > 0 && text[from - 1] is ' ' or '\t')
            {
                Work.Step();
                from--;
            }

            return from;
        }
    }

    /// <summary>
    /// <paramref name="held"/> given to the names of <paramref name="chain"/> after the first <paramref name="skipped"/>, each its
    /// own by its turn, by where the name begins; null where they do not fit: they are not as many as those names - or as many
    /// again, the same, for a chain mypy walked more than once - or one it does not know is written by another name.
    /// </summary>
    private static Dictionary<long, string>? Turns(Chain chain, List<MypyReference> held, int skipped)
    {
        var names = chain.Names.Skip(skipped).ToList();

        if (names.Count == 0 || held.Count % names.Count != 0)
        {
            return null;
        }

        var turns = new Dictionary<long, string>();

        foreach (var (at, answer) in held.Index())
        {
            Work.Step();
            var name = names[at % names.Count];
            var member = chain.Headless || skipped > 0 || at % names.Count > 0;

            // A name whose value mypy does not know is written by its own name; any other may be known by the name it was first given.
            if (answer != held[at % names.Count] || (!answer.Bound && (!member || answer.Name != name.Text)))
            {
                return null;
            }

            turns[name.At] = answer.Target;
        }

        return turns;
    }

    /// <summary>Reads the chains of <paramref name="scan"/> into <paramref name="chains"/>, by where each begins.</summary>
    private static void Read(ScannedText scan, Dictionary<long, Chain> chains)
    {
        // The chain a dot or a bracket goes on; and for each bracket open, the chain it goes on, or the one its group is.
        Chain? current = null;
        var open = new Stack<Chain?>();
        var (dotted, line) = (false, 0);

        for (var at = 0; at < scan.Count; at++)
        {
            Work.Step();
            var token = scan[at];

            // A statement of its own begins on a line of its own, whatever stands on the one before it.
            if (open.Count == 0 && token.Line != line && !scan.Is(at, "."))
            {
                current = null;
            }

            line = token.EndLine;

            switch (token.Kind)
            {
                case ScanTokenKind.Name when dotted:
                    // super().f is no reference of mypy's: the first name after it has no answer.
                    if (current is { Super: true } first && !first.Passed)
                    {
                        first.Passed = true;
                    }
                    else
                    {
                        current?.Names.Add((scan.Text(at), token.Start));
                    }

                    break;

                case ScanTokenKind.Name when Words.Contains(scan.Text(at)):
                    current = null;
                    break;

                case ScanTokenKind.Name:
                    var name = scan.Text(at);
                    current = Begun(token.Start);
                    current.Names.Add((name, token.Start));
                    current.Super = name == "super" && scan.Is(at + 1, "(");
                    break;

                case ScanTokenKind.Text when at > 0 && scan[at - 1].Kind == ScanTokenKind.Text && current is not null:
                    // Strings side by side are one.
                    break;

                case ScanTokenKind.Text or ScanTokenKind.Number:
                    current = Begun(token.Start);
                    current.Headless = true;
                    break;

                case ScanTokenKind.Punctuation when scan.Is(at, "(") || scan.Is(at, "["):
                    open.Push(current ?? Group(token.Start));
                    current = null;
                    break;

                case ScanTokenKind.Punctuation when scan.Is(at, "{"):
                    open.Push(Group(token.Start));
                    current = null;
                    break;

                case ScanTokenKind.Punctuation when scan.Is(at, ")") || scan.Is(at, "]") || scan.Is(at, "}"):
                    current = open.TryPop(out var held) ? held : null;
                    break;

                case ScanTokenKind.Punctuation when scan.Is(at, "."):
                    break;

                default:
                    current = null;
                    break;
            }

            dotted = scan.Is(at, ".") && current is not null;
        }

        Chain Group(long start)
        {
            var group = Begun(start);
            group.Headless = true;
            return group;
        }

        Chain Begun(long start) => chains.TryGetValue(start, out var chain) ? chain : chains[start] = new Chain();
    }

    /// <summary>The names of one chain, in its order.</summary>
    private sealed class Chain
    {
        /// <summary>The names, each with where it begins; those after a dot alone where the chain begins with no name.</summary>
        public List<(string Text, long At)> Names { get; } = [];

        /// <summary>Whether it begins with what is no name: a string, a group.</summary>
        public bool Headless { get; set; }

        /// <summary>Whether it begins with a call of <c>super</c>.</summary>
        public bool Super { get; set; }

        /// <summary>Whether the first name after the call of <c>super</c> was passed.</summary>
        public bool Passed { get; set; }
    }
}
