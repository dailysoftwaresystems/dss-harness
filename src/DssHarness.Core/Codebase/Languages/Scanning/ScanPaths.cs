using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages.Scanning;

/// <summary>What a call, or a member of a path, means to the path it is read with (<see cref="ScanPathRules"/>).</summary>
internal enum ScanPathMeaning
{
    /// <summary>Its arguments, each names of a path, after the path it is called on: <c>path.join(a, b)</c>, <c>p.joinpath(a)</c>, <c>Path(a)</c>.</summary>
    Joins,

    /// <summary>The path it is called on, or its first argument, whatever else it is given: <c>p.resolve()</c>, <c>realpath($p)</c>, <c>new File(p)</c>.</summary>
    Keeps,

    /// <summary>
    /// Its first argument from its second, where that names a directory as an address does - it ends with a separator, or
    /// with the name <c>.</c> or <c>..</c> - else from the directory that is in: <c>new URL('a.json', import.meta.url)</c>.
    /// </summary>
    Beside,

    /// <summary>The directory that path is in - as many up as its second argument says, where that is a number: <c>dirname($p, 2)</c>, <c>p.parent</c>.</summary>
    Directory,

    /// <summary>The directory above that path the index written after it names, 0 its own: Python's <c>p.parents[2]</c>.</summary>
    Ancestors,

    /// <summary>The files directly in the path it is called on, or in its first argument where it is called on none: <c>File::files($p)</c>.</summary>
    ListsFiles,

    /// <summary>Everything in that directory, whatever of it the code goes on to read: <c>os.walk(p)</c>, <c>p.iterdir()</c>.</summary>
    Lists,

    /// <summary>The files a glob names - its first argument - below the path it is called on, or where it is called on none, from where the code runs: <c>glob('data/*.json')</c>, <c>p.glob('*.json')</c>.</summary>
    Matches,

    /// <summary>The files a glob names at any depth below the path it is called on: <c>p.rglob('*.json')</c>.</summary>
    MatchesBelow,
}

/// <summary>
/// How a scanned language makes a path, in names alone: its operators, what its names stand for, and what its calls and
/// the members of a path mean. The reading of them is <see cref="ScanPaths"/>', the same for every language.
/// </summary>
/// <param name="Value">
/// What a chain of names stands for by itself, as <see cref="PathText"/> writes it - the directory of the file
/// (<see cref="PathText.Here"/>), the file itself below it, a separator a language names; <see langword="null"/> where
/// its value is not seen. It is asked of a chain's first name, then of its first two, and so on to its end, however
/// long the chain is, so each name of a chain is to be looked at a bounded number of times over all those asks: a chain
/// costs what it writes. Each name it looks at - by its index, or as the chain is gone through - is a step the chain it is
/// given counts (<see cref="Work"/>), however the rule is written.
/// </param>
/// <param name="Call">
/// What a call of a chain of names means; <see langword="null"/> where it makes no path. Each name it looks at is a step
/// the chain it is given counts, as <paramref name="Value"/>'s is.
/// </param>
/// <param name="Member">
/// What a member of a path means, by its name and whether it is called: what an expression's member is read by, and a
/// chain's last name where its call means nothing by itself; <see langword="null"/> where it makes no path.
/// </param>
internal sealed record ScanPathRules(
    Func<IReadOnlyList<string>, string?> Value,
    Func<IReadOnlyList<string>, ScanPathMeaning?> Call,
    Func<string, bool, ScanPathMeaning?> Member)
{
    /// <summary>
    /// The names a value seen (<see cref="Value"/>) may begin with that is a path by itself - the file, its directory - so
    /// that a path is read from one though no string is part of it: <c>scandir(__DIR__)</c>.
    /// </summary>
    public IReadOnlyList<string> Starts { get; init; } = [];

    /// <summary>
    /// Where what a call of a chain of names joins or looks for begins, as <see cref="PathText"/> writes it, where its
    /// name says: a golden file's, below its test's own directory. <see langword="null"/> where it begins as it is written.
    /// </summary>
    public Func<IReadOnlyList<string>, string?>? Below { get; init; }

    /// <summary>The operators that put two texts end to end: <c>+</c>, PHP's <c>.</c>.</summary>
    public IReadOnlySet<string> Concatenates { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The operators that join two paths by a separator: Python's and C++'s <c>/</c>.</summary>
    public IReadOnlySet<string> Divides { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>What parts the names of a chain: <c>.</c>, <c>::</c>, <c>-&gt;</c>.</summary>
    public IReadOnlySet<string> Parts { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The words an expression may begin with that are no part of its value - <c>new</c>, <c>const</c>, <c>await</c>.</summary>
    public IReadOnlySet<string> Prefixes { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The words that are no operand and end none, so that a parenthesis after one opens a group and no call's arguments: <c>return</c>, <c>in</c>.</summary>
    public IReadOnlySet<string> Keywords { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether texts written side by side are one, as C's, Python's and Dart's are.</summary>
    public bool Adjacent { get; init; }

    /// <summary>Whether a name beside a text may be one with it - a C macro that stands for text: <c>DATA_DIR "/a.json"</c>.</summary>
    public bool AdjacentNames { get; init; }

    /// <summary>Whether a line break ends a statement outside brackets, so texts on two lines there are never one.</summary>
    public bool LineEnds { get; init; }
}

/// <summary>
/// The paths a scanned file's code makes, read beside its strings from the tokens its reader reads: from each string -
/// and each name of the file or its directory (<see cref="ScanPathRules.Starts"/>) - the widest expression around it that
/// only makes a path - its operators, its language's path calls and members (<see cref="ScanPathRules"/>) - worked out
/// once as <see cref="PathText"/> does, each string of it then part of a path and no name of its own. Anything else an
/// expression holds is a value not seen, and an argument that holds more than such an expression is one whole: what is
/// written in it is an expression of its own.
/// </summary>
/// <remarks>
/// <para>
/// A number is its own text only where it can be nothing else: as a whole argument, and beside text. Two values joined by
/// an operator, neither of which is text for certain, may be reckoned with - <c>i + 1</c>, <c>n / 2</c> - and so may a
/// number beside an operator that joins no path - <c>n * 2</c>: what those come to is not seen.
/// </para>
/// <para>
/// A text costs its tokens however its expressions nest. What encloses an expression is found from one pass over the
/// text's brackets, and what a call's name means and where an operand begins once each. What is given up while an
/// expression is worked out is told there and then as the expression of its own it is, and one told before is gone past:
/// so each bracket is read into once. An expression is worked out on a stack of its own, its values put together, begun
/// anew and gone up from without being copied (<see cref="Value"/>).
/// </para>
/// </remarks>
/// <param name="extract">The file's extract, which each path is added to.</param>
/// <param name="file">The file's path, relative to the tree's root with forward separators.</param>
/// <param name="rules">How the language makes a path.</param>
internal sealed class ScanPaths(ScanExtract extract, string file, ScanPathRules rules)
{
    /// <summary>The operators that make another number of the one beside them before it is joined to any text, in each language where they join no path.</summary>
    private static readonly HashSet<string> Reckons = new(StringComparer.Ordinal) { "+", "-", "*", "/", "%", "**", "//", "~" };

    /// <summary>Each string and each name of a value of an expression worked out, by where it begins in the text, and whether it is part of a path.</summary>
    private readonly Dictionary<long, bool> _told = [];

    /// <summary>What each call's name means, by where its last name begins in the text.</summary>
    private readonly Dictionary<long, ScanPathMeaning?> _called = [];

    /// <summary>What was found of each text its reader holds.</summary>
    private readonly ConditionalWeakTable<ScannedText, Found> _found = new();

    /// <summary>
    /// Whether the string at <paramref name="at"/> is part of a path the code of <paramref name="from"/> makes: asked once
    /// for each string its reader reads, and where it is the first of its expression, the path is added to the extract.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">The index of a text token.</param>
    /// <param name="from">The key of the node whose code holds it, as <see cref="ScanExtract.Literal"/> takes one.</param>
    /// <param name="holes">Where the code each literal of the text holds is written, by where the literal begins; none where its language writes none.</param>
    public bool Joins(ScannedText scan, int at, QualifiedName? from, IReadOnlyDictionary<long, List<(long Start, long End)>>? holes = null)
    {
        if (_told.TryGetValue(scan[at].Start, out var joined))
        {
            return joined;
        }

        return scan.IsString(scan[at]) && Told(scan, at, at, from, holes);
    }

    /// <summary>
    /// Reads the path made of the value the name at <paramref name="at"/> begins, where it begins one that is a path by
    /// itself (<see cref="ScanPathRules.Starts"/>): asked for each name its reader reads, before the strings after it, and
    /// where it is the first of its expression, the path is added to the extract.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">The index of a name.</param>
    /// <param name="from">The key of the node whose code holds it, as <see cref="ScanExtract.Literal"/> takes one.</param>
    /// <param name="holes">Where the code each literal of the text holds is written, by where the literal begins; none where its language writes none.</param>
    public void Begins(ScannedText scan, int at, QualifiedName? from, IReadOnlyDictionary<long, List<(long Start, long End)>>? holes = null)
    {
        for (var start = 0; start < rules.Starts.Count; start++)
        {
            if (scan.Is(at, rules.Starts[start]) && !rules.Parts.Contains(TextAt(scan, scan.Previous(at))) && ValueAt(scan, rules, at) is (_, var last) && !_told.ContainsKey(scan[at].Start))
            {
                Told(scan, at, last, from, holes);
                return;
            }
        }
    }

    /// <summary>
    /// What the expression from <paramref name="first"/> to <paramref name="last"/> comes to, as <see cref="PathText"/>
    /// writes a path - a value not seen marked in it where it holds one; <see langword="null"/> where the whole of it is a
    /// value not seen, which reading stops at. It adds no path to the extract and tells no string, so the code is read as
    /// it would have been: what a name a file declares stands for is told by what its value comes to
    /// (<c>const __dirname = ...</c>).
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="first">The index of the expression's first token.</param>
    /// <param name="last">The index of its last.</param>
    /// <param name="holes">Where the code each literal of the text holds is written, by where the literal begins; none where its language writes none.</param>
    public string? ValueOf(ScannedText scan, int first, int last, IReadOnlyDictionary<long, List<(long Start, long End)>>? holes = null)
    {
        ArgumentNullException.ThrowIfNull(scan);

        if (first < 0 || last < first || last >= scan.Count)
        {
            return null;
        }

        var found = _found.GetValue(scan, static text => new Found(Enclosing(text)));
        var reading = new Reading(this, scan, found, holes, rules, file.AsSpan().Count('/')) { Valued = true };

        reading.Read(first, last, pattern: false);
        return reading.Whole;
    }

    /// <summary>
    /// Works out the widest expression around the operand from <paramref name="first"/> to <paramref name="last"/>, and
    /// each expression of its own that reading meets in it; adds each path one makes - but the file's own - and tells each
    /// string and name of it. Answers whether the operand is part of a path.
    /// </summary>
    private bool Told(ScannedText scan, int first, int last, QualifiedName? from, IReadOnlyDictionary<long, List<(long Start, long End)>>? holes)
    {
        var found = _found.GetValue(scan, static text => new Found(Enclosing(text)));
        var (begins, ends, pattern) = Widest(scan, found, first, last);

        foreach (var expression in new Reading(this, scan, found, holes, rules, file.AsSpan().Count('/')).Read(begins, ends, pattern))
        {
            var joined = false;

            foreach (var made in expression.Paths)
            {
                if ((made.Composed || made.Pattern) && PathText.Of(made.Text, scan[expression.Of[0]].Line, from, made.Below, made.Pattern) is { } path)
                {
                    joined = true;

                    // The file itself is where the paths its code makes begin, and by that alone no file it reads.
                    if (path is not { Beside: true, Within: null } || path.Names != CodeGraphIds.FileName(file))
                    {
                        extract.Path(path);
                    }
                }
            }

            foreach (var of in expression.Of)
            {
                _told[scan[of].Start] = joined;
            }
        }

        found.Lasts[begins] = ends;
        return _told.GetValueOrDefault(scan[first].Start);
    }

    /// <summary>
    /// The value the chain of names at <paramref name="at"/> begins with, as <see cref="ScanPathRules.Value"/> says it of
    /// its first names, however many - a step each, the rule asked once a name, and a step each name it looks at
    /// (<see cref="Looked"/>) - and the last token of its names; <see langword="null"/> where it begins with none.
    /// </summary>
    private static (string Value, int Last)? ValueAt(ScannedText scan, ScanPathRules rules, int at)
    {
        var names = new Looked();

        while (true)
        {
            Work.Step();
            names.Add(scan.Text(at));

            if (rules.Value(names) is { } value)
            {
                return (value, at);
            }

            var next = scan.Next(scan.Next(at));

            if (!rules.Parts.Contains(TextAt(scan, scan.Next(at))) || !scan.IsName(next))
            {
                return null;
            }

            at = next;
        }
    }

    /// <summary>
    /// The widest expression around the operand from <paramref name="first"/> to <paramref name="last"/> that only makes
    /// a path - its first and last tokens - and whether it stands in a list of globs a call looks for.
    /// </summary>
    private (int First, int Last, bool Pattern) Widest(ScannedText scan, Found found, int first, int last)
    {
        while (true)
        {
            // What is written on it, as far as that makes a path too: past anything else, its value is no path.
            while (rules.Parts.Contains(TextAt(scan, scan.Next(last))) && scan.Next(scan.Next(last)) is var member && scan.IsName(member))
            {
                var open = scan.Next(member);
                var close = IsWrittenOn(scan, found, member, open) ? scan.Match(open) : -1;
                var called = close >= 0 && scan.Is(open, "(");

                switch (rules.Member(scan.Text(member), called))
                {
                    case null:
                        return (first, last, false);

                    case ScanPathMeaning.Ancestors when close >= 0 && !called:
                        last = close;
                        break;

                    default:
                        last = called ? close : member;
                        break;
                }
            }

            if (scan.Is(scan.Next(last), "[") && !Breaks(scan, found, last, scan.Next(last)))
            {
                return (first, last, false);
            }

            while (After(scan, found, last) is var right and >= 0)
            {
                last = LastOf(scan, found, right);
            }

            while (Ahead(scan, found, first) is var left and >= 0)
            {
                first = left;
            }

            var opener = found.Around[first];
            var (before, after) = (Before(scan, first), scan.Next(last));

            // More than it in the argument it is in: that argument's value is not seen, and this is the whole of its own.
            if (opener < 0 || !(before == opener || scan.Is(before, ",")) || !(after == scan.Match(opener) || scan.Is(after, ",")))
            {
                return (first, last, false);
            }

            // A list of globs: glob(['a/*.json', 'b/*.md']).
            if (scan.Is(opener, "["))
            {
                var call = scan.Previous(opener);
                return (first, last, scan.Is(call, "(") && Called(scan, scan.Previous(call)) is ScanPathMeaning.Matches && IsWrittenOn(scan, found, scan.Previous(call), call));
            }

            if (!scan.Is(opener, "("))
            {
                return (first, last, false);
            }

            var callee = scan.Previous(opener);

            if (IsOperand(scan, callee) && IsWrittenOn(scan, found, callee, opener))
            {
                if (Called(scan, callee) is null)
                {
                    return (first, last, false);
                }

                (first, last) = (FirstOf(scan, found, callee), scan.Match(opener));
            }
            else if (before == opener && after == scan.Match(opener))
            {
                (first, last) = (opener, scan.Match(opener));
            }
            else
            {
                return (first, last, false);
            }
        }
    }

    /// <summary>What a call whose name's token is at <paramref name="callee"/> means: the chain of names it ends, or - on an expression, and where the chain means nothing - the member it names.</summary>
    private ScanPathMeaning? Called(ScannedText scan, int callee)
    {
        if (!scan.IsName(callee))
        {
            return null;
        }

        if (_called.TryGetValue(scan[callee].Start, out var meaning))
        {
            return meaning;
        }

        var names = new List<string> { scan.Text(callee) };
        var (chain, on) = (true, false);

        for (var part = scan.Previous(callee); rules.Parts.Contains(TextAt(scan, part)) && scan.Previous(part) is var holder && Ends(scan, holder); part = scan.Previous(holder))
        {
            on = true;

            if (!scan.IsName(holder))
            {
                chain = false;
                break;
            }

            names.Add(scan.Text(holder));
        }

        // Read from its end, last first.
        names.Reverse();
        meaning = (chain ? rules.Call(new Looked(names)) : null) ?? (on ? rules.Member(names[^1], true) : null);
        return _called[scan[callee].Start] = meaning;
    }

    /// <summary>The first token of the operand joined after <paramref name="last"/> - past an operator and the words it may begin with, or a text right after it; -1 where none is.</summary>
    private int After(ScannedText scan, Found found, int last)
    {
        var next = scan.Next(last);

        if (!Operator(scan, next))
        {
            return IsJoined(scan, found, last, next) ? next : -1;
        }

        for (next = scan.Next(next); scan.IsName(next) && rules.Prefixes.Contains(scan.Text(next));)
        {
            next = scan.Next(next);
        }

        return BeginsOperand(scan, next) ? next : -1;
    }

    /// <summary>The first token of the operand joined before <paramref name="first"/>; -1 where none is.</summary>
    private int Ahead(ScannedText scan, Found found, int first)
    {
        var before = Before(scan, first);

        if (!Operator(scan, before))
        {
            return before >= 0 && before == scan.Previous(first) && IsJoined(scan, found, before, first) ? before : -1;
        }

        var operand = scan.Previous(before);

        return Ends(scan, operand) && FirstOf(scan, found, operand) is var ahead && BeginsOperand(scan, ahead) ? ahead : -1;
    }

    /// <summary>The token before <paramref name="first"/> and the words an expression that begins there may begin with; -1 where none is.</summary>
    private int Before(ScannedText scan, int first)
    {
        var before = scan.Previous(first);

        while (scan.IsName(before) && rules.Prefixes.Contains(scan.Text(before)))
        {
            before = scan.Previous(before);
        }

        return before;
    }

    /// <summary>
    /// Whether the token at <paramref name="at"/> begins an operand: a text, a number, a name that is one, what parts
    /// names before such a name - C++'s <c>::std</c> - or a parenthesis something closes.
    /// </summary>
    private bool BeginsOperand(ScannedText scan, int at)
        => at >= 0 && at < scan.Count
            && (scan[at].Kind is ScanTokenKind.Text or ScanTokenKind.Number
                || IsOperand(scan, at)
                || (rules.Parts.Contains(TextAt(scan, at)) && scan.IsName(scan.Next(at)))
                || (scan.Is(at, "(") && scan.Match(at) > at));

    /// <summary>Whether the token at <paramref name="at"/> may end an operand.</summary>
    private bool Ends(ScannedText scan, int at)
        => at >= 0 && (scan[at].Kind is ScanTokenKind.Text or ScanTokenKind.Number || IsOperand(scan, at) || scan.Is(at, ")") || scan.Is(at, "]"));

    /// <summary>
    /// Whether the token at <paramref name="at"/> is a name that is an operand or ends one: no word of the language that
    /// does neither, nor one an expression may begin with, but where it names a member.
    /// </summary>
    private bool IsOperand(ScannedText scan, int at)
        => scan.IsName(at)
            && (!(rules.Keywords.Contains(scan.Text(at)) || rules.Prefixes.Contains(scan.Text(at))) || rules.Parts.Contains(TextAt(scan, scan.Previous(at))));

    /// <summary>Whether a statement ends between the tokens at <paramref name="left"/> and <paramref name="right"/>, side by side: on two lines, inside no bracket.</summary>
    private bool Breaks(ScannedText scan, Found found, int left, int right)
        => rules.LineEnds && right < scan.Count && found.Around[right] < 0 && scan[left].EndLine != scan[right].Line;

    /// <summary>Whether the bracket at <paramref name="open"/> opens what is written on the operand whose last token before it is at <paramref name="last"/>: what it is called with, or its index.</summary>
    private bool IsWrittenOn(ScannedText scan, Found found, int last, int open)
        => (scan.Is(open, "(") || scan.Is(open, "[")) && scan.Match(open) > open && !Breaks(scan, found, last, open);

    /// <summary>Whether the token at <paramref name="at"/> is an operator that joins two operands of a path.</summary>
    private bool Operator(ScannedText scan, int at)
        => at >= 0 && at < scan.Count && scan[at].Kind == ScanTokenKind.Punctuation && (rules.Concatenates.Contains(scan.Text(at)) || rules.Divides.Contains(scan.Text(at)));

    /// <summary>Whether the tokens at <paramref name="left"/> and <paramref name="right"/>, side by side, are one text: two strings, or a string and the name of a macro.</summary>
    private bool IsJoined(ScannedText scan, Found found, int left, int right)
    {
        bool IsMacro(int at) => rules.AdjacentNames && IsOperand(scan, at);

        return rules.Adjacent && right < scan.Count && !Breaks(scan, found, left, right)
            && ((scan.IsString(scan[left]) && (scan.IsString(scan[right]) || IsMacro(right))) || (IsMacro(left) && scan.IsString(scan[right])));
    }

    /// <summary>The last token of the operand that begins at <paramref name="first"/>, with everything written on it.</summary>
    private int LastOf(ScannedText scan, Found found, int first)
    {
        var last = scan.Is(first, "(") ? scan.Match(first) : rules.Parts.Contains(TextAt(scan, first)) ? scan.Next(first) : first;

        while (true)
        {
            var next = scan.Next(last);

            if (IsWrittenOn(scan, found, last, next))
            {
                last = scan.Match(next);
            }
            else if (rules.Parts.Contains(TextAt(scan, next)) && scan.IsName(scan.Next(next)))
            {
                last = scan.Next(next);
            }
            else
            {
                return last;
            }
        }
    }

    /// <summary>The first token of the operand that ends at <paramref name="last"/>, with everything it is written on: found once for each token it may be asked of.</summary>
    private int FirstOf(ScannedText scan, Found found, int last)
    {
        var passed = new List<int>();
        int first;

        for (var at = last; !found.Firsts.TryGetValue(at, out first);)
        {
            passed.Add(at);

            var begins = (scan.Is(at, ")") || scan.Is(at, "]")) && scan.Match(at) is var open and >= 0 ? open : at;
            var part = scan.Previous(begins);

            // What its arguments or its index are written on.
            if (begins != at && (IsOperand(scan, part) || scan.Is(part, ")") || scan.Is(part, "]")) && !Breaks(scan, found, part, begins))
            {
                at = part;
                continue;
            }

            var parted = rules.Parts.Contains(TextAt(scan, part));

            if (parted && scan.Previous(part) is var on && Ends(scan, on))
            {
                at = on;
                continue;
            }

            // What parts names with nothing before it is part of the first of them.
            first = parted ? part : begins;
            break;
        }

        foreach (var at in passed)
        {
            found.Firsts[at] = first;
        }

        return first;
    }

    /// <summary>The text of the name or the punctuator at <paramref name="at"/>; empty for anything else, and past the text.</summary>
    private static string TextAt(ScannedText scan, int at)
        => at >= 0 && at < scan.Count && scan[at].Kind is ScanTokenKind.Name or ScanTokenKind.Punctuation ? scan.Text(at) : string.Empty;

    /// <summary>The bracket each token of <paramref name="scan"/> stands directly inside, found in one pass; -1 where it stands inside none.</summary>
    private static int[] Enclosing(ScannedText scan)
    {
        var around = new int[scan.Count];
        var open = new Stack<int>();

        for (var at = 0; at < scan.Count; at++)
        {
            while (open.Count > 0 && scan.Match(open.Peek()) <= at)
            {
                open.Pop();
            }

            around[at] = open.Count > 0 ? open.Peek() : -1;

            if (scan.Opens(at) && scan.Match(at) > at)
            {
                open.Push(at);
            }
        }

        return around;
    }

    /// <summary>
    /// The names of a chain a rule is asked of - its value (<see cref="ScanPathRules.Value"/>), its call
    /// (<see cref="ScanPathRules.Call"/>), where what it joins begins (<see cref="ScanPathRules.Below"/>): each name the
    /// rule looks at, by its index or as the chain is gone through, a step - however the rule is written - so that what the
    /// steps hold is what every rule looks at, and not only the loops written in it today. Every chain a rule is asked of is
    /// one.
    /// </summary>
    private sealed class Looked : IReadOnlyList<string>
    {
        /// <summary>The chain's names, first first.</summary>
        private readonly List<string> _names;

        /// <summary>A chain of no name yet, to which <see cref="Add"/> puts each.</summary>
        public Looked() => _names = [];

        /// <summary>The chain of <paramref name="names"/>, first first.</summary>
        /// <param name="names">Its names.</param>
        public Looked(IEnumerable<string> names) => _names = [.. names];

        /// <inheritdoc/>
        public int Count => _names.Count;

        /// <inheritdoc/>
        public string this[int index]
        {
            get
            {
                Work.Step();
                return _names[index];
            }
        }

        /// <summary>Puts <paramref name="name"/> at the chain's end.</summary>
        public void Add(string name) => _names.Add(name);

        /// <inheritdoc/>
        public IEnumerator<string> GetEnumerator() => Work.Each(_names).GetEnumerator();

        /// <inheritdoc/>
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>What was found of one text, by its tokens.</summary>
    /// <param name="around">The bracket each stands directly inside (<see cref="Enclosing"/>).</param>
    private sealed class Found(int[] around)
    {
        /// <summary>The bracket each stands directly inside; -1 where it stands inside none.</summary>
        public int[] Around { get; } = around;

        /// <summary>Where the operand that each ends, as far as that, begins.</summary>
        public Dictionary<int, int> Firsts { get; } = [];

        /// <summary>
        /// The last token of the widest expression that begins at each and was told. No wider one sees what it comes to,
        /// or it would be no widest itself: it is read as a value not seen, and nothing of it is read again.
        /// </summary>
        public Dictionary<int, int> Lasts { get; } = [];
    }

    /// <summary>An expression worked out.</summary>
    /// <param name="Of">The strings it is made of, and the names of the file or its directory, by their tokens in order - each chain of names by its first: one at least.</param>
    /// <param name="Paths">What it comes to: the whole last, and before it what is only listed or looked for.</param>
    private sealed record Expression(IReadOnlyList<int> Of, IReadOnlyList<Made> Paths);

    /// <summary>What an expression, or a part of it, came to.</summary>
    /// <param name="Text">Its text, as <see cref="PathText"/> writes one.</param>
    /// <param name="Below">What is listed of the directory it names; none where none is.</param>
    /// <param name="Pattern">Whether it is a glob.</param>
    /// <param name="Composed">Whether the code makes it of more than one string as it is written.</param>
    private sealed record Made(string Text, string? Below, bool Pattern, bool Composed);

    /// <summary>How far an expression was worked out: what is read after it is given up with what it is part of.</summary>
    /// <param name="Of">How many strings and names of a value it is made of.</param>
    /// <param name="Made">How many paths of it are listed or looked for.</param>
    private readonly record struct Mark(int Of, int Made);

    /// <summary>The working out of one expression of a file <paramref name="depth"/> directories down.</summary>
    /// <param name="paths">What is read of the tokens.</param>
    /// <param name="scan">The text.</param>
    /// <param name="found">What was found of it.</param>
    /// <param name="holes">Where the code each literal of the text holds is written, by where the literal begins; none where its language writes none.</param>
    /// <param name="rules">How the language makes a path.</param>
    /// <param name="depth">How many directories the file is in.</param>
    private sealed class Reading(
        ScanPaths paths, ScannedText scan, Found found, IReadOnlyDictionary<long, List<(long Start, long End)>>? holes, ScanPathRules rules, int depth)
    {
        private readonly List<int> _of = [];
        private readonly List<Made> _made = [];
        private readonly List<Expression> _expressions = [];

        /// <summary>The groups being read, the innermost on top.</summary>
        private readonly Stack<Group> _groups = new();

        private Mark Now => new(_of.Count, _made.Count);

        /// <summary>The whole read last; none before a whole is read, or where reading stopped short of its end (<see cref="Valued"/>).</summary>
        private Value? _whole;

        /// <summary>
        /// Whether only the whole's value is asked for (<see cref="ValueOf"/>): once the whole is a value not seen, reading
        /// stops, so a whole that runs on past what it is - a statement left open over many - costs what it was read of.
        /// </summary>
        public bool Valued { get; init; }

        /// <summary>
        /// What the whole that was read last came to, as <see cref="PathText"/> writes a path; <see langword="null"/> before a
        /// whole is read, or where reading stopped short of its end (<see cref="Valued"/>). Spelt only when asked.
        /// </summary>
        public string? Whole => _whole?.ToString();

        /// <summary>
        /// The expressions the tokens from <paramref name="first"/> to <paramref name="last"/> are: those of their own
        /// that what only is read on or given up comes to, in the order they were read, and the whole last.
        /// </summary>
        /// <param name="first">Its first token.</param>
        /// <param name="last">Its last.</param>
        /// <param name="pattern">Whether the whole is a glob.</param>
        public IReadOnlyList<Expression> Read(int first, int last, bool pattern)
        {
            _groups.Push(new Group(null, null, last + 1, last + 1, Now, Now));

            for (var at = first; ;)
            {
                var group = _groups.Peek();

                if (at < group.End)
                {
                    at = Step(group, at);

                    // A whole whose value is not seen comes to none, and what follows in it is no part of its own.
                    if (Valued && _groups.Count == 1 && group.Passed)
                    {
                        _whole = null;
                        return _expressions;
                    }

                    continue;
                }

                _groups.Pop();
                var value = Closed(group);

                if (_groups.Count == 0)
                {
                    _whole = value;
                    Tell(group.Operand, value, pattern);
                    return _expressions;
                }

                at = Members(value, group.Past, group.Operand);
            }
        }

        /// <summary>
        /// Tells what was read since <paramref name="from"/>, which came to <paramref name="value"/>, as an expression -
        /// where a string or a name of the file is part of it, which it would be read from - and takes it back.
        /// </summary>
        private void Tell(Mark from, Value value, bool pattern = false)
        {
            if (_of.Count > from.Of)
            {
                _made.Add(new Made(value.ToString(), null, pattern, value.Composed));
                _expressions.Add(new Expression(_of.GetRange(from.Of, _of.Count - from.Of), _made.GetRange(from.Made, _made.Count - from.Made)));
            }

            _of.RemoveRange(from.Of, _of.Count - from.Of);
            _made.RemoveRange(from.Made, _made.Count - from.Made);
        }

        /// <summary>Opens the group of the bracket at <paramref name="open"/>, part of the operand that began at <paramref name="operand"/>; answers the next token to read.</summary>
        private int Open(ScanPathMeaning? meaning, Value? on, int open, Mark operand)
        {
            _groups.Push(new Group(meaning, on, scan.Match(open), scan.Next(scan.Match(open)), operand, Now));
            return scan.Next(open);
        }

        /// <summary>Reads the token at <paramref name="at"/> in <paramref name="group"/>, the innermost: answers the next to read.</summary>
        private int Step(Group group, int at)
        {
            var next = scan.Next(at);
            var text = TextAt(scan, at);

            // In a parenthesis no call is given, a comma parts the values of a list, and none of them is its value.
            if (text == "," && group.Meaning is not null)
            {
                group.Next(Now);
                return next;
            }

            // The rest of an argument whose value is not seen, of which what it holds is an expression of its own.
            if (group.Passed)
            {
                return scan.Opens(at) && scan.Match(at) > at ? scan.Next(scan.Match(at)) : next;
            }

            if (paths.Operator(scan, at))
            {
                group.Operate(rules.Divides.Contains(text));
                return next;
            }

            // Two operands side by side are one text where the language joins them.
            if (!group.Taken || paths.IsJoined(scan, found, scan.Previous(at), at))
            {
                if (found.Lasts.TryGetValue(at, out var last) && last < group.End)
                {
                    return Members(Value.NotSeen(), scan.Next(last), Now);
                }

                switch (scan[at].Kind)
                {
                    case ScanTokenKind.Text:
                        var from = Now;
                        return Members(Spelled(at), next, from);

                    case ScanTokenKind.Number:
                        return Members(Numbered(at), next, Now);

                    case ScanTokenKind.Name when rules.Prefixes.Contains(text):
                        return next;

                    case ScanTokenKind.Name when !rules.Keywords.Contains(text):
                        return Named(at);

                    case ScanTokenKind.Punctuation when text == "(" && scan.Match(at) > at:
                        return Open(null, null, at, Now);

                    // Before a chain's first name: C++'s ::std.
                    case ScanTokenKind.Punctuation when rules.Parts.Contains(text) && scan.IsName(next):
                        return Named(next);
                }
            }

            // Anything else makes the whole argument a value that is not seen - a conditional, a lambda, a named argument,
            // a list - and what was read of it an expression of its own.
            Tell(group.From, group.Pass());
            return at;
        }

        /// <summary>
        /// Reads the chain of names at <paramref name="at"/>: the value it begins with and what is written on that, the
        /// call it makes, or else a value not seen - the members of which its last name may be one of.
        /// </summary>
        private int Named(int at)
        {
            var from = Now;

            if (ValueAt(scan, rules, at) is (var value, var end))
            {
                if (rules.Starts.Contains(scan.Text(at)))
                {
                    _of.Add(at);
                }

                return Members(new Value(value, isText: true), scan.Next(end), from);
            }

            var names = new Looked();
            names.Add(scan.Text(at));
            var (before, last) = (at, at);

            while (rules.Parts.Contains(TextAt(scan, scan.Next(last))) && scan.IsName(scan.Next(scan.Next(last))))
            {
                before = scan.Next(last);
                last = scan.Next(before);
                names.Add(scan.Text(last));
            }

            var open = scan.Next(last);

            if (!scan.Is(open, "(") || !paths.IsWrittenOn(scan, found, last, open) || rules.Call(names) is not { } call)
            {
                return Members(Value.NotSeen(), names.Count > 1 ? before : open, from);
            }

            return Open(call, rules.Below?.Invoke(names) is { } below ? new Value(below, isText: true) : null, open, from);
        }

        /// <summary>
        /// Takes <paramref name="value"/>, the operand that began at <paramref name="from"/>, with what is written on it
        /// from <paramref name="at"/> on: each member that makes a path of it, and past one that makes none, a value not
        /// seen - what stands before that one an expression of its own. Answers the next token to read.
        /// </summary>
        private int Members(Value value, int at, Mark from)
        {
            var group = _groups.Peek();

            while (at < group.End)
            {
                var member = rules.Parts.Contains(TextAt(scan, at)) && scan.IsName(scan.Next(at)) ? scan.Next(at) : -1;
                var (last, open) = member < 0 ? (scan.Previous(at), at) : (member, scan.Next(member));
                var close = paths.IsWrittenOn(scan, found, last, open) ? scan.Match(open) : -1;

                if (member < 0 && close < 0)
                {
                    break;
                }

                var called = close >= 0 && scan.Is(open, "(");
                var meaning = member < 0 ? null : rules.Member(scan.Text(member), called);

                if (called && meaning is not null)
                {
                    return Open(meaning, value, open, from);
                }

                if (meaning is null)
                {
                    Tell(from, value);
                    value = Value.NotSeen();
                }
                else if (meaning == ScanPathMeaning.Ancestors && close >= 0)
                {
                    var index = scan.Next(open);
                    (value, at) = (scan.Next(index) == close ? Above(value, scan.Text(index), besides: 1) : Value.NotSeen(), scan.Next(close));
                    continue;
                }
                else
                {
                    value = meaning switch
                    {
                        ScanPathMeaning.Directory => Above(value, "1", besides: 0),
                        ScanPathMeaning.Keeps => value.AsPath(),
                        _ => Value.NotSeen(),
                    };
                }

                // Past the member, with what it is called with; past what is called or indexed itself.
                at = called || member < 0 ? scan.Next(close) : open;
            }

            group.Take(value);
            return at;
        }

        /// <summary>What <paramref name="group"/>, read whole, comes to: a value not seen where it is what a path is read by - a listing, a pattern - and that path is kept.</summary>
        private Value Closed(Group group)
        {
            var arguments = group.Arguments();

            // A number alone in a parenthesis may be reckoned with from outside it.
            if (group.Meaning is not { } meaning)
            {
                return arguments is [{ IsText: true } inner] ? inner : Value.NotSeen();
            }

            var given = arguments.Count > 0 ? arguments[0] : Value.NotSeen();
            var on = group.On ?? given;

            switch (meaning)
            {
                case ScanPathMeaning.Joins:
                    return arguments.Aggregate(group.On ?? new Value(string.Empty, isText: true), (path, argument) => path.Join(argument)).AsPath();

                case ScanPathMeaning.Keeps:
                    return on.AsPath();

                case ScanPathMeaning.Beside:
                    return (arguments.Count > 1 ? arguments[1].Base(depth).Join(given) : on).AsPath();

                case ScanPathMeaning.Directory:
                    return Above(on, group.On is null && arguments.Count > 1 ? arguments[1].ToString() : "1", besides: 0);

                case ScanPathMeaning.ListsFiles:
                case ScanPathMeaning.Lists:
                    _made.Add(new Made(on.ToString(), meaning == ScanPathMeaning.Lists ? "**" : "*", false, true));
                    return Value.NotSeen();

                case ScanPathMeaning.Matches:
                case ScanPathMeaning.MatchesBelow:
                    var below = given;

                    // A pattern not seen may be any of what is below.
                    if (meaning == ScanPathMeaning.MatchesBelow)
                    {
                        below = new Value("**/", isText: true);
                        below.Put(given.IsNotSeen ? new Value("*", isText: true) : given);
                    }

                    _made.Add(new Made((group.On is null ? below : group.On.Join(below)).ToString(), null, true, true));
                    return Value.NotSeen();

                default:
                    return Value.NotSeen();
            }
        }

        /// <summary>
        /// The directory as many levels above <paramref name="path"/> as <paramref name="levels"/> says and
        /// <paramref name="besides"/> more; a value not seen where that says no number.
        /// </summary>
        private Value Above(Value path, string levels, int besides)
            => int.TryParse(levels, NumberStyles.None, CultureInfo.InvariantCulture, out var said)
                ? path.Up((long)said + besides, depth).AsPath()
                : Value.NotSeen().AsPath();

        /// <summary>
        /// The number at <paramref name="at"/>: its own text where every language would write it so - no digits of another
        /// base, no exponent, separator or suffix, nor zeros that change nothing - and no operator beside it makes another
        /// of it; else a value not seen.
        /// </summary>
        private Value Numbered(int at)
        {
            var text = scan.Text(at);

            return double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                && number.ToString(CultureInfo.InvariantCulture) == text && !Reckoned(scan.Previous(at)) && !Reckoned(scan.Next(at))
                    ? new Value(text, isText: false)
                    : Value.NotSeen();

            bool Reckoned(int beside) => Reckons.Contains(TextAt(scan, beside)) && !paths.Operator(scan, beside);
        }

        /// <summary>
        /// The text of the string at <paramref name="at"/>, which the expression is then made of: its constant parts, and
        /// between them each run of code it holds - what a chain of names alone stands for, else a value not seen. A value
        /// not seen where the token is no string.
        /// </summary>
        private Value Spelled(int at)
        {
            if (scan.StringParts(scan[at]) is not { } parts)
            {
                return Value.NotSeen();
            }

            _of.Add(at);

            if (holes?.GetValueOrDefault(scan[at].Start) is not { Count: > 0 } held)
            {
                return new Value(string.Concat(parts.Select(part => part.Value)), isText: true);
            }

            var text = new StringBuilder();

            foreach (var (value, _) in parts
                .Concat(held.Select(hole => (Value: (Chain(hole.Start, hole.End) is { } names ? rules.Value(new Looked(names)) : null) ?? PathText.Unseen, hole.Start)))
                .OrderBy(piece => piece.Start))
            {
                text.Append(value);
            }

            return new Value(text.ToString(), isText: true, composed: true);
        }

        /// <summary>The chain of names the code from <paramref name="start"/> to <paramref name="end"/> is, read up to its first character of anything else; <see langword="null"/> where it is more.</summary>
        private string[]? Chain(long start, long end)
        {
            for (var at = start; at < end; at++)
            {
                if (!ScanLexing.IsNamePart(scan.Source[at]) && scan.Source[at] is not ('.' or ' '))
                {
                    return null;
                }
            }

            return scan.Source.Slice(start, end).Trim().Split('.');
        }
    }

    /// <summary>A group of an expression being worked out: a call's arguments, a parenthesis, the expression itself.</summary>
    /// <param name="meaning">What its call means; none where it is no call's.</param>
    /// <param name="on">The path the call is made on; none where it is made on none.</param>
    /// <param name="end">The index of the token past its last.</param>
    /// <param name="past">The index of the token past what closes it.</param>
    /// <param name="operand">How far the expression was worked out where the operand it is part of began.</param>
    /// <param name="from">How far it was where its first argument did.</param>
    private sealed class Group(ScanPathMeaning? meaning, Value? on, int end, int past, Mark operand, Mark from)
    {
        private readonly List<Value> _arguments = [];
        private Value? _argument;

        /// <summary>Whether what is taken next is a name of the path, not more of the text before it.</summary>
        private bool _divides;

        public ScanPathMeaning? Meaning { get; } = meaning;

        public Value? On { get; } = on;

        public int End { get; } = end;

        public int Past { get; } = past;

        /// <summary>How far the expression was worked out where the operand this is part of began.</summary>
        public Mark Operand { get; } = operand;

        /// <summary>How far it was where the argument being read began.</summary>
        public Mark From { get; private set; } = from;

        /// <summary>Whether an operand of the argument being read was taken, and no operator after it.</summary>
        public bool Taken { get; private set; }

        /// <summary>Whether the argument being read is a value not seen, whatever else it holds.</summary>
        public bool Passed { get; private set; }

        /// <summary>Takes <paramref name="value"/> as the next operand of the argument being read.</summary>
        public void Take(Value value)
        {
            _argument = _argument is null ? value : _argument.With(value, _divides);
            (Taken, _divides) = (true, false);
        }

        /// <summary>Takes an operator: what is taken next is a name of the path where it <paramref name="divides"/>, and else more of the text before it.</summary>
        public void Operate(bool divides) => (Taken, _divides) = (false, divides);

        /// <summary>Makes the argument being read a value not seen; answers what it came to as far as it was read.</summary>
        public Value Pass()
        {
            var value = _argument ?? Value.NotSeen();
            (_argument, Passed) = (Value.NotSeen(), true);
            return value;
        }

        /// <summary>Ends the argument being read: the next begins where the expression is worked out as far as <paramref name="from"/>.</summary>
        public void Next(Mark from)
        {
            _arguments.Add(_argument ?? Value.NotSeen());
            (_argument, _divides, From, Taken, Passed) = (null, false, from, false, false);
        }

        /// <summary>What each argument came to, in order, once all are read.</summary>
        public IReadOnlyList<Value> Arguments()
        {
            if (_argument is not null)
            {
                _arguments.Add(_argument);
            }

            return _arguments;
        }
    }

    /// <summary>
    /// What an operand, an argument or a group comes to, as <see cref="PathText"/> writes a path. Its text is in pieces,
    /// each linked to the one before it, so that another's is put after it, or takes its place, at no cost of its length,
    /// and going up from it costs the names that takes away: a value put in another is part of it from then on, and asked
    /// nothing more.
    /// </summary>
    private sealed class Value
    {
        private Piece? _first;
        private Piece? _last;

        /// <summary>
        /// The piece its text ended with, and how much of it, when its last name was last found not to be seen whole: so is
        /// the last name of whatever only adds to that name, and none of it is looked through again.
        /// </summary>
        private (Piece? Piece, int Length) _held;

        /// <summary>A value whose text is <paramref name="text"/>.</summary>
        /// <param name="text">The text, as <see cref="PathText"/> writes one.</param>
        /// <param name="isText">Whether it is text for certain (<see cref="IsText"/>).</param>
        /// <param name="composed">Whether the code makes it of more than one string as it is written.</param>
        public Value(string text, bool isText, bool composed = false)
        {
            (IsText, Composed) = (isText, composed);
            Put(text);
        }

        /// <summary>Whether it is text for certain - a string, what a call or a member makes a path of, what is put together with either - and never a number an operator reckons with.</summary>
        public bool IsText { get; private set; }

        /// <summary>Whether the code makes it of more than one string as it is written.</summary>
        public bool Composed { get; private set; }

        /// <summary>Whether it is one value that is not seen, and nothing else.</summary>
        public bool IsNotSeen => _first is { Length: 1 } only && only == _last && only.Text[0] == PathText.Unseen[0];

        /// <summary>Whether it begins at the file's own directory.</summary>
        private bool IsBeside => _first?.Text[0] == PathText.Here[0];

        /// <summary>Whether it ends with a separator.</summary>
        private bool EndsOpen => _last is { } end && end.Text[end.Length - 1] is '/' or '\\';

        /// <summary>
        /// Whether its last name is <c>.</c> or <c>..</c>: read back from its end over no more than the four characters
        /// that tell it, across its pieces, so it costs the same however long its text is.
        /// </summary>
        private bool EndsWithDots
        {
            get
            {
                const int Told = 4;
                Span<char> tail = stackalloc char[Told];
                var count = 0;

                for (var piece = _last; piece is not null && count < Told; piece = piece.Before)
                {
                    for (var at = piece.Length - 1; at >= 0 && count < Told; at--)
                    {
                        tail[Told - ++count] = piece.Text[at];
                    }
                }

                var end = tail[(Told - count)..];
                var dots = end.Length - end.TrimEnd('.').Length;

                // One dot or two, and before them nothing or a separator.
                return dots is 1 or 2 && (dots == end.Length || end[^(dots + 1)] is '/' or '\\');
            }
        }

        /// <summary>A value that is not seen.</summary>
        public static Value NotSeen() => new(PathText.Unseen, isText: false);

        /// <summary>Says a call or a member made a path of it: text, and no string as it is written.</summary>
        public Value AsPath()
        {
            (IsText, Composed) = (true, true);
            return this;
        }

        /// <summary>
        /// What an operator between it and <paramref name="value"/> comes to, or their standing side by side: names of one
        /// path where the operator <paramref name="divides"/>, else one text after the other - but where neither is text
        /// for certain, what they are reckoned to, which is not seen.
        /// </summary>
        public Value With(Value value, bool divides)
        {
            if (!IsText && !value.IsText)
            {
                return NotSeen();
            }

            if (divides)
            {
                return Join(value).AsPath();
            }

            Put(value);
            return AsPath();
        }

        /// <summary>It and <paramref name="value"/> as names of one path, as <see cref="PathText.Join"/> joins them: the latter alone where it begins at the file's own directory.</summary>
        public Value Join(Value value)
        {
            if (_first is null || value.IsBeside)
            {
                return value;
            }

            Put("/");
            Put(value);
            return this;
        }

        /// <summary>Puts <paramref name="value"/>'s text after its own.</summary>
        public void Put(Value value)
        {
            if (value._first is not { } first)
            {
                return;
            }

            first.Before = _last;
            (_first, _last) = (_first ?? first, value._last);
            _held = value._held.Piece is null ? _held : value._held;
        }

        /// <summary>
        /// Makes it the directory <paramref name="levels"/> above it, as <see cref="PathText.Up"/> does, which is given one
        /// name at a time, and once it climbs, every level left: each past one more than its file is directories down as
        /// good as the next, all nowhere in the tree.
        /// </summary>
        /// <param name="levels">How many directories up.</param>
        /// <param name="depth">How many directories down its file is.</param>
        public Value Up(long levels, int depth)
        {
            // What stands before a name is kept, and is one name more to it, whatever it is.
            const string Kept = "-";

            for (; levels > 0 && TakeName() is (var name, var follows); levels--)
            {
                var left = (int)Math.Min(levels, depth + 2L);

                if (!follows)
                {
                    Put(PathText.Up(name, left));
                    break;
                }

                if (PathText.Up($"{Kept}/{name}") != Kept)
                {
                    Put(PathText.Up($"{Kept}/{name}", left)[Kept.Length..]);
                    break;
                }
            }

            return this;
        }

        /// <summary>
        /// Makes it what an address is relative to it from: itself where it names a directory as an address does - it ends
        /// with a separator, or its last name is <c>.</c> or <c>..</c>, as <c>new URL('.', import.meta.url)</c>'s is - else
        /// the directory it is in (<see cref="Up"/>).
        /// </summary>
        /// <param name="depth">How many directories down its file is.</param>
        public Value Base(int depth) => EndsOpen || EndsWithDots ? this : Up(1, depth);

        /// <summary>Its whole text.</summary>
        public override string ToString()
        {
            var pieces = new Stack<Piece>();

            for (var piece = _last; piece is not null; piece = piece.Before)
            {
                pieces.Push(piece);
            }

            var text = new StringBuilder();

            foreach (var piece in pieces)
            {
                text.Append(piece.Text, 0, piece.Length);
            }

            return text.ToString();
        }

        /// <summary>
        /// Takes away the separators it ends with, then its last name and the separator before that: answers the name, and
        /// whether it followed one. <see langword="null"/> where that name is not seen whole, which is never taken away.
        /// </summary>
        private (string Name, bool Follows)? TakeName()
        {
            while (EndsOpen)
            {
                Cut(_last!, _last!.Length - 1);
            }

            var name = new Stack<string>();

            for (var piece = _last; piece is not null; piece = piece.Before)
            {
                var held = (piece, piece.Length) == _held;
                var at = held ? -1 : piece.Text.AsSpan(0, piece.Length).LastIndexOfAny('/', '\\', PathText.Unseen[0]);

                if (held || (at >= 0 && piece.Text[at] == PathText.Unseen[0]))
                {
                    _held = (_last, _last!.Length);
                    return null;
                }

                name.Push(piece.Text[(at + 1)..piece.Length]);

                if (at >= 0)
                {
                    Cut(piece, at);
                    return (string.Concat(name), true);
                }
            }

            (_first, _last) = (null, null);
            return (string.Concat(name), false);
        }

        /// <summary>Ends its text after <paramref name="length"/> characters of <paramref name="piece"/>.</summary>
        private void Cut(Piece piece, int length)
        {
            piece.Length = length;
            _last = length > 0 ? piece : piece.Before;
            _first = _last is null ? null : _first;
        }

        private void Put(string text)
        {
            if (text.Length > 0)
            {
                _last = new Piece(text, _last);
                _first ??= _last;
            }
        }

        /// <summary>A piece of a value's text, never empty.</summary>
        /// <param name="text">The text it was made of.</param>
        /// <param name="before">The piece before it; none where it is the first.</param>
        private sealed class Piece(string text, Piece? before)
        {
            public string Text { get; } = text;

            /// <summary>How many of its text's first characters are left.</summary>
            public int Length { get; set; } = text.Length;

            public Piece? Before { get; set; } = before;
        }
    }
}
