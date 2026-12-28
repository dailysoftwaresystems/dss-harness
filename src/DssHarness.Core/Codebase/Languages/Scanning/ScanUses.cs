using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages.Scanning;

/// <summary>What code does with a variable where it names it (<see cref="ScanUses"/>).</summary>
internal enum ScanUse
{
    /// <summary>It surely reads its value and hands it to nothing that could change it.</summary>
    Reads,

    /// <summary>It may give it another value, or change what it holds: whatever no closed list says is another.</summary>
    Gives,

    /// <summary>It surely gives it a value, whatever it had, and reads nothing of that: a name alone before a plain <c>=</c>.</summary>
    Sets,

    /// <summary>It gives it a value, or a member or an element of it, by a pattern, by a list of names or by a loop, or declares it: as <see cref="Gives"/>, and the name may be the code's own.</summary>
    Binds,

    /// <summary>It names no variable: a key, a type a static member is reached through.</summary>
    None,
}

/// <summary>
/// What code does with each variable it names, told by the signs alone, one way for every language. The default is that it may
/// give the variable a value - a call made on it or handed it, a member, an element, a cast, a cascade, a pattern, another name for
/// it, and any shape nobody thought of -, so what is taken wrongly chooses a test too many and never one too few. What surely only
/// reads it is a closed list: an operand of an operator that makes a new value, a condition, an index, a part of a text, and
/// what a test is registered with.
/// </summary>
internal sealed class ScanUses
{
    /// <summary>The operators that make a value of their own of what they are given.</summary>
    private static readonly HashSet<string> Making = new(StringComparer.Ordinal)
    {
        "+", "-", "*", "/", "%", "**", "//", "~", "^", "|", "<", ">", "<=", ">=", "<=>", "<>", "==", "===", "!=", "!==", "typeof", "instanceof", "is", "not",
    };

    /// <summary>The words that read what follows them, and keep it nowhere.</summary>
    private static readonly HashSet<string> Reading = new(StringComparer.Ordinal) { "if", "elif", "elseif", "while", "assert", "echo", "print", "typeof", "not", "when" };

    /// <summary>What asks no more of the values around it than whether they are true.</summary>
    private static readonly HashSet<string> Asking = new(StringComparer.Ordinal) { "&&", "||", "and", "or" };

    /// <summary>The words a value or a pattern stands after, and that are none.</summary>
    private static readonly HashSet<string> Before = new(StringComparer.Ordinal)
    {
        "return", "in", "of", "typeof", "else", "do", "case", "throw", "yield", "await", "async", "new", "const", "let", "var", "final", "late", "and", "or", "not", "is", "as", "lambda", "function", "fn", "delete", "void",
        "echo", "print", "assert", "if", "elif", "while", "for", "with", "raise", "del", "default", "extends", "instanceof",
    };

    /// <summary>The words that may stand past a name and go on with it, where any other name past one says that the first is a type.</summary>
    private static readonly HashSet<string> Onward = new(StringComparer.Ordinal) { "satisfies", "from", "when", "on" };

    private readonly ScannedText _scan;
    private readonly bool _keys;
    private readonly bool _lines;
    private readonly Func<int, int> _codeOpen;
    private readonly Func<int, (int From, int To)> _statement;
    private readonly Func<int, bool> _registers;
    private readonly string _keeping;
    private readonly bool _taken;

    /// <summary>The nearest sign before each token that gives a value, among the tokens of its own bracket up to a comma: what stands there is, or is a part of, what is given; -1 where none is.</summary>
    private readonly int[] _given;

    /// <summary>Each <c>in</c> before what a loop goes over, where its <c>for</c> stands in no parentheses: a comprehension's.</summary>
    private readonly HashSet<int> _over = [];

    /// <summary>What stands in a condition that no parentheses hold, as Python's from its <c>if</c> to its <c>:</c>, in no bracket of it.</summary>
    private readonly HashSet<int> _heads = [];

    /// <summary>The names such a loop gives a value.</summary>
    private readonly HashSet<int> _targets = [];

    /// <summary>Where the values that operators join from one to the next begin and end, for each token among them; none where no operator of the language makes what holds the same (<see cref="_keeping"/>).</summary>
    private readonly (int From, int Last)[] _joined;

    /// <summary>The bracket each token stands in, the innermost; -1 for none.</summary>
    private readonly int[] _around;

    /// <summary>The next sign after each token that gives what stands before it a value, among the tokens of its own bracket and its own piece of the statement; -1 where none is.</summary>
    private readonly int[] _sign;

    /// <summary>For each <c>&gt;</c> that ends the type a value past it is taken for, as <c>&lt;any&gt;state</c> is in TypeScript, where that begins.</summary>
    private readonly Dictionary<int, int> _casts = [];

    /// <summary>The names of a type a declaration writes past a <c>:</c>, before what it gives.</summary>
    private readonly HashSet<int> _typed = [];

    /// <summary>What each bracket's whole value is used for, once asked.</summary>
    private readonly Dictionary<int, ScanUse> _known = [];

    /// <param name="scan">The code.</param>
    /// <param name="keys">Whether it is PHP's, whose <c>.</c> joins texts and whose <c>&amp;</c> before a name makes a reference.</param>
    /// <param name="lines">Whether its blocks are told by its lines, as Python's, whose <c>,</c> parts what one <c>=</c> gives.</param>
    /// <param name="codeOpen">Where the block of code a token stands in begins; -1 where that is all of it.</param>
    /// <param name="statement">Where the statement a token stands in begins and ends.</param>
    /// <param name="registers">Whether a bracket opens what a test is registered with, which that is handed once the file is loaded.</param>
    /// <param name="keeping">The operators, a space between, that may make a list or a map which holds what those they are given do.</param>
    /// <param name="taken">Whether it is the code of a text that is handed its value, as a tag's template and markup are.</param>
    public ScanUses(ScannedText scan, bool keys, bool lines, Func<int, int> codeOpen, Func<int, (int From, int To)> statement, Func<int, bool> registers, string keeping = "", bool taken = false)
    {
        (_scan, _keys, _lines, _codeOpen, _statement, _registers, _keeping, _taken) = (scan, keys, lines, codeOpen, statement, registers, $" {keeping} ", taken);
        _around = new int[scan.Count];
        _given = new int[scan.Count];
        _joined = new (int From, int Last)[keeping.Length > 0 ? scan.Count : 0];
        _sign = new int[scan.Count];
        var open = new Stack<int>();

        for (var at = 0; at < scan.Count; at++)
        {
            Work.Step();

            if (open.TryPeek(out var last) && scan.Match(last) == at)
            {
                open.Pop();
            }

            _around[at] = open.TryPeek(out var holder) ? holder : -1;

            if (scan.Opens(at) && scan.Match(at) > at)
            {
                open.Push(at);
            }
        }

        // A < after no value begins a type; -1 for the bracket or the statement it stands in.
        var types = new Stack<int>();

        for (var at = 0; at < scan.Count && !keys && !lines; at++)
        {
            Work.Step();

            if (scan.Opens(at))
            {
                types.Push(-1);
            }
            else if (scan.Is(at, ";"))
            {
                while (types.TryPeek(out var type) && type >= 0)
                {
                    types.Pop();
                }
            }
            else if (scan.Match(at) is >= 0 and var opened && opened < at)
            {
                while (types.TryPop(out var type) && type >= 0)
                {
                }
            }
            else if (scan.Is(at, "<") && !IsValue(scan.Previous(at), statement(at).From))
            {
                types.Push(at);
            }
            else if (scan.Is(at, ">") && types.TryPeek(out var begun) && begun >= 0)
            {
                _casts[at] = types.Pop();
            }
        }

        if (!keys)
        {
            Types();
        }

        var signs = new Stack<int>([-1]);

        for (var at = scan.Count - 1; at >= 0; at--)
        {
            Work.Step();

            if (scan.Opens(at) && scan.Match(at) > at)
            {
                signs.Pop();
            }

            _sign[at] = signs.Peek();

            if (scan.Match(at) is >= 0 and var opener && opener < at)
            {
                signs.Push(-1);
            }
            else if (scan.Is(at, ";") || scan.Is(at, ":") || scan.Is(at, "?") || (scan.Is(at, ",") && !(lines && signs.Count == 1)))
            {
                signs.Pop();
                signs.Push(-1);
            }
            else if (IsSign(at))
            {
                signs.Pop();
                signs.Push(at);
            }
        }

        Read();
    }

    /// <summary>Tells, bracket by bracket, what stands after a sign (<see cref="_given"/>), what a comprehension goes over, and what operators join.</summary>
    private void Read()
    {
        // The bracket under way: the last sign, the for of a comprehension, the first of what is joined and the statement it is in.
        var open = new Stack<(int Sign, int For, int First, int Statement)>();
        open.Push((-1, -1, -1, -1));
        var condition = false;

        for (var at = 0; at < _scan.Count; at++)
        {
            Work.Step();

            if (_scan.Match(at) is >= 0 and var opener && opener < at)
            {
                if (open.Count > 1)
                {
                    Join(open.Pop().First, at);
                }

                _given[at] = open.Peek().Sign;
                continue;
            }

            var (sign, loop, first, statement) = open.Peek();

            if (_statement(at).From is var begins && begins != statement)
            {
                Join(first, at);
                (sign, loop, first, statement) = (-1, -1, -1, begins);
            }

            _given[at] = sign;
            var opens = _scan.Opens(at) && _scan.Match(at) > at;

            if (_lines && open.Count == 1)
            {
                condition = begins == at ? Reading.Contains(_scan.Text(at)) : condition && !_scan.Is(at, ":");

                if (condition)
                {
                    _heads.Add(at);
                }
            }

            if (_scan.Is(at, ",") || _scan.Is(at, ";"))
            {
                sign = -1;
            }
            else if (IsSign(at) || (at > 0 && _scan.Text(at).EndsWith('=') && !Makes(at)))
            {
                sign = at;
            }
            else if (_scan.Is(at, "for") && !Reached(_scan, at, _keys) && (_lines || !_scan.Is(_scan.Next(at), "(")))
            {
                loop = at;
            }
            else if (_scan.Is(at, "in") && loop >= 0)
            {
                _over.Add(at);

                for (var target = loop + 1; target < at; target++)
                {
                    _targets.Add(target);
                }

                loop = -1;
            }

            if (opens || Joins(at))
            {
                first = first < 0 ? at : first;
            }
            else
            {
                Join(first, at);
                first = -1;
            }

            open.Pop();
            open.Push((sign, loop, first, statement));

            if (opens)
            {
                open.Push((-1, -1, -1, begins));
            }
        }

        Join(open.Peek().First, _scan.Count);
    }

    /// <summary>Whether the token at <paramref name="at"/> is one of a value, or of an operator that is given two and compares none.</summary>
    private bool Joins(int at)
        => _scan.IsName(at) ? Reached(_scan, at, _keys) || !Before.Contains(_scan.Text(at))
            : _scan[at].Kind is ScanTokenKind.Text or ScanTokenKind.Number || (_scan[at].Kind == ScanTokenKind.Punctuation && _scan.Text(at) is "+" or "-" or "*" or "/" or "%" or "**" or "//" or "~/" or "~" or "^" or "|" or "&" or "." or "?." or "->" or "?->" or "::" or "!" && !IsSign(at));

    private void Join(int first, int past)
    {
        if (first >= 0 && _joined.Length > 0 && _scan.Previous(past) is var last && last > first)
        {
            for (var at = first; at <= last; at = _scan.Opens(at) && _scan.Match(at) > at ? _scan.Match(at) + 1 : at + 1)
            {
                Work.Step();
                _joined[at] = (first, last);
            }
        }
    }

    /// <summary>Whether the operator at <paramref name="at"/> may make what holds the same as what it is given: none that has a text or a number beside it, but one that repeats.</summary>
    private bool Keeps(int at, int other)
        => _keeping.Contains($" {_scan.Text(at)} ", StringComparison.Ordinal) && (_scan.Is(at, "*") || other < 0 || other >= _scan.Count || _scan[other].Kind is not (ScanTokenKind.Text or ScanTokenKind.Number));

    /// <summary>Whether a value that stands between <paramref name="before"/> and <paramref name="after"/>, in a condition that begins past <paramref name="opener"/>, is all of that, or one of those it asks after.</summary>
    private bool IsAsked(int opener, int before, int after)
        => (before < 0 || before == opener || Asking.Contains(_scan.Text(before)) || _scan.Is(before, "not") || (_scan.Is(before, "in") && !_over.Contains(before)))
            && (after < 0 || after == (opener >= 0 ? _scan.Match(opener) : -1) || Asking.Contains(_scan.Text(after)) || _scan.Is(after, ";") || _scan.Is(after, ":") || _scan.Is(after, "else") || _scan.Is(after, "in") || _scan.Is(after, "not"));

    /// <summary>Tells the names each declaration writes for a type: past a <c>:</c> up to its <c>=</c>, where a <c>let</c>, a <c>const</c> or a <c>var</c> begins it, and in Python where a name does or a parameter stands.</summary>
    private void Types()
    {
        // In each bracket: the colon under way, where the declaration begins, -2 once a sign has given it its value, and its statement.
        var open = new Stack<(int Colon, int First, int Statement)>([(-1, -1, -1)]);

        for (var at = 0; at < _scan.Count; at++)
        {
            Work.Step();

            if (_scan.Match(at) is >= 0 and var opener && opener < at)
            {
                if (open.Count > 1)
                {
                    open.Pop();
                }

                continue;
            }

            var (colon, first, statement) = open.Pop();

            if (_statement(at).From is var begins && begins != statement)
            {
                (colon, first) = (-1, -1);
            }

            first = first == -1 ? at : first;

            if (_scan.Is(at, ",") || _scan.Is(at, ";"))
            {
                (colon, first) = (-1, -1);
            }
            else if (IsSign(at))
            {
                for (var type = colon + 1; colon >= 0 && type < at; type++)
                {
                    _typed.Add(type);
                }

                (colon, first) = (-1, -2);
            }
            else if (_scan.Is(at, ":") && colon < 0 && first >= 0 && (_lines ? _scan.IsName(first) && !Before.Contains(_scan.Text(first)) && _scan.Text(first) is not ("try" or "except" or "finally" or "class" or "def") && _scan.Next(first) == at : _scan.Is(first, "let") || _scan.Is(first, "const") || _scan.Is(first, "var")))
            {
                colon = at;
            }

            open.Push((colon, first, begins));

            if (_scan.Opens(at) && _scan.Match(at) > at)
            {
                open.Push((-1, -1, begins));
            }
        }
    }

    /// <summary>Whether the name at <paramref name="at"/>, which is surely given a value (<see cref="ScanUse.Sets"/>), is given a text or a number and no more: nothing changes that but another gift to the name.</summary>
    public bool IsPlain(int at)
    {
        var ends = _statement(at).To;
        var sign = _sign[at] >= 0 ? _sign[at] : _scan.Is(_scan.Next(at), ":") ? _sign[_scan.Next(_scan.Next(at))] : -1;

        return sign >= 0 && _scan.Next(sign) is var value && value < ends && (_scan[value].Kind == ScanTokenKind.Number || (_scan[value].Kind == ScanTokenKind.Text && _scan.Text(value)[0] is not ('<' or '/')))
            && (_scan.Next(value) is var past && (past >= ends || past >= _scan.Count || _scan.Is(past, ";")));
    }

    /// <summary>Whether a sign that gives a value begins at <paramref name="at"/>, no <c>++</c>, and no part of a comparison.</summary>
    private bool IsSign(int at)
        => _scan[at].Kind == ScanTokenKind.Punctuation && ScanGiven.After(_scan, at) is not null && !Steps(at)
            && !(at > 0 && _scan.Is(at, "=") && _scan[at - 1].End == _scan[at].Start && _scan.Text(at - 1) is "=" or "!" or "<" or ">");

    private bool Steps(int at) => _scan.Text(at) is "++" or "--" || (_scan.Text(at) is "+" or "-" && _scan.Is(at + 1, _scan.Text(at)) && _scan[at + 1].Start == _scan[at].End);

    /// <summary>Whether the name at <paramref name="at"/> is reached through what stands before it, its type aside.</summary>
    public static bool Reached(ScannedText scan, int at, bool keys)
        => scan.Previous(at) is var before and >= 0 && ((!keys && scan.Is(before, ".")) || scan.Is(before, "?.") || scan.Is(before, "->") || scan.Is(before, "?->"));

    /// <summary>What the code does with the variable named at <paramref name="at"/>, reached through nothing but its type.</summary>
    public ScanUse Of(int at)
    {
        var after = _scan.Next(at);

        if (_scan.Is(after, "::"))
        {
            return ScanUse.None;
        }

        var from = _scan.Previous(at) is var before && _scan.Is(before, "::") ? _scan.Previous(before) : at;

        // { mode: 1 }, and { mode: 1 } as a statement's label.
        if (_scan.Is(after, ":") && _around[at] is >= 0 and var holder && _scan.Is(holder, "{") && holder != _codeOpen(at) && (_scan.Previous(from) == holder || _scan.Is(_scan.Previous(from), ",")))
        {
            return ScanUse.None;
        }

        // [at for at in cases]
        if (_targets.Contains(at) && !_scan.Is(after, "[") && !(_scan.IsName(_scan.Next(after)) && Reached(_scan, _scan.Next(after), _keys)))
        {
            return ScanUse.Binds;
        }

        // String held = ..., held: String = ...: a type.
        if ((after < _statement(at).To && _scan.IsName(after) && _scan[at].Kind == ScanTokenKind.Name && !Before.Contains(_scan.Text(after)) && !Onward.Contains(_scan.Text(after)) && !_keys) || _typed.Contains(at))
        {
            return ScanUse.None;
        }

        // let held; and const held = ...: the code's own, whatever stands past it.
        return Sets(from, at) ? ScanUse.Sets
            : _scan.Previous(from) is var word && (_scan.Is(word, "let") || _scan.Is(word, "const") || _scan.Is(word, "var") || _scan.Is(word, "final") || _scan.Is(word, "late")) ? ScanUse.Binds
            : Of(from, at);
    }

    /// <summary>Whether the name at <paramref name="at"/>, its type at <paramref name="from"/>, stands alone before a plain <c>=</c>, with nothing before it in its statement but what declares it, or another such.</summary>
    private bool Sets(int from, int at)
    {
        var (begins, ends) = _statement(at);
        var next = _scan.Next(at);
        var before = _scan.Previous(from);
        var bracket = _around[at];

        if ((bracket > _codeOpen(at) && !(_scan.Is(bracket, "(") && IsLoop(bracket))) || next >= ends)
        {
            return false;
        }

        // held: string = ..., in TypeScript, and in Python.
        var typed = _scan.Is(next, ":") && _scan.Next(next) is var type && type < ends && _sign[type] is >= 0 and var sign && sign < ends && ScanGiven.After(_scan, sign) is true
            && (_lines ? before < begins : _scan.Is(before, "let") || _scan.Is(before, "const") || _scan.Is(before, "var"));

        if (!typed && !(IsSign(next) && ScanGiven.After(_scan, next) is true))
        {
            return false;
        }

        return before < begins || before == bracket || _scan.IsName(before) || (_scan.Is(before, "=") && IsSign(before)) || _scan.Is(before, ",") || _scan.Is(before, ">") || _scan.Is(before, "}") || _scan.Is(before, ";")
            || (_scan.Is(before, ":") && (_lines || _scan.Is(begins, "case") || _scan.Is(begins, "default"))) || (_scan.Is(before, ")") && IsHeader(_scan.Match(before)));
    }

    /// <summary>What is done with the value that stands from <paramref name="from"/> to <paramref name="last"/>, a name or a bracket: outward, by what stands about it, to where that is told.</summary>
    private ScanUse Of(int from, int last)
    {
        var passed = new List<int>();
        var use = ScanUse.Gives;

        while (true)
        {
            Work.Step();
            var (begins, ends) = _statement(from);
            var after = Next(last, ends);

            // Its members and its elements, and what TypeScript and Dart say of it: state.at[0]!.
            while (after >= 0)
            {
                if (_scan.Is(after, "[") && _scan.Match(after) > after)
                {
                    last = _scan.Match(after);
                }
                else if (_scan.IsName(_scan.Next(after)) && Reached(_scan, _scan.Next(after), _keys) && _scan.Previous(_scan.Next(after)) == after)
                {
                    last = _scan.Next(after);
                }
                else if (_scan.Is(after, "!") && !_scan.Is(after + 1, "="))
                {
                    last = after;
                }
                else if (_scan.Is(after, "?") && _scan.Is(after + 1, "[") && _scan[after].End == _scan[after + 1].Start)
                {
                    last = after;
                }
                else
                {
                    break;
                }

                after = Next(last, ends);
            }

            var before = _scan.Previous(from) is var previous && previous >= begins ? previous : -1;
            var bracket = _around[from];
            var whole = bracket <= _codeOpen(from);

            // A pattern, or the name alone, where it is not sure that it is set.
            if (after >= 0 && IsSign(after))
            {
                use = ScanUse.Binds;
                break;
            }

            // A call of it, or on it; a text after it, as a template's tag; a cascade.
            if (after >= 0 && Steps(after))
            {
                use = ScanUse.Binds;
                break;
            }

            if (after >= 0 && (_scan.Is(after, "(") || (_scan[after].Kind == ScanTokenKind.Text && _scan[last].End == _scan[after].Start) || _scan.Is(after, "..") || _scan.Is(after, "?..")))
            {
                break;
            }

            // ++it, delete it, a reference to it.
            if (ScanGiven.Before(_scan, from) >= 0 || (before >= 0 && (_scan.Is(before, "delete") || _scan.Is(before, "del") || (_keys && _scan.Is(before, "&")))))
            {
                use = ScanUse.Binds;
                break;
            }

            // <any>state, in TypeScript: what is done with that.
            if (before >= 0 && _casts.TryGetValue(before, out var cast) && cast >= begins)
            {
                from = cast;
                continue;
            }

            // Left of a sign, with whatever stands between: a pattern, a list of names.
            if (_sign[last] is >= 0 and var sign && (!whole || sign < ends))
            {
                use = ScanUse.Binds;
                break;
            }

            // for (held of ...), for held in ...:, ... as held.
            if ((after >= 0 && (_scan.Is(after, "of") || _scan.Is(after, "in")) && (whole ? _scan.Is(begins, "for") || _scan.Is(begins, "async") : _scan.Is(bracket, "(") && IsLoop(bracket)))
                || (before >= 0 && (_scan.Is(before, "as") || (_scan.Is(before, "=>") && !whole && _scan.Is(bracket, "(") && IsLoop(bracket)))))
            {
                use = ScanUse.Binds;
                break;
            }

            // What an operator makes of it: its own, or what holds the same as that does; and one whose value nothing takes is there for
            // what it does: state << 'b'. The code of a text is that text's.
            var (left, right) = (before >= 0 && Makes(before) && !Spreads(before, begins), after >= 0 && Makes(after));

            if ((left && Keeps(before, _scan.Previous(before))) || (right && Keeps(after, _scan.Next(after))))
            {
                var (first, end) = _joined[from];

                if (end > first && (first < from || end > last))
                {
                    (from, last) = (first, end);
                    continue;
                }
            }

            if (left || right || (after >= 0 && _scan.Is(after, "?")))
            {
                use = whole && before < 0 && !_scan.Is(after, "?") && (begins > 0 || ends < _scan.Count) ? ScanUse.Gives : ScanUse.Reads;
                break;
            }

            // held = state, wherever that stands; for at in state.
            if (_given[from] >= 0 || (before >= 0 && _over.Contains(before)))
            {
                break;
            }

            if (whole)
            {
                // A value alone, and one a condition asks after, or a text is made of.
                use = _taken || _scan.Is(_codeOpen(from), "=>") ? ScanUse.Gives
                    : before < 0 ? Alone(begins, before, after)
                    : ((_scan.IsName(before) && Reading.Contains(_scan.Text(before))) || (_heads.Contains(from) && IsAsked(-1, before, -1))) && IsAsked(-1, -1, after) ? ScanUse.Reads
                    : ScanUse.Gives;
                break;
            }

            if (_known.TryGetValue(bracket, out var known))
            {
                use = known;
                break;
            }

            if (_scan.Is(bracket, "(") && Holder(bracket) is { } called)
            {
                use = called ? (_registers(bracket) ? ScanUse.Reads : ScanUse.Gives)
                    : IsLoop(bracket) ? (_scan.Is(before, ";") && IsAsked(bracket, -1, after) ? ScanUse.Reads : ScanUse.Gives)
                    : _scan.Text(_scan.Previous(bracket)) is not ("switch" or "match") && IsAsked(bracket, before, after) ? ScanUse.Reads
                    : ScanUse.Gives;
                break;
            }

            // An index of a value.
            if (_scan.Is(bracket, "[") && Follows(bracket))
            {
                use = ScanUse.Reads;
                break;
            }

            // An object, a list, or brackets around a value: what is done with that. A comma's own place says nothing else of it.
            passed.Add(bracket);
            (from, last) = (bracket, _scan.Match(bracket));
        }

        foreach (var bracket in passed)
        {
            _known.TryAdd(bracket, use);
        }

        return use;
    }

    /// <summary>What is done with a value that nothing stands before: nothing, but where a comma or a word goes on with it.</summary>
    private ScanUse Alone(int begins, int before, int after)
        => before < 0 && begins >= 0 && after >= 0 && !_scan.Is(after, ";") && !_scan.Is(after, "&&") && !_scan.Is(after, "||") && !_scan.Is(after, "}") && !_scan.Is(after, "?>") ? ScanUse.Gives : ScanUse.Reads;

    /// <summary>The token past <paramref name="last"/> in the statement that ends at <paramref name="ends"/>; -1 where none is.</summary>
    private int Next(int last, int ends) => _scan.Next(last) is var next && next < ends && next < _scan.Count ? next : -1;

    /// <summary>Whether the sign at <paramref name="at"/> is one of a <c>&lt;&lt;</c> or a <c>&gt;&gt;</c>, which a type may have add to what it holds.</summary>
    private bool IsShift(int at)
        => _scan.Text(at) is "<" or ">" && ((_scan.Is(at + 1, _scan.Text(at)) && _scan[at + 1].Start == _scan[at].End) || (at > 0 && _scan.Is(at - 1, _scan.Text(at)) && _scan[at - 1].End == _scan[at].Start));

    /// <summary>Whether the token at <paramref name="at"/> is an operator that makes a new value of what it is given.</summary>
    private bool Makes(int at)
        => (Making.Contains(_scan.Text(at)) && !IsShift(at)) || (_keys && (_scan.Is(at, ".") || _scan.Is(at, "&&") || _scan.Is(at, "||"))) || _scan.Is(at, "!")
            || (_scan.Is(at, "=") && at > 0 && _scan[at - 1].End == _scan[at].Start && _scan.Text(at - 1) is "=" or "!" or "<" or ">") || (_scan.Is(at, "=") && _scan.Is(at + 1, "=") && _scan[at + 1].Start == _scan[at].End);

    /// <summary>Whether the <c>*</c> or the <c>**</c> at <paramref name="at"/> stands before what a call is given piece by piece, as Python writes it, and multiplies nothing.</summary>
    private bool Spreads(int at, int begins) => (_scan.Is(at, "*") || _scan.Is(at, "**")) && !IsValue(_scan.Previous(at), begins);

    /// <summary>Whether a value may end at <paramref name="at"/>, in the statement that begins at <paramref name="begins"/>.</summary>
    private bool IsValue(int at, int begins)
        => at >= begins && at >= 0 && (_scan.IsName(at) ? !Before.Contains(_scan.Text(at)) : _scan[at].Kind is ScanTokenKind.Number or ScanTokenKind.Text || _scan.Is(at, "]") || (_scan.Is(at, ")") && !IsHeader(_scan.Match(at))));

    /// <summary>Whether the parenthesis at <paramref name="open"/> opens what a statement runs by: the condition of an <c>if</c>.</summary>
    private bool IsHeader(int open) => open >= 0 && Holder(open) is false;

    /// <summary>Whether the parenthesis at <paramref name="open"/> opens what a call is given (<see langword="true"/>), or what a statement runs by (<see langword="false"/>); <see langword="null"/> where it only holds a value.</summary>
    private bool? Holder(int open)
    {
        if (_scan.Previous(open) is not (var before and >= 0))
        {
            return null;
        }

        if (_scan.IsName(before) && !Reached(_scan, before, _keys))
        {
            var word = _scan.Text(before);

            if (word is "if" or "elseif" or "while" or "switch" or "for" or "foreach" or "catch" or "elif" || (word == "await" && _scan.Is(_scan.Previous(before), "for")))
            {
                return false;
            }

            if (Before.Contains(word))
            {
                return null;
            }
        }

        return Follows(open) ? true : null;
    }

    /// <summary>Whether <paramref name="open"/> opens what a loop goes over.</summary>
    private bool IsLoop(int open) => _scan.Previous(open) is >= 0 and var before && (_scan.Is(before, "for") || _scan.Is(before, "foreach") || (_scan.Is(before, "await") && _scan.Is(_scan.Previous(before), "for")));

    /// <summary>Whether what stands before the bracket at <paramref name="open"/> is a value or a type, which it is of.</summary>
    private bool Follows(int open)
    {
        var before = _scan.Previous(open);
        var begins = _statement(open).From;

        return IsValue(before, begins) || (before >= begins && before >= 0 && _scan.IsName(before) && Reached(_scan, before, _keys))
            || (before >= begins && (_scan.Is(before, "?.") || (_scan.Is(open, "(") && _scan.Is(before, ">")) || (_scan.Text(before) is "!" or "?" && _scan[before].End == _scan[open].Start && _scan[_scan.Previous(before) is >= 0 and var value ? value : before].End == _scan[before].Start && IsValue(_scan.Previous(before), begins))));
    }
}
