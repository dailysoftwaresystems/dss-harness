namespace DssHarness.Core.Codebase.Languages.Scanning;

/// <summary>
/// A text a language's lexer has cut into tokens, with its comments apart and every bracket matched: what the structural
/// scanner's languages read their declarations from. The core of the scanner - the matching of brackets over the
/// tokens, the reading of a call and the frame declarations are walked by - knows no language; each one's lexer says
/// what a token is, and its reader what a declaration is.
/// </summary>
/// <remarks>
/// Both branches of a conditional are tokens alike, since the scanner reads every branch. A bracket opened in one
/// branch and closed after the conditional ends - <c>void f(int a) {</c> under <c>#if</c>, <c>void f(int a, int b) {</c>
/// under <c>#else</c>, one body after <c>#endif</c> - is matched as though each branch had been taken alone: each branch
/// begins where the conditional began, and after it the brackets the branches left open at one depth are one, the
/// first branch's, closed by the same bracket - what the group holds is what each branch writes after its own opener,
/// the head another branch repeats before its opener none of it (<see cref="Inside"/>). A brace the first branch leaves
/// open stays open though another leaves none - <c>extern "C" {</c> under a conditional of its own, closed under
/// another - but a parenthesis or a square bracket stays open only where every branch leaves one at that depth, a
/// conditional with no alternative having an empty one; every other bracket a branch leaves open is stranded
/// (<see cref="IsStranded"/>): it matches nothing and holds nothing, so text a branch leaves unbalanced never runs on
/// over the rest of the file.
/// </remarks>
internal sealed class ScannedText
{
    private readonly int[] _match;
    private readonly bool[] _stranded;
    private readonly string? _closer;

    /// <summary>
    /// For each opener joined to others - one written under each branch of a conditional - the heads the other branches
    /// write before theirs: from the directive each begins at to its own opener, in order.
    /// </summary>
    private readonly Dictionary<int, List<(int Start, int End)>> _heads;

    /// <summary>Scans <paramref name="tokens"/> of <paramref name="source"/>, matching their brackets.</summary>
    /// <param name="source">The text.</param>
    /// <param name="tokens">Its tokens, in order.</param>
    /// <param name="comments">Its comments, in order.</param>
    /// <param name="closer">A token that ends a statement as a <c>;</c> does, where the language has one - PHP's <c>?&gt;</c>.</param>
    /// <param name="literals">Its string literals, by where each token begins, as its lexer read them (<see cref="ScanLexing.Literals"/>).</param>
    public ScannedText(CodeText source, IReadOnlyList<ScanToken> tokens, IReadOnlyList<ScanComment> comments, string? closer = null, IReadOnlyDictionary<long, ScanLiteral>? literals = null)
    {
        _closer = closer;
        _literals = literals ?? new Dictionary<long, ScanLiteral>();
        Source = source;
        Tokens = tokens;
        Comments = comments;
        (_match, _stranded, _heads) = Matched(source, tokens);
        Stranded = [.. Enumerable.Range(0, tokens.Count).Where(at => _stranded[at])];
    }

    private readonly IReadOnlyDictionary<long, ScanLiteral> _literals;

    /// <summary>
    /// The constant parts of the string literal <paramref name="token"/> is, each decoded with the line it begins on: a
    /// plain string's one value, an interpolated one's parts between its holes, a markup element's attribute strings;
    /// none of a token that is no string - a character literal, a regular expression, a directive.
    /// </summary>
    public IEnumerable<(string Value, int Line)> LiteralParts(ScanToken token)
        => token.Kind == ScanTokenKind.Text && _literals.TryGetValue(token.Start, out var literal) ? literal.Values(Source) : [];

    /// <summary>
    /// The constant parts of the string literal <paramref name="token"/> is, each decoded with the line it begins on and the lines its
    /// refused escapes stand on (<see cref="ScanLiteralValue"/>) - what a reader that marks a refusal, as Python's does, reads a
    /// literal by; none of a token that is no string.
    /// </summary>
    public IEnumerable<ScanLiteralValue> LiteralValues(ScanToken token)
        => token.Kind == ScanTokenKind.Text && _literals.TryGetValue(token.Start, out var literal) ? literal.Reads(Source) : [];

    /// <summary>
    /// The constant parts of the string literal <paramref name="token"/> is, each decoded with where it begins in the text,
    /// so that the code it holds between them is placed among them; <see langword="null"/> of a token that is no string,
    /// and of markup, which holds strings and is none.
    /// </summary>
    public IReadOnlyList<(string Value, long Start)>? StringParts(ScanToken token)
        => IsString(token) && _literals[token.Start] is var literal
            ? [.. literal.Parts.Zip(literal.Values(Source), (part, read) => (read.Value, part.Start))]
            : null;

    /// <summary>Whether <paramref name="token"/> is a string literal, and no markup (<see cref="StringParts"/>).</summary>
    public bool IsString(ScanToken token) => token.Kind == ScanTokenKind.Text && _literals.TryGetValue(token.Start, out var literal) && !literal.Markup;

    /// <summary>
    /// Each string the markup <paramref name="token"/> holds - a JSX element's attribute values - decoded, with the name of the
    /// attribute it is the value of as its lexer read the tag (<see cref="ScanLiteral.Names"/>, written as the text writes it -
    /// <c>className</c>, <c>data-id</c> - and empty where no name and <c>=</c> stand before it), where the string is written,
    /// past its quote and before it, and its line; none of a token that is no markup.
    /// </summary>
    public IEnumerable<(string Name, string Value, long Start, long End, int Line)> MarkupStrings(ScanToken token)
        => token.Kind == ScanTokenKind.Text && _literals.TryGetValue(token.Start, out var literal) && literal.Markup
            ? literal.Parts.Select((part, at) => (
                literal.Names is { } names && at < names.Count ? Source.Slice(names[at].Start, names[at].End) : string.Empty,
                ScanLiteral.Decode(Source, part.Start, part.End, literal.Escapes, 0, lineStart: false),
                part.Start,
                part.End,
                part.Line))
            : [];

    /// <summary>
    /// The value of the string literal at <paramref name="at"/>, decoded, where it is one string with no holes - what an
    /// import, an include or a directive names; <see langword="null"/> where the token is no such string.
    /// </summary>
    public string? Value(int at)
        => at >= 0 && at < Tokens.Count && Tokens[at].Kind == ScanTokenKind.Text && _literals.TryGetValue(Tokens[at].Start, out var literal) ? literal.Whole(Source) : null;

    /// <summary>Whether the token at <paramref name="at"/> is a string literal whose closer never came: its line or the text ended first (<see cref="ScanLiteral.LeftOpen"/>).</summary>
    public bool LeftOpen(int at)
        => at >= 0 && at < Tokens.Count && Tokens[at].Kind == ScanTokenKind.Text && _literals.TryGetValue(Tokens[at].Start, out var literal) && literal.LeftOpen;

    /// <summary>The indices of the brackets a conditional's branch left open that stand for none after it, in order.</summary>
    public IReadOnlyList<int> Stranded { get; }

    /// <summary>The text.</summary>
    public CodeText Source { get; }

    /// <summary>Its tokens, in order.</summary>
    public IReadOnlyList<ScanToken> Tokens { get; }

    /// <summary>Its comments, in order.</summary>
    public IReadOnlyList<ScanComment> Comments { get; }

    /// <summary>How many tokens it has.</summary>
    public int Count => Tokens.Count;

    /// <summary>The token at <paramref name="at"/>.</summary>
    public ScanToken this[int at] => Tokens[at];

    /// <summary>The text of the token at <paramref name="at"/>.</summary>
    public string Text(int at) => Source.Substring(Tokens[at].Start, Tokens[at].Length);

    /// <summary>The text from the token at <paramref name="first"/> to the one before <paramref name="end"/>, as written.</summary>
    public string Text(int first, int end)
        => first < end ? Source.Slice(Tokens[first].Start, Tokens[end - 1].End) : string.Empty;

    /// <summary>The tokens from <paramref name="start"/> to the one before <paramref name="end"/> as a node's signature: spelled on one line, whole.</summary>
    public string Signature(int start, int end) => ExtractText.Signature(ExtractText.Flat(Spelled(start, end)));

    /// <summary>The index of the token before <paramref name="past"/>, within the text.</summary>
    public int LastOf(int past) => Math.Clamp(past - 1, 0, Math.Max(Tokens.Count - 1, 0));

    /// <summary>The index of the bracket that closes the one at <paramref name="open"/>; past it where it is stranded; the text's end where none does.</summary>
    public int CloseOf(int open) => Match(open) is var close and >= 0 ? close : IsStranded(open) ? open + 1 : Tokens.Count;

    /// <summary>
    /// The tokens from <paramref name="first"/> to the one before <paramref name="end"/>, directives left out, each written as
    /// it is and one space between two the text has anything between - white space, a line break, a comment: a header on
    /// one line, as a node's signature is.
    /// </summary>
    public string Spelled(int first, int end)
    {
        var spelled = new System.Text.StringBuilder();
        var after = -1L;

        for (var at = first; at < end && at < Tokens.Count; at++)
        {
            Work.Step();

            if (Tokens[at].Kind == ScanTokenKind.Directive)
            {
                continue;
            }

            if (after >= 0 && Tokens[at].Start > after)
            {
                spelled.Append(' ');
            }

            Source.AppendTo(spelled, Tokens[at].Start, Tokens[at].End);
            after = Tokens[at].End;
        }

        return spelled.ToString();
    }

    /// <summary>
    /// Whether the token at <paramref name="at"/> is a name or a punctuator written <paramref name="text"/>: a step of the
    /// work a reader does (<see cref="Work"/>), as each look at a token is.
    /// </summary>
    public bool Is(int at, string text)
    {
        Work.Step();
        return at >= 0 && at < Tokens.Count
            && Tokens[at] is { Kind: ScanTokenKind.Name or ScanTokenKind.Punctuation } token
            && token.Length == text.Length
            && Source.At(token.Start, text);
    }

    /// <summary>Whether the token at <paramref name="at"/> is a name: a step of the work a reader does (<see cref="Work"/>).</summary>
    public bool IsName(int at)
    {
        Work.Step();
        return at >= 0 && at < Tokens.Count && Tokens[at].Kind == ScanTokenKind.Name;
    }

    /// <summary>Whether the token at <paramref name="at"/> is one of the brackets that open a group: <c>(</c>, <c>[</c>, <c>{</c>.</summary>
    public bool Opens(int at) => Is(at, "(") || Is(at, "[") || Is(at, "{");

    /// <summary>The index of the bracket that matches the one at <paramref name="at"/>; -1 where none does.</summary>
    public int Match(int at) => at >= 0 && at < _match.Length ? _match[at] : -1;

    /// <summary>Whether the bracket at <paramref name="at"/> is one a conditional's branch left open that stands for none after it: it matches nothing and holds nothing.</summary>
    public bool IsStranded(int at) => at >= 0 && at < _stranded.Length && _stranded[at];

    /// <summary>
    /// The runs of tokens the group the bracket at <paramref name="open"/> opens holds, from past it to
    /// <paramref name="end"/>: one run - but where each branch of a conditional wrote an opener of the group, joined to it,
    /// the head each other branch writes, from the directive it begins at to its own opener, is left out, and what every
    /// branch writes after its opener is kept.
    /// </summary>
    public IEnumerable<(int Start, int End)> Inside(int open, int end)
    {
        var at = open + 1;

        foreach (var (start, last) in _heads.GetValueOrDefault(open) ?? [])
        {
            if (start >= end)
            {
                break;
            }

            if (start > at)
            {
                yield return (at, start);
            }

            at = Math.Max(at, last + 1);
        }

        if (end > at)
        {
            yield return (at, end);
        }
    }

    /// <summary>
    /// The index past the group the bracket at <paramref name="open"/> opens: past its match; past itself where it is
    /// stranded; the end of the text where nothing closes it.
    /// </summary>
    public int Past(int open) => _match[open] is var close and > 0 && close > open ? close + 1 : _stranded[open] ? open + 1 : Tokens.Count;

    /// <summary>The index of the token past <paramref name="at"/> that is no directive; <see cref="Count"/> where none is.</summary>
    public int Next(int at)
    {
        for (var next = at + 1; next < Tokens.Count; next++)
        {
            Work.Step();

            if (Tokens[next].Kind != ScanTokenKind.Directive)
            {
                return next;
            }
        }

        return Tokens.Count;
    }

    /// <summary>The index of the token before <paramref name="at"/> that is no directive; -1 where none is.</summary>
    public int Previous(int at)
    {
        for (var previous = at - 1; previous >= 0; previous--)
        {
            Work.Step();

            if (Tokens[previous].Kind != ScanTokenKind.Directive)
            {
                return previous;
            }
        }

        return -1;
    }

    /// <summary>The indices of the tokens from <paramref name="start"/> to the one before <paramref name="end"/> that are no directive.</summary>
    public IEnumerable<int> Code(int start, int end)
    {
        for (var at = Math.Max(0, start); at < end && at < Tokens.Count; at++)
        {
            if (Tokens[at].Kind != ScanTokenKind.Directive)
            {
                yield return at;
            }
        }
    }

    /// <summary>
    /// The group the bracket at <paramref name="open"/> opens, within <paramref name="end"/>: the index of its closing
    /// bracket and the index past it - the index past the bracket, twice, where it is stranded and holds nothing;
    /// <paramref name="end"/>, twice, where nothing closes it before.
    /// </summary>
    public (int Inner, int Past) Bounds(int open, int end)
        => Match(open) is var close and >= 0 && close < end ? (close, close + 1) : IsStranded(open) ? (open + 1, open + 1) : (end, end);

    /// <summary>
    /// The index past the <c>&gt;</c> that closes the <c>&lt;</c> at <paramref name="less"/>, within <paramref name="end"/>,
    /// every group within passed over; where a brace or a semicolon cuts it short, that one's index - always past
    /// <paramref name="less"/>.
    /// </summary>
    public int AngleEnd(int less, int end)
    {
        var depth = 0;

        for (var at = less; at < end; at++)
        {
            if (Is(at, "<"))
            {
                depth++;
            }
            else if (Is(at, ">") && --depth == 0)
            {
                return at + 1;
            }
            else if (Is(at, "(") || Is(at, "["))
            {
                at = Bounds(at, end).Past - 1;
            }
            else if (Is(at, "{") || Is(at, ";") || Is(at, "}"))
            {
                return Math.Max(at, less + 1);
            }
        }

        return Math.Max(end, less + 1);
    }

    /// <summary>Whether the token at <paramref name="at"/> ends a statement: a <c>;</c>, or the closer its language gives - PHP's <c>?&gt;</c>.</summary>
    public bool EndsStatement(int at) => Is(at, ";") || (_closer is { } closer && Is(at, closer));

    /// <summary>
    /// The index past the statement that begins at <paramref name="at"/>, within <paramref name="end"/>: past its
    /// <c>;</c> or its language's closer, its groups passed over; at the <c>}</c> that ends the block it is in; past a
    /// block it ends with, and a <c>;</c> after that; at the end of the branch a stranded bracket in it lies in, the rest
    /// of that branch with it.
    /// </summary>
    public int StatementEnd(int at, int end)
    {
        for (var index = at; index < end; index++)
        {
            if (EndsStatement(index))
            {
                return index + 1;
            }

            if (IsStranded(index))
            {
                return Math.Min(BranchEnd(index), end);
            }

            if (Is(index, "}"))
            {
                return index;
            }

            if (Is(index, "{"))
            {
                var past = Bounds(index, end).Past;
                return Is(past, ";") ? past + 1 : past;
            }

            if (Is(index, "(") || Is(index, "["))
            {
                index = Bounds(index, end).Past - 1;
            }
        }

        return end;
    }

    /// <summary>
    /// The index of the directive that ends the branch of a conditional the token at <paramref name="at"/> lies in - the
    /// conditional's next alternative, or its end; <see cref="Count"/> where it lies in none.
    /// </summary>
    public int BranchEnd(int at)
    {
        var depth = 0;

        for (var index = at + 1; index < Tokens.Count; index++)
        {
            switch (Tokens[index].Branch)
            {
                case ScanBranch.Opens:
                    depth++;
                    break;
                case ScanBranch.Alternative when depth == 0:
                    return index;
                case ScanBranch.Closes when depth-- == 0:
                    return index;
            }
        }

        return Tokens.Count;
    }

    /// <summary>
    /// The comments directly above the token at <paramref name="at"/>: the run that ends on its line or the line before,
    /// each next to the one below it, none on a line a token before it ends on - so a comment trailing the code of the line
    /// above is that code's, and a blank line ends the run - what a declaration says of itself.
    /// </summary>
    public IReadOnlyList<ScanComment> CommentsAbove(int at)
    {
        var token = Tokens[at];
        var floor = at > 0 ? Tokens[at - 1].EndLine : 0;
        var last = LastCommentBefore(token.Start);
        var run = new List<ScanComment>();

        for (var index = last; index >= 0; index--)
        {
            var comment = Comments[index];
            var below = run.Count == 0 ? token.Line : run[^1].Line;

            if (comment.Line <= floor || comment.EndLine < below - 1)
            {
                break;
            }

            run.Add(comment);
        }

        run.Reverse();
        return run;
    }

    /// <summary>
    /// The comments between the token at <paramref name="at"/> and the token before it, in order, whatever lines and blank
    /// lines part them - those <see cref="CommentsAbove"/> stops at among them. Each is read once for the token it stands
    /// before.
    /// </summary>
    public IReadOnlyList<ScanComment> CommentsBefore(int at)
    {
        var floor = at > 0 ? Tokens[at - 1].End : 0;
        var run = new List<ScanComment>();

        for (var index = LastCommentBefore(Tokens[at].Start); index >= 0 && Comments[index].Start >= floor; index--)
        {
            run.Add(Comments[index]);
        }

        run.Reverse();
        return run;
    }

    /// <summary>Whether a comment begins from <paramref name="start"/> to before <paramref name="end"/>.</summary>
    public bool HoldsComment(long start, long end) => LastCommentBefore(end) is var last and >= 0 && Comments[last].Start >= start;

    /// <summary>The index of the last comment that begins before <paramref name="position"/>; -1 where none does.</summary>
    private int LastCommentBefore(long position)
    {
        var low = 0;
        var high = Comments.Count - 1;
        var found = -1;

        while (low <= high)
        {
            var middle = (low + high) / 2;

            if (Comments[middle].Start < position)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    /// <summary>
    /// One bracket left open: its kind and each token that opened it, several where branches each opened one - with how
    /// many of each kind are open at it and below, which tell a closer at once that nothing it could close is open.
    /// </summary>
    private sealed record Open(char Bracket, List<int> Tokens)
    {
        /// <summary>How many braces are open at it and below.</summary>
        public int Braces { get; init; }

        /// <summary>How many parentheses are open at it and below, above the innermost brace among them.</summary>
        public int Parentheses { get; init; }

        /// <summary>How many square brackets are open at it and below, above the innermost brace among them.</summary>
        public int Squares { get; init; }

        /// <summary>How many brackets that <paramref name="bracket"/> closes - a brace any, a parenthesis or a square bracket one above the innermost brace - are open at it and below.</summary>
        public int Closable(char bracket) => bracket switch { '{' => Braces, '(' => Parentheses, _ => Squares };

        /// <summary>This bracket counted over <paramref name="below"/>, the one open under it; over none where it is the first.</summary>
        public Open Over(Open? below)
        {
            var brace = Bracket == '{';

            return this with
            {
                Braces = (below?.Braces ?? 0) + (brace ? 1 : 0),
                Parentheses = brace ? 0 : (below?.Parentheses ?? 0) + (Bracket == '(' ? 1 : 0),
                Squares = brace ? 0 : (below?.Squares ?? 0) + (Bracket == '[' ? 1 : 0),
            };
        }
    }

    /// <summary>
    /// One conditional being read: the index of its first directive, the brackets open where it began, those each branch
    /// read so far left, and the index of the directive each branch after the first begins at.
    /// </summary>
    private sealed record Conditional(int At, List<Open> Start, List<List<Open>> Ends, List<int> Alternatives);

    /// <summary>
    /// The match of every bracket of <paramref name="tokens"/>, -1 where none matches it, whether each is stranded, and for
    /// each opener joined to others the heads the other branches write before theirs (<see cref="Inside"/>).
    /// </summary>
    private static (int[] Match, bool[] Stranded, Dictionary<int, List<(int Start, int End)>> Heads) Matched(CodeText source, IReadOnlyList<ScanToken> tokens)
    {
        var match = new int[tokens.Count];
        var stranded = new bool[tokens.Count];
        var heads = new Dictionary<int, List<(int Start, int End)>>();
        Array.Fill(match, -1);

        var open = new List<Open>();
        var conditionals = new Stack<Conditional>();

        for (var at = 0; at < tokens.Count; at++)
        {
            Work.Step();
            var token = tokens[at];

            if (token.Kind == ScanTokenKind.Directive)
            {
                switch (token.Branch)
                {
                    case ScanBranch.Opens:
                        conditionals.Push(new Conditional(at, Copy(open), [], []));
                        break;

                    // Each branch is read from where the conditional began.
                    case ScanBranch.Alternative when conditionals.TryPeek(out var conditional):
                        conditional.Ends.Add(Copy(open));
                        conditional.Alternatives.Add(at);
                        open = Copy(conditional.Start);
                        break;

                    case ScanBranch.Closes when conditionals.TryPop(out var conditional):
                        conditional.Ends.Add(open);
                        open = Counted(Ended(conditional, stranded, heads));
                        break;
                }

                continue;
            }

            if (token is not { Kind: ScanTokenKind.Punctuation, Length: 1 })
            {
                continue;
            }

            switch (source[token.Start])
            {
                case var bracket and ('(' or '[' or '{'):
                    open.Add(new Open(bracket, [at]).Over(open.Count > 0 ? open[^1] : null));
                    break;

                case var closing and (')' or ']' or '}'):
                    Close(open, match, at, closing switch { ')' => '(', ']' => '[', _ => '{' });
                    break;
            }
        }

        return (match, stranded, heads);
    }

    /// <summary>
    /// The bracket at <paramref name="at"/> closes the nearest open one of its kind: a brace whatever is open above it,
    /// which is left unmatched; a parenthesis or a square bracket only where no brace stands between, else it matches
    /// nothing - so a stray one never ends a body. Where none it could close is open it is passed over at once, so a run
    /// of closers nothing opened costs no walk down what is open each.
    /// </summary>
    private static void Close(List<Open> open, int[] match, int at, char bracket)
    {
        if (open.Count == 0 || open[^1].Closable(bracket) == 0)
        {
            return;
        }

        for (var depth = open.Count - 1; depth >= 0; depth--)
        {
            Work.Step();

            if (open[depth].Bracket == bracket)
            {
                foreach (var opener in open[depth].Tokens)
                {
                    match[opener] = at;
                }

                match[at] = open[depth].Tokens[0];
                open.RemoveRange(depth, open.Count - depth);
                return;
            }

            if (open[depth].Bracket == '{')
            {
                return;
            }
        }
    }

    /// <summary>
    /// What is open once <paramref name="conditional"/> ends: what its first branch left, each bracket another branch left
    /// open at the same depth, of the same kind, joined to it - closed by one bracket, each of its openers recorded in
    /// <paramref name="heads"/> with the head each other branch writes, from the directive it begins at to its own opener,
    /// and the heads that branch's own conditionals joined in it. A parenthesis or a square bracket of the first branch's
    /// own that a branch - the empty one of a conditional with no alternative among them - did not leave open too, and
    /// each bracket of another branch's own not joined, is stranded.
    /// </summary>
    private static List<Open> Ended(Conditional conditional, bool[] stranded, Dictionary<int, List<(int Start, int End)>> heads)
    {
        var ends = conditional.Ends;
        var kept = ends[0];
        var joined = new HashSet<Open>(ReferenceEqualityComparer.Instance);

        bool Own(Open bracket) => bracket.Tokens[0] > conditional.At;

        for (var depth = kept.Count - 1; depth >= 0; depth--)
        {
            var bracket = kept[depth];

            if (!Own(bracket))
            {
                continue;
            }

            var alike = ends.Skip(1).Select(end => depth < end.Count && end[depth].Bracket == bracket.Bracket && Own(end[depth]) ? end[depth] : null).ToList();

            if (bracket.Bracket != '{' && (ends.Count == 1 || alike.Contains(null)))
            {
                Strand(bracket, stranded);
                kept.RemoveAt(depth);
                continue;
            }

            // The branch alike[index] left is the one the alternative directive at that index begins.
            var written = new List<(int Start, int End)>(heads.GetValueOrDefault(bracket.Tokens[0]) ?? []);

            for (var index = 0; index < alike.Count; index++)
            {
                if (alike[index] is not { } other)
                {
                    continue;
                }

                written.Add((conditional.Alternatives[index], other.Tokens[0]));
                written.AddRange(heads.GetValueOrDefault(other.Tokens[0]) ?? []);
                bracket.Tokens.AddRange(other.Tokens.Except(bracket.Tokens));
                joined.Add(other);
            }

            if (bracket.Tokens.Count > 1)
            {
                written.Sort();

                foreach (var opener in bracket.Tokens)
                {
                    heads[opener] = written;
                }
            }
        }

        foreach (var bracket in ends.Skip(1).SelectMany(end => end).Where(bracket => Own(bracket) && !joined.Contains(bracket)))
        {
            Strand(bracket, stranded);
        }

        return kept;
    }

    /// <summary><paramref name="open"/> with each bracket counted over the one under it: what a conditional's end leaves, whose brackets it may have taken out from among them.</summary>
    private static List<Open> Counted(List<Open> open)
    {
        for (var depth = 0; depth < open.Count; depth++)
        {
            open[depth] = open[depth].Over(depth > 0 ? open[depth - 1] : null);
        }

        return open;
    }

    private static void Strand(Open bracket, bool[] stranded)
    {
        foreach (var opener in bracket.Tokens)
        {
            stranded[opener] = true;
        }
    }

    private static List<Open> Copy(List<Open> open) => [.. open.Select(bracket => bracket with { Tokens = [.. bracket.Tokens] })];
}
