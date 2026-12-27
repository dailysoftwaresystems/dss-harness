using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What each variable of a PHP file's code is at each place of it, where the code itself says so on every way to that place: a
/// parameter's declared class, what a variable was last given, what a closure or an arrow function takes of the code around it.
/// Where two ways to a place give it otherwise - a branch, a loop's turn before, a <c>try</c> left half-way - it is of none; so is
/// one another name may change: taken by reference, <c>global</c> or <c>static</c>, or in code that may write any variable by a
/// name it computes (<c>extract</c>, <c>$$name</c>, <c>eval</c>, an inclusion) or jumps (<c>goto</c>). Where a test
/// <c>$x instanceof T</c> is proved to hold, it is a <c>T</c> too; and past a test's <c>assertInstanceOf(T::class, $x)</c>, where what is called is PHPUnit's.
/// </summary>
/// <remarks>
/// <para>
/// One pass over the tokens finds the scopes - PHP's variables are a function's, a closure's, or the file's - the blocks that may
/// not run, the loops, and each place a variable is given a value, in the order they take effect: a value given takes effect where
/// the expression that gives it ends, so what that expression reads is what the variable was before. The reader then asks in the
/// text's order, and each of those is applied once as the asking passes it, so the whole costs the length of the text.
/// </para>
/// <para>
/// A value given as a statement of its own replaces what the variable was, up to its block's end; given anywhere else - in a
/// condition, after <c>&amp;&amp;</c>, under an <c>if</c> with no braces - it may be given or not. Past a block that may not run, the
/// variable is what it was before and every value it had in the block, where they are one. In a loop, a value given further on may
/// be what the place reads the next time round. What is said of a place is never more than the code says; it may be less.
/// </para>
/// <para>
/// A test proves its class where the code runs only when it held: what is joined to it by <c>&amp;&amp;</c>, the middle of its
/// conditional operator, the block of its <c>if</c> or its <c>while</c>; one denied, what is joined to it by <c>||</c>, the last of its
/// conditional operator, the other branches of its <c>if</c>, and what follows an <c>if</c> whose block always leaves. Each test is held
/// in the one place its condition stands, moved with it whole as the condition is read outwards, so a condition costs its length.
/// The variable is what it was before past all of those, and what it is given is what it is from there on.
/// </para>
/// <para>
/// What only another file says is left to the linker, as a condition of what is said here (<see cref="ExtractUnless"/>): a function of
/// the repository's that takes by reference the variable given to it (<see cref="ExtractChange"/>), and one that names a variable of
/// the file's top as a global, which may change it whenever any code runs.
/// </para>
/// </remarks>
internal sealed class PhpVariables
{
    /// <summary>The operators that give the variable before them a value; a shift's, which no object takes, is none.</summary>
    private static readonly HashSet<string> Assigns = new(StringComparer.Ordinal)
    {
        "=", "+=", "-=", "*=", "/=", ".=", "%=", "**=", "&=", "|=", "^=", "??=",
    };

    /// <summary>PHP's own functions that write a variable given to them, which may have held anything, by the places of those arguments.</summary>
    private static readonly Dictionary<string, int[]> Writing = new(StringComparer.OrdinalIgnoreCase)
    {
        ["preg_match"] = [2], ["preg_match_all"] = [2], ["preg_replace"] = [4], ["preg_replace_callback"] = [4], ["preg_replace_callback_array"] = [3],
        ["str_replace"] = [3], ["str_ireplace"] = [3], ["similar_text"] = [2], ["sscanf"] = [2, 3, 4, 5, 6, 7, 8], ["parse_str"] = [1], ["mb_parse_str"] = [1],
        ["settype"] = [0], ["exec"] = [1, 2], ["system"] = [1], ["passthru"] = [1], ["proc_open"] = [2], ["getopt"] = [2], ["is_callable"] = [2],
        ["fsockopen"] = [2, 3], ["pfsockopen"] = [2, 3], ["stream_socket_client"] = [1, 2], ["stream_socket_server"] = [1, 2], ["stream_select"] = [0, 1, 2],
        ["getimagesize"] = [1], ["headers_sent"] = [0, 1], ["dns_get_record"] = [2, 3], ["getmxrr"] = [1, 2], ["curl_multi_exec"] = [1],
        ["openssl_sign"] = [1], ["openssl_encrypt"] = [5], ["openssl_seal"] = [1, 2, 5], ["openssl_open"] = [1], ["openssl_private_encrypt"] = [1],
        ["openssl_public_encrypt"] = [1], ["openssl_private_decrypt"] = [1], ["openssl_public_decrypt"] = [1], ["openssl_pkey_export"] = [1],
        ["openssl_csr_export"] = [1], ["openssl_x509_export"] = [1], ["openssl_pkcs12_export"] = [1], ["openssl_pkcs12_read"] = [1],
        ["openssl_random_pseudo_bytes"] = [1], ["socket_recv"] = [1], ["socket_recvfrom"] = [1, 4, 5], ["socket_getsockname"] = [1, 2], ["socket_getpeername"] = [1, 2],
        ["pcntl_wait"] = [0], ["pcntl_waitpid"] = [1], ["apcu_fetch"] = [1], ["flock"] = [2], ["ftp_alloc"] = [2],
    };

    /// <summary>The functions and the constructs that may write any variable of the code they stand in.</summary>
    private static readonly HashSet<string> WritingAny = new(StringComparer.OrdinalIgnoreCase) { "extract", "eval", "include", "include_once", "require", "require_once" };

    /// <summary>The words an expression may begin after.</summary>
    private static readonly HashSet<string> BeforeValue = new(StringComparer.OrdinalIgnoreCase) { "return", "yield", "echo", "print", "case", "throw", "else", "do" };

    /// <summary>The words a statement that leaves the block it stands in begins with.</summary>
    private static readonly HashSet<string> Leaving = new(StringComparer.OrdinalIgnoreCase) { "return", "throw", "continue", "break", "exit", "die" };

    /// <summary>The words before a parenthesis that is no call's.</summary>
    private static readonly HashSet<string> NoCalls = new(StringComparer.OrdinalIgnoreCase)
    {
        "if", "elseif", "while", "for", "foreach", "switch", "match", "catch", "declare", "isset", "empty", "unset", "list", "array", "exit", "die", "echo", "print",
        "return", "yield", "case", "throw", "else", "do", "and", "or", "xor", "clone", "use", "function", "fn", "instanceof", "include", "include_once", "require", "require_once", "eval",
    };

    /// <summary>The words a reference's <c>&amp;</c> may follow, which are no value it would join as an operator.</summary>
    private static readonly HashSet<string> BeforeReference = new(StringComparer.OrdinalIgnoreCase) { "as", "return", "yield", "echo", "print", "and", "or", "xor", "case" };

    /// <summary>The method of PHPUnit's that asserts what class a value is of.</summary>
    private const string InstanceAssertion = "assertInstanceOf";

    private readonly InterpolatedText _text;
    private readonly ScannedText _scan;
    private readonly Func<int, int, ExtractQualifier?> _value;
    private readonly Func<int, int, ExtractQualifier?> _type;
    private readonly Func<int, QualifiedName?> _class;

    /// <summary>For each class a test's assertion is called on, the condition that what is called is PHPUnit's (<see cref="Asserting"/>).</summary>
    private readonly Dictionary<QualifiedName, int> _asserting = [];
    private readonly List<Event> _events = [];
    private readonly List<Loop> _loops = [];
    private readonly Stack<Scope> _scopes = new();
    private readonly List<ExtractUnless> _unless = [];
    private readonly Scope _file;
    private readonly List<(int At, string Name)> _rebound = [];
    private readonly HashSet<string> _reboundNames = new(StringComparer.Ordinal);

    /// <summary>The variables given a closure as the code writes it, each by the name it is kept by (<see cref="Kept"/>).</summary>
    private readonly HashSet<string> _closures = new(StringComparer.Ordinal);

    /// <summary>For each of those, the first and the last of the calls it is given to, among the changes.</summary>
    private readonly Dictionary<string, (int First, int Last)> _handed = new(StringComparer.Ordinal);

    /// <summary>For each variable given another as it is, that one, or one it is kept by.</summary>
    private readonly Dictionary<string, string> _copies = new(StringComparer.Ordinal);
    private int _next;

    /// <summary>What may change a variable, in the order it takes effect: the calls it is given to, and past those the globals; and at which token each call's name stands.</summary>
    private readonly List<ExtractChange> _changes = [];
    private readonly List<int> _callees = [];

    /// <summary>The whole name of the function each call names, or of the class each <c>new</c> does, by the token it stands at.</summary>
    private readonly Dictionary<int, string> _functions = [];

    /// <summary>How many of the calls the reading is past.</summary>
    private int _changed;

    /// <summary>Reads where the variables of <paramref name="text"/> are given what.</summary>
    /// <param name="text">A file's own text.</param>
    /// <param name="value">What the expression from one token up to another gives, where the code says: asked once the reader has read it.</param>
    /// <param name="type">The class the type written from one token up to another is, where it is one alone.</param>
    /// <param name="called">The class whose method a call calls by the word at a token before its arrow or colons: the one a name names, and the one the code stands in of <c>$this</c>, <c>self</c> and <c>static</c>.</param>
    public PhpVariables(InterpolatedText text, Func<int, int, ExtractQualifier?> value, Func<int, int, ExtractQualifier?> type, Func<int, QualifiedName?> called)
    {
        _text = text;
        _scan = text.Scan;
        _value = value;
        _type = type;
        _class = called;
        _file = new Scope(null, 0, new Block(null));
        _scopes.Push(_file);
        FindRebound();
        new Pass(this, _file).Run();
    }

    /// <summary>The names of the variables of the top its functions name as globals; <c>*</c> where one is named by what the code computes.</summary>
    public SortedSet<string> Globals { get; } = new(StringComparer.Ordinal);

    /// <summary>What may change a variable something said of it depends on (<see cref="FileExtract.Changes"/>).</summary>
    public IReadOnlyList<ExtractChange> Changes
        => [.. _changes.Select((change, at) => at >= _callees.Count || !_functions.TryGetValue(_callees[at], out var whole) ? change
            : change with { Kind = change.Kind == CodeChangeKinds.Method ? CodeChangeKinds.Constructor : change.Kind, Name = whole })];

    /// <summary>What was said on the condition that none of those does (<see cref="FileExtract.Unless"/>).</summary>
    public IReadOnlyList<ExtractUnless> Unless => _unless;

    /// <summary>The variables the code from one token up to another binds, as closures, to another <c>$this</c> or class: <c>$f->bindTo()</c>, <c>$f->call()</c>, <c>Closure::bind($f)</c>.</summary>
    public IEnumerable<string> ReboundIn(int from, int to)
    {
        var (low, high) = (0, _rebound.Count);

        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = _rebound[middle].At < from ? (middle + 1, high) : (low, middle);
        }

        for (; low < _rebound.Count && _rebound[low].At < to; low++)
        {
            Work.Step();
            yield return Kept(_rebound[low].Name);
        }
    }

    /// <summary>
    /// The one name the variables that may hold the same closure are kept by, wherever in the file they stand: those one is given as another
    /// is, <c>$g = $f</c>, in turn. Two of one name in two functions are told as one, which can only say less of a closure's <c>$this</c>.
    /// </summary>
    public string Kept(string name)
    {
        var kept = name;

        while (_copies.TryGetValue(kept, out var next))
        {
            Work.Step();
            kept = next;
        }

        // Each on the way is kept by it from here on, so the next asked finds it in a step.
        while (_copies.TryGetValue(name, out var next) && next != kept)
        {
            _copies[name] = kept;
            name = next;
        }

        return kept;
    }

    /// <summary>
    /// What <c>$this</c>, <c>static</c> and <c>self</c> are in the closure the token at <paramref name="at"/> stands in, where the code binds
    /// it to others than those around it, or may (<see cref="Binding"/>); <see langword="null"/> where they are those around it.
    /// </summary>
    public Bound? BoundAt(int at)
    {
        Reach(at);
        return _scopes.Peek().Bound;
    }

    private void FindRebound()
    {
        for (var at = 0; at < _scan.Count; at++)
        {
            Work.Step();

            if (!_scan.IsName(at) || !_scan.Text(at).StartsWith('$') || _scan.Text(at) == "$this")
            {
                continue;
            }

            var past = _scan.Next(at);
            var before = _scan.Previous(at);

            if (IsArrow(before))
            {
                continue;
            }

            if (IsRebinding(past) || (_scan.Is(before, "(") && IsBind(_scan.Previous(before))))
            {
                _rebound.Add((at, _scan.Text(at)));
            }

            if (!_scan.Is(past, "="))
            {
                continue;
            }

            var given = _scan.Next(past);

            if (IsNamed(given, "function") || IsNamed(given, "fn") || (IsNamed(given, "static") && _scan.Next(given) is var word && (IsNamed(word, "function") || IsNamed(word, "fn"))))
            {
                _closures.Add(_scan.Text(at));
            }
            else if (_scan.IsName(given) && _scan.Text(given).StartsWith('$') && _scan.EndsStatement(_scan.Next(given)) && Kept(_scan.Text(at)) is var one && Kept(_scan.Text(given)) is var other && one != other)
            {
                _copies[one] = other;
            }
        }

        _reboundNames.UnionWith(_rebound.Select(each => Kept(each.Name)));
        var closures = _closures.Select(Kept).ToList();
        _closures.Clear();
        _closures.UnionWith(closures);
    }

    private bool IsArrow(int at) => _scan.Is(at, "->") || _scan.Is(at, "?->") || _scan.Is(at, "::");

    private bool IsNamed(int at, string word) => _scan.IsName(at) && _scan.Text(at).Equals(word, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the arrow at <paramref name="at"/> reaches a closure's <c>bindTo</c> or <c>call</c>, called.</summary>
    private bool IsRebinding(int at)
        => (_scan.Is(at, "->") || _scan.Is(at, "?->")) && _scan.Next(at) is var name && (IsNamed(name, "bindTo") || IsNamed(name, "call")) && _scan.Is(_scan.Next(name), "(");

    /// <summary>Whether the name at <paramref name="at"/> is the <c>bind</c> of <c>Closure::bind</c>.</summary>
    private bool IsBind(int at)
        => IsNamed(at, "bind") && _scan.Previous(at) is var colons && _scan.Is(colons, "::") && _scan.Previous(colons) is var type && (IsNamed(type, "Closure") || IsNamed(type, "\\Closure"));

    /// <summary>Says the whole name, <paramref name="whole"/>, of the function the call at <paramref name="at"/> names, or of the class it makes one of.</summary>
    public void Calls(int at, string whole) => _functions[at] = whole;

    /// <summary>
    /// What the variable <paramref name="name"/> is where the token at <paramref name="at"/> of the file's own text stands, as a
    /// member of it is qualified; <see langword="null"/> where the code does not say. Asked in the text's order.
    /// </summary>
    public ExtractQualifier? At(int at, string name)
    {
        Reach(at);
        return Of(_scopes.Peek(), name, at);
    }

    /// <summary>Takes what takes effect up to the token at <paramref name="at"/>: said where what the code's names mean is about to change.</summary>
    public void Reach(int at)
    {
        while (_next < _events.Count && _events[_next].At <= at)
        {
            Take(_events[_next++]);
        }
    }

    /// <summary>What the variable <paramref name="name"/> of <paramref name="scope"/> is now; an arrow function's, where it gives it no value itself, what the code around it has.</summary>
    private ExtractQualifier? Of(Scope scope, string name, int token)
    {
        int? unless = null;

        for (var at = scope; at is not null; at = at.Around)
        {
            Work.Step();

            if (at.Jumps || at.Shared.Contains(name))
            {
                return null;
            }

            if (!at.Variables.TryGetValue(name, out var variable))
            {
                continue;
            }

            if (variable.Known.Count == 0)
            {
                unless = Within(variable, 0, _changed, unless);
                continue;
            }

            Settle(at, variable);

            if (Said(at, variable) is not { } said)
            {
                return null;
            }

            var known = variable.Known.Peek();
            unless = Within(variable, known.Passed, _loops.Count > known.Depth ? _loops[known.Depth].Changes : _changed, unless);

            // Any code that runs may run a function that names a variable of the top as a global: all but the very next thing read.
            if (ReferenceEquals(at, _file) && _scan.Next(known.Since) != token)
            {
                if (variable.Global < 0)
                {
                    variable.Global = _changes.Count;
                    _changes.Add(new ExtractChange(CodeChangeKinds.Global, name));
                }

                unless = Added(new ExtractUnless(variable.Global, variable.Global + 1) { Before = unless });
            }

            return Under(said, unless);
        }

        return null;
    }

    /// <summary><paramref name="said"/> on the condition <paramref name="unless"/> too.</summary>
    private ExtractQualifier Under(ExtractQualifier said, int? unless) => unless is null ? said : said with { Unless = Both(said.Unless, unless) };

    /// <summary>The condition that both <paramref name="one"/> and <paramref name="other"/> hold.</summary>
    private int? Both(int? one, int? other)
        => one is null || one == other ? other : other is null ? one : Added(new ExtractUnless(0, 0) { Before = Math.Min(one.Value, other.Value), Also = Math.Max(one.Value, other.Value) });

    private int Added(ExtractUnless unless)
    {
        _unless.Add(unless);
        return _unless.Count - 1;
    }

    /// <summary>The condition <paramref name="before"/>, and that none of the calls <paramref name="variable"/> was given to from its <paramref name="from"/>th on, before the call <paramref name="to"/> of all, changed it.</summary>
    private int? Within(Variable variable, int from, int to, int? before)
        => from < variable.Passes.Count && variable.Passes[from] < to ? Added(new ExtractUnless(variable.Passes[from], to) { Before = before }) : before;

    /// <summary>What <paramref name="variable"/> is now, past what a loop it stands in, or code that may write any variable, may have given it since.</summary>
    private ExtractQualifier? Said(Scope scope, Variable variable)
    {
        var known = variable.Known.Peek();

        if (known.Now is null || (scope.Passed > 0 && scope.Any[scope.Passed - 1] >= known.Since))
        {
            return null;
        }

        // The outermost loop begun since it was given for certain: what is given further on in it is there the next time round.
        if (_loops.Count > known.Depth)
        {
            var end = _loops[known.Depth].End;

            if ((variable.Given < variable.Writes.Count && variable.Writes[variable.Given] <= end) || (scope.Passed < scope.Any.Count && scope.Any[scope.Passed] <= end))
            {
                return null;
            }
        }

        return known.Now;
    }

    /// <summary>Takes what the event <paramref name="taken"/> does.</summary>
    private void Take(Event taken)
    {
        Work.Step();

        switch (taken.Kind)
        {
            case EventKind.EndBlock:
                taken.Block!.Closed = true;
                break;

            case EventKind.Loop:
                _loops.Add(taken.Loop!);
                break;

            case EventKind.EndLoop:
                _loops.RemoveAt(_loops.Count - 1);
                break;

            case EventKind.Scope:
                Enter(taken);
                break;

            case EventKind.EndScope:
                _scopes.Pop();
                break;

            case EventKind.Any:
                taken.Scope.Passed++;
                break;

            case EventKind.Value:
                Give(taken.Scope, taken.Name!, taken.From < 0 ? null : _value(taken.From, taken.To), taken.Sure, taken.Block!, taken.At);
                break;

            case EventKind.Type:
                Give(taken.Scope, taken.Name!, _type(taken.From, taken.To), taken.Sure, taken.Block!, taken.At);
                break;

            case EventKind.Proof when taken.On < 0:
                Prove(taken.Scope, taken.Name!, _type(taken.From, taken.To), taken.Block!, taken.At);
                break;

            case EventKind.Proof when Asserting(taken.Scope, taken.On) is { } proven:
                Prove(taken.Scope, taken.Name!, _type(taken.From, taken.To), taken.Block!, taken.At, proven);
                break;

            case EventKind.Pass:
                if (taken.Name is not null)
                {
                    taken.Scope.Of(taken.Name).Passed++;
                }

                _changed++;
                break;
        }
    }

    /// <summary>Enters a function's scope: each variable a closure takes is what it is where the closure is made.</summary>
    private void Enter(Event entered)
    {
        var scope = entered.Scope;
        var taken = scope.Takes.Select(name => (Name: name, Value: Of(_scopes.Peek(), name, entered.At))).ToList();

        scope.Bound = scope.Closure is { } closure ? BoundBy(closure, _scopes.Peek(), entered.At) : null;
        scope.Depth = _loops.Count;
        _scopes.Push(scope);

        foreach (var (name, value) in taken)
        {
            Give(scope, name, value, sure: true, scope.Body, entered.At);
        }
    }

    /// <summary>What a closure made at <paramref name="at"/>, in <paramref name="around"/>, is bound to by <paramref name="closure"/>: what the code around it is, but for what that says.</summary>
    private Bound? BoundBy(Binding closure, Scope around, int at)
    {
        var kept = closure.Variable is { } variable ? Kept(variable) : null;

        if (closure.Untold || (kept is not null && _reboundNames.Contains(kept)))
        {
            return Bound.Untold;
        }

        if (closure.Change is { } change)
        {
            return Handed(change, change);
        }

        if (kept is not null && _handed.TryGetValue(kept, out var calls))
        {
            return Handed(calls.First, calls.Last);
        }

        if (closure.This is not { } said)
        {
            return around.Bound;
        }

        var value = IsNamed(said.From, "$this") && _scan.Next(said.From) >= said.To ? around.Bound?.This
            : _scan.IsName(said.From) && _scan.Text(said.From).StartsWith('$') && _scan.Next(said.From) >= said.To ? Of(around, _scan.Text(said.From), at) ?? Bound.Nothing
            : IsNamed(said.From, "new") ? _value(said.From, said.To) ?? Bound.Nothing
            : Bound.Nothing;

        // Given to calls, any of which may bind it: what is around it, where none of them does.
        Bound Handed(int first, int last)
            => (around.Bound ?? new Bound(null, null, null)) with { Unless = Both(around.Bound?.Unless, Added(new ExtractUnless(first, last + 1))) };

        return new Bound(value, closure.OfThis ? value : closure.Class is { } type ? ClassOf(type.From, type.To, around) : around.Bound?.Class, around.Bound?.Unless);
    }

    /// <summary>The class an argument that names one does: <c>X::class</c>, and none told of any other.</summary>
    private ExtractQualifier? ClassOf(int from, int to, Scope around)
        => !_scan.Is(_scan.Next(from), "::") || !IsNamed(_scan.Next(_scan.Next(from)), "class") || _scan.Next(_scan.Next(_scan.Next(from))) < to ? Bound.Nothing
            : IsNamed(from, "self") || IsNamed(from, "static") ? around.Bound?.Class
            : _type(from, _scan.Next(from)) is { } type ? type with { OfValue = false }
            : Bound.Nothing;

    /// <summary>What a closure's <c>$this</c> and class are, where the code binds it.</summary>
    /// <param name="This">What <c>$this</c> is, and <c>static</c>; <see langword="null"/> where that of the class around it.</param>
    /// <param name="Class">What <c>self</c> is; <see langword="null"/> where that of the class around it.</param>
    /// <param name="Unless">The condition both are said on; <see langword="null"/> where on none.</param>
    public sealed record Bound(ExtractQualifier? This, ExtractQualifier? Class, int? Unless)
    {
        /// <summary>A value the code does not say the type of.</summary>
        public static ExtractQualifier Nothing { get; } = new(CodeQualifierKinds.Value);

        /// <summary>A closure bound to what the code does not say.</summary>
        public static Bound Untold { get; } = new(Nothing, Nothing, null);
    }

    /// <summary>How the expression a closure stands in binds it, as the tokens say it.</summary>
    private sealed class Binding
    {
        /// <summary>Whether what it is bound to is not said: it is given to a call of what the code computes.</summary>
        public bool Untold { get; set; }

        /// <summary>The variable it is given to, which the code may bind by its name.</summary>
        public string? Variable { get; set; }

        /// <summary>The call it is given to, by its place among the changes: of a function that binds it, it is bound to what that says.</summary>
        public int? Change { get; set; }

        /// <summary>The argument that says its <c>$this</c>.</summary>
        public (int From, int To)? This { get; set; }

        /// <summary>The argument that says its class.</summary>
        public (int From, int To)? Class { get; set; }

        /// <summary>Whether its class is that of its <c>$this</c>, as <c>call</c> makes it.</summary>
        public bool OfThis { get; set; }
    }

    /// <summary>Gives the variable <paramref name="name"/> of <paramref name="scope"/> what <paramref name="value"/> says, none where it says nothing: for certain, or as it may be.</summary>
    private void Give(Scope scope, string name, ExtractQualifier? value, bool sure, Block block, int at)
    {
        var variable = scope.Of(name);
        Settle(scope, variable);

        // Those the code around a closure gives it are no value the pass counted.
        variable.Given += variable.Given < variable.Writes.Count && variable.Writes[variable.Given] <= at ? 1 : 0;

        var under = variable.Known.TryPeek(out var top) ? top : null;

        if (sure)
        {
            if (under is not null && ReferenceEquals(under.Block, block))
            {
                (under.Now, under.Given, under.Ever, under.Since, under.Passed, under.Depth, under.Proves) = (value, value, Either(under.Ever, value), at, variable.Passed, _loops.Count, false);
                return;
            }

            variable.Known.Push(new Known(block) { Now = value, Given = value, Ever = Either(under is null ? Before(scope, value) : under.Given, value), Since = at, Passed = variable.Passed, Depth = _loops.Count });
            return;
        }

        var (either, given) = under is null ? (Before(scope, value), Before(scope, value)) : (Either(under.Now, value), Either(under.Given, value));

        if (under is not null && ReferenceEquals(under.Block, block))
        {
            (under.Now, under.Given, under.Ever, under.Proves) = (either, given, Either(under.Ever, value), false);
            return;
        }

        variable.Known.Push(new Known(block) { Now = either, Given = given, Ever = given, Since = under?.Since ?? scope.At, Passed = under?.Passed ?? 0, Depth = under?.Depth ?? scope.Depth });
    }

    /// <summary>What a variable given no value before is, beside the <paramref name="value"/> it may be given: that alone; at a file's top what the code that includes the file gave it, which no code here says.</summary>
    private ExtractQualifier? Before(Scope scope, ExtractQualifier? value) => ReferenceEquals(scope, _file) ? null : value;

    /// <summary>
    /// The variable <paramref name="name"/> of <paramref name="scope"/> is a <paramref name="type"/> up to the end of <paramref name="block"/>,
    /// or until it is given another value: that beside what it was given (<see cref="ExtractQualifier.Or"/>), of all the classes it is
    /// proved to be the last; but one proved on the condition <paramref name="proven"/> stands beside the one the code alone proves. It is given nothing by it, and past the block is what it was.
    /// </summary>
    private void Prove(Scope scope, string name, ExtractQualifier? type, Block block, int at, int? proven = null)
    {
        if (type is null)
        {
            return;
        }

        var before = Of(scope, name, at);

        // What the code alone proves is kept beside what is proved on a condition, for where that does not hold.
        var given = before?.Or is not { } held ? before
            : proven is null || before.Proven is not null ? Under(held, before.Unless)
            : before with { Or = null };

        // One that is of it on a condition is, past one that proves it on none.
        if (given is { Kind: CodeQualifierKinds.Type } && given.Name == type.Name && (given.Proven is null || given.Proven == proven))
        {
            return;
        }

        var variable = scope.Of(name);
        Settle(scope, variable);
        var under = variable.Known.TryPeek(out var top) ? top : null;
        var proved = type with { Or = given, Proven = proven };

        if (under is not null && ReferenceEquals(under.Block, block))
        {
            (under.Now, under.Since, under.Passed, under.Depth) = (proved, at, variable.Passed, _loops.Count);
            return;
        }

        variable.Known.Push(new Known(block) { Now = proved, Proves = true, Given = under?.Given, Ever = under?.Given, Since = at, Passed = variable.Passed, Depth = _loops.Count });
    }

    /// <summary>
    /// The condition that <c>assertInstanceOf</c>, called on the word at <paramref name="on"/> in <paramref name="scope"/>, is PHPUnit's, by whichever class it is called on -
    /// other files say what that one is built on -, said once for each class; <see langword="null"/> where the code does not say which class it is.
    /// </summary>
    private int? Asserting(Scope scope, int on)
    {
        var bound = IsNamed(on, "$this") || IsNamed(on, "self") || IsNamed(on, "static") ? scope.Bound : null;

        if (bound is { This: not null } or { Class: not null } || _class(on) is not { } type)
        {
            return null;
        }

        if (!_asserting.TryGetValue(type, out var condition))
        {
            _changes.Add(new ExtractChange(CodeChangeKinds.Assertion, InstanceAssertion) { On = type.Whole(), Of = "PHPUnit.Framework.Assert", Through = "PHPUnit.Framework.TestCase" });
            _asserting[type] = condition = Added(new ExtractUnless(_changes.Count - 1, _changes.Count));
        }

        return Both(condition, bound?.Unless);
    }

    /// <summary>
    /// Brings <paramref name="variable"/> out of the blocks that have ended: past one, it is what it was before it or any value it
    /// had in it. Each is brought out once, whatever asks.
    /// </summary>
    private void Settle(Scope scope, Variable variable)
    {
        while (variable.Known.TryPeek(out var top) && top.Block.Closed)
        {
            Work.Step();
            variable.Known.Pop();

            // Proved to be something and given nothing: it is what it was.
            if (top.Proves)
            {
                continue;
            }

            var open = top.Block.Open();

            if (variable.Known.TryPeek(out var under) && (under.Block.Closed || ReferenceEquals(under.Block, open)))
            {
                (under.Now, under.Given, under.Ever, under.Proves) = (top.Ever, top.Ever, Either(under.Ever, top.Ever), false);
                continue;
            }

            variable.Known.Push(new Known(open) { Now = top.Ever, Given = top.Ever, Ever = top.Ever, Since = under?.Since ?? scope.At, Passed = under?.Passed ?? 0, Depth = under?.Depth ?? scope.Depth });
        }
    }

    /// <summary>What a variable that is one or the other is: the one, where they are alike - of a declared type (<see cref="ExtractQualifier.OfValue"/>) where either is, and the other one made of it.</summary>
    private ExtractQualifier? Either(ExtractQualifier? one, ExtractQualifier? other)
        => one is null || other is null ? null
            : one == other ? one
            : one with { Unless = null } == other with { OfValue = one.OfValue, Unless = null } ? one with { OfValue = one.OfValue || other.OfValue, Unless = Both(one.Unless, other.Unless) }
            : null;

    /// <summary>What an event of the text does to its variables.</summary>
    private enum EventKind
    {
        /// <summary>A block that may not run ends.</summary>
        EndBlock,

        /// <summary>A loop begins, at its word.</summary>
        Loop,

        /// <summary>The innermost loop ends.</summary>
        EndLoop,

        /// <summary>A function's body begins.</summary>
        Scope,

        /// <summary>It ends.</summary>
        EndScope,

        /// <summary>Code that may write any variable of its scope.</summary>
        Any,

        /// <summary>A variable is given what an expression gives, or what none says.</summary>
        Value,

        /// <summary>A variable is given a value of a declared type: a parameter, a caught exception.</summary>
        Type,

        /// <summary>A variable is proved to be of a type, up to the end of a block.</summary>
        Proof,

        /// <summary>A variable has been given to a call, which may take it by reference.</summary>
        Pass,
    }

    /// <summary>One event, at the token it takes effect at; <see cref="From"/> is -1 where a value given is one the code does not say.</summary>
    private sealed record Event(EventKind Kind, int At, Scope Scope)
    {
        public Block? Block { get; init; }

        public Loop? Loop { get; init; }

        public string? Name { get; init; }

        public int From { get; init; } = -1;

        public int To { get; init; } = -1;

        /// <summary>Of what a test's assertion proves, the word it is called on; -1 of what PHP itself does.</summary>
        public int On { get; init; } = -1;

        public bool Sure { get; init; }
    }

    /// <summary>A loop, from its word to its end.</summary>
    private sealed class Loop
    {
        /// <summary>The last token of it.</summary>
        public int End { get; set; } = int.MaxValue;

        /// <summary>How many calls a variable is given to stand before its end.</summary>
        public int Changes { get; set; } = int.MaxValue;
    }

    /// <summary>A run of statements that runs whole or not at all, or stops part-way.</summary>
    private sealed class Block(Block? around)
    {
        private Block? _around = around;

        /// <summary>Whether the reading is past it.</summary>
        public bool Closed { get; set; }

        /// <summary>The innermost block around it the reading is still in; itself where it is.</summary>
        public Block Open()
        {
            var open = this;

            while (open.Closed && open._around is { } next)
            {
                Work.Step();
                open = next;
            }

            // Every block passed on the way knows the answer from here on.
            for (var at = this; at.Closed && !ReferenceEquals(at, open);)
            {
                var next = at._around!;
                at._around = open;
                at = next;
            }

            return open;
        }
    }

    /// <summary>What is known of a variable in one block.</summary>
    private sealed class Known(Block block)
    {
        public Block Block { get; } = block;

        /// <summary>What it is now; none where the code does not say.</summary>
        public ExtractQualifier? Now { get; set; }

        /// <summary>What it was last given, whatever it was proved to be since.</summary>
        public ExtractQualifier? Given { get; set; }

        /// <summary>Whether it is known in the block for what it was proved to be there, and given nothing in it.</summary>
        public bool Proves { get; set; }

        /// <summary>How many of the calls it is given to were past where it was last given a value for certain.</summary>
        public int Passed { get; set; }

        /// <summary>What it was before the block, and every value it has had in it, where they are one.</summary>
        public ExtractQualifier? Ever { get; set; }

        /// <summary>The token at which it was last given a value for certain.</summary>
        public int Since { get; set; }

        /// <summary>How many loops that was in.</summary>
        public int Depth { get; set; }
    }

    /// <summary>One variable of a scope.</summary>
    private sealed class Variable
    {
        /// <summary>What is known of it, the innermost block's last.</summary>
        public Stack<Known> Known { get; } = new();

        /// <summary>The token each value given to it takes effect at, in order.</summary>
        public List<int> Writes { get; } = [];

        /// <summary>How many of those have.</summary>
        public int Given { get; set; }

        /// <summary>The calls it is given to, each by its place among all, in order.</summary>
        public List<int> Passes { get; } = [];

        /// <summary>How many of those the reading is past.</summary>
        public int Passed { get; set; }

        /// <summary>The change a function that names it as a global makes, by its place among all; -1 where none is made yet.</summary>
        public int Global { get; set; } = -1;
    }

    /// <summary>The variables of a function's code, or of the file's.</summary>
    /// <param name="around">The scope an arrow function reads the variables of that it gives no value; none of any other.</param>
    /// <param name="at">The token its body begins at.</param>
    /// <param name="body">Its body.</param>
    private sealed class Scope(Scope? around, int at, Block body)
    {
        public Scope? Around { get; } = around;

        public int At { get; } = at;

        public Block Body { get; } = body;

        /// <summary>Of a closure, how the code binds it.</summary>
        public Binding? Closure { get; init; }

        /// <summary>What it is bound to; <see langword="null"/> where what the code around it is.</summary>
        public Bound? Bound { get; set; }

        /// <summary>How many loops it is entered in.</summary>
        public int Depth { get; set; }

        /// <summary>Whether its code jumps to a label, so that no place says what ran before it.</summary>
        public bool Jumps { get; set; }

        /// <summary>The variables another name may change.</summary>
        public HashSet<string> Shared { get; } = new(StringComparer.Ordinal);

        /// <summary>The variables a closure takes of the code around it.</summary>
        public List<string> Takes { get; } = [];

        /// <summary>Where its code may write any of its variables, in order.</summary>
        public List<int> Any { get; } = [];

        /// <summary>How many of those the reading is past.</summary>
        public int Passed { get; set; }

        public Dictionary<string, Variable> Variables { get; } = new(StringComparer.Ordinal);

        public Variable Of(string name)
        {
            if (!Variables.TryGetValue(name, out var variable))
            {
                Variables[name] = variable = new Variable();
            }

            return variable;
        }
    }

    /// <summary>What a frame of the pass is.</summary>
    private enum FrameKind
    {
        /// <summary>A parenthesis's or a square bracket's.</summary>
        Group,

        /// <summary>A block's: of braces, or of the alternative syntax.</summary>
        Block,

        /// <summary>What one <c>case</c> of a <c>switch</c> runs, up to the next.</summary>
        Case,

        /// <summary>A type's body, or the hooks of a property in one: what stands in it is declared, and no variable of the code's.</summary>
        Type,

        /// <summary>A function's body.</summary>
        Function,

        /// <summary>An arrow function's expression, or a hook's.</summary>
        Arrow,

        /// <summary>A value given to a variable, up to where its expression ends.</summary>
        Value,
    }

    /// <summary>One frame of the pass.</summary>
    private sealed class Frame(FrameKind kind, Scope scope, Block block)
    {
        public FrameKind Kind { get; } = kind;

        public Scope Scope { get; } = scope;

        public Block Block { get; } = block;

        /// <summary>The token of the bracket that opens it; -1 of a frame no bracket opens.</summary>
        public int Open { get; init; } = -1;

        /// <summary>Whether the variables in it are declared ones, and none of the code's.</summary>
        public bool Declares { get; init; }

        /// <summary>Whether it is a <c>switch</c>'s, whose cases are each a run of their own.</summary>
        public bool Switches { get; init; }

        /// <summary>Of a type's body, whether it is a property's hooks.</summary>
        public bool Hooks { get; init; }

        /// <summary>The word that ends a block of the alternative syntax; none of one in braces.</summary>
        public string? Ends { get; init; }

        /// <summary>The loop the block is the body of.</summary>
        public Loop? Body { get; init; }

        /// <summary>How many loops of no braces begun in it end with it, at the latest.</summary>
        public Stack<Loop>? Loose { get; set; }

        /// <summary>How many conditional operators in it still wait for their colon.</summary>
        public int Conditionals { get; set; }

        /// <summary>What the tests of the expression read so far in it prove.</summary>
        public Condition? Condition { get; set; }

        /// <summary>Of a block a condition stands before: what that proves.</summary>
        public Tested? Tested { get; set; }

        /// <summary>Whether a statement of the block's own leaves it, so that nothing past the block follows it.</summary>
        public bool Leaves { get; set; }

        /// <summary>The conditions of statements in no braces that have not ended, the innermost last.</summary>
        public Stack<Tested>? Untested { get; set; }

        /// <summary>Of a call's parenthesis: how its callee is found, by what name, and the token it stands at.</summary>
        public (string Kind, string Name, int At)? Call { get; init; }

        /// <summary>Of a call of what the code computes: no name says whether it takes a variable by reference.</summary>
        public bool Computes { get; init; }

        /// <summary>How many arguments stand before the one being read.</summary>
        public int Argument { get; set; }

        /// <summary>The closures given to the call, each with its place, none of one given by its parameter's name.</summary>
        public List<(Binding Closure, int? Argument)>? Closures { get; set; }

        /// <summary>Of an <c>assert</c>'s parenthesis: what the assertion read in it proves where it holds.</summary>
        public Proofs? Asserted { get; set; }

        /// <summary>The variables given to the call, each with its place, none of one given by its parameter's name.</summary>
        public List<(string Name, int? Argument)>? Passed { get; set; }

        public string? Name { get; init; }

        /// <summary>Where the expression that gives the value begins; -1 where the value is one the code does not say.</summary>
        public int From { get; init; } = -1;

        public bool Sure { get; init; }

        public bool IsExpression => Kind is FrameKind.Value or FrameKind.Arrow;

        public bool IsStatements => Kind is FrameKind.Block or FrameKind.Case or FrameKind.Function;
    }

    /// <summary>One test of a variable's class: <c>$x instanceof T</c>, the class written from one token up to another.</summary>
    private sealed class Proof(Scope scope, string name, int from, int to)
    {
        public Scope Scope { get; } = scope;

        public string Name { get; } = name;

        public int From { get; } = from;

        public int To { get; } = to;

        /// <summary>What it is held in where it holds now.</summary>
        public Block? Block { get; set; }

        /// <summary>The next of the list it is in, which is one alone.</summary>
        public Proof? Next { get; set; }
    }

    /// <summary>Tests, moved from one list to another whole in one step.</summary>
    private sealed class Proofs
    {
        private Proof? _last;

        public Proof? First { get; private set; }

        public void Add(Proof proof)
        {
            if (_last is null)
            {
                (First, _last) = (proof, proof);
            }
            else
            {
                (_last.Next, _last) = (proof, proof);
            }
        }

        /// <summary>Takes all <paramref name="other"/> holds, which holds none after.</summary>
        public void Take(Proofs other)
        {
            if (other.First is null)
            {
                return;
            }

            if (_last is null)
            {
                First = other.First;
            }
            else
            {
                _last.Next = other.First;
            }

            _last = other._last;
            (other.First, other._last) = (null, null);
        }

        /// <summary>Every one it holds, which it holds no more.</summary>
        public IEnumerable<Proof> Drained()
        {
            var at = First;
            (First, _last) = (null, null);

            while (at is not null)
            {
                Work.Step();
                var next = at.Next;
                at.Next = null;
                yield return at;
                at = next;
            }
        }
    }

    /// <summary>What an expression's tests prove, as far as it is read: where it is true, and where it is false.</summary>
    private sealed class Condition
    {
        /// <summary>What holds where the operand being read is true.</summary>
        public Proofs True { get; } = new();

        /// <summary>What holds where it is false.</summary>
        public Proofs False { get; } = new();

        /// <summary>What the operands joined by <c>&amp;&amp;</c> before it prove, all true.</summary>
        public Proofs All { get; } = new();

        /// <summary>What the operands joined by <c>||</c> before those prove, all false.</summary>
        public Proofs None { get; } = new();

        /// <summary>What the last of a conditional operator holds, up to the expression's end.</summary>
        public Proofs Last { get; } = new();

        /// <summary>The conditional operators whose colon is not read: what each middle holds, and what each last will.</summary>
        public Stack<(Proofs Middle, Proofs Last)> Conditionals { get; } = new();

        public bool Joined { get; set; }

        public bool Either { get; set; }

        /// <summary>Whether another operator is joined to the operand, so that its tests are not what it is true or false by.</summary>
        public bool Other { get; set; }

        /// <summary>Whether an operator that binds past the expression's own makes nothing of it told.</summary>
        public bool Untold { get; set; }
    }

    /// <summary>What a condition proves: in what it stands before, where it holds; and past that, where that leaves the statements around.</summary>
    /// <param name="Holds">What it proves where it holds.</param>
    /// <param name="Fails">What it proves where it does not.</param>
    /// <param name="Whole">Whether it is an <c>if</c>'s that is a statement of its own, which nothing but the statement before it leads to.</param>
    /// <param name="Leaves">Of one in no braces, whether what it stands before leaves the block.</param>
    /// <param name="Chooses">Whether it is an <c>if</c>'s, which another branch may follow: not a <c>while</c>'s, nor what stands past an <c>else</c>.</param>
    private sealed record Tested(Proofs Holds, Proofs Fails, bool Whole, bool Leaves, bool Chooses);

    /// <summary>A function the pass met the word of: its parameters, what it takes, and where its body begins.</summary>
    private sealed record Signature(int Open, int Close, int Body, bool Arrow, IReadOnlyList<(string Name, bool Shared)> Takes, Binding? Closure);

    /// <summary>The one pass over the tokens that finds the events, on a stack of its own.</summary>
    private sealed class Pass(PhpVariables variables, Scope file)
    {
        private readonly ScannedText _scan = variables._scan;
        private readonly List<Event> _events = variables._events;
        private readonly Stack<Frame> _frames = new();

        /// <summary>The signature of each function, by where its parameters open, and by where its body begins.</summary>
        private readonly Dictionary<int, Signature> _parameters = [], _bodies = [];

        /// <summary>The braces that open a type's body, and a <c>switch</c>'s.</summary>
        private readonly HashSet<int> _types = [], _switches = [];

        /// <summary>The loop each brace or colon opens the body of, and the loop each token ends.</summary>
        private readonly Dictionary<int, Loop> _looped = [], _ending = [];

        /// <summary>The word that ends the block each colon of the alternative syntax opens.</summary>
        private readonly Dictionary<int, string> _alternative = [];

        /// <summary>What each brace of a <c>catch</c> catches: its types and its variable.</summary>
        private readonly Dictionary<int, (int From, int To, string Name)> _caught = [];

        /// <summary>The variables that are given a value no code says where they stand: a <c>foreach</c>'s, a list's, one <c>unset</c>.</summary>
        private readonly HashSet<int> _targets = [];

        /// <summary>The <c>while</c>s that end a <c>do</c>.</summary>
        private readonly HashSet<int> _closing = [];

        /// <summary>The colon of the last case, which its statements begin past.</summary>
        private int _began = -1;

        /// <summary>What the condition before the block each brace or colon opens proves.</summary>
        private readonly Dictionary<int, Tested> _tested = [];

        public void Run()
        {
            _frames.Push(new Frame(FrameKind.Function, file, file.Body));

            for (var at = 0; at < _scan.Count; at++)
            {
                at = Token(at);
            }

            while (_frames.Count > 0)
            {
                Leave(_scan.Count);
            }
        }

        private Frame Top => _frames.Peek();

        private bool Is(int at, string text) => _scan.Is(at, text);

        private bool IsWord(int at, string word)
            => _scan.IsName(at) && _scan[at].Length == word.Length && _scan.Source.At(_scan[at].Start, word, StringComparison.OrdinalIgnoreCase);

        private bool IsVariable(int at) => _scan.IsName(at) && _scan.Source[_scan[at].Start] == '$';

        private bool IsAccessor(int at) => Is(at, "->") || Is(at, "?->") || Is(at, "::");

        /// <summary>Whether the variable at <paramref name="at"/> stands there itself, and not what it holds or an element of it.</summary>
        private bool IsBare(int at) => IsVariable(at) && !IsAccessor(_scan.Previous(at)) && _scan.Next(at) is var next && !IsAccessor(next) && !Is(next, "[");

        private void Add(Event made) => _events.Add(made);

        /// <summary>Leaves the innermost frame, at the token <paramref name="at"/>.</summary>
        private void Leave(int at)
        {
            Ended(Top, at);
            var frame = _frames.Pop();

            while (frame.Loose is { Count: > 0 } loose)
            {
                End(loose.Pop(), at);
            }

            if (frame.Body is { } looped)
            {
                End(looped, at);
            }

            switch (frame.Kind)
            {
                case FrameKind.Value:
                    Given(frame.Scope, frame.Block, frame.Name!, at, frame.From, frame.Sure);
                    break;

                case FrameKind.Block or FrameKind.Case:
                    Add(new Event(EventKind.EndBlock, at, frame.Scope) { Block = frame.Block });

                    if (frame.Kind == FrameKind.Block)
                    {
                        Branched(frame, at);
                    }

                    break;

                case FrameKind.Function or FrameKind.Arrow:
                    Add(new Event(EventKind.EndBlock, at, frame.Scope) { Block = frame.Block });

                    if (!ReferenceEquals(frame.Scope, file))
                    {
                        Add(new Event(EventKind.EndScope, at, frame.Scope));
                    }

                    break;
            }
        }

        /// <summary>Leaves the expressions that end at the token <paramref name="at"/>, up to the bracket or the block they stand in.</summary>
        private void LeaveExpressions(int at)
        {
            while (Top.IsExpression)
            {
                Leave(at);
            }
        }

        /// <summary>Holds each of <paramref name="proofs"/> from the token <paramref name="at"/> on, up to where it is dropped; or, in <paramref name="block"/>, up to that block's end.</summary>
        private void Hold(Proofs proofs, int at, Block? block = null)
        {
            for (var proof = proofs.First; proof is not null; proof = proof.Next)
            {
                Work.Step();
                proof.Block = block is null ? new Block(Top.Block) : null;
                Add(new Event(EventKind.Proof, at, proof.Scope) { Block = block ?? proof.Block, Name = proof.Name, From = proof.From, To = proof.To });
            }
        }

        /// <summary>Holds each of <paramref name="proofs"/> no more from the token <paramref name="at"/> on, where they may be held again.</summary>
        private void Suspend(Proofs proofs, int at)
        {
            for (var proof = proofs.First; proof is not null; proof = proof.Next)
            {
                Work.Step();

                if (proof.Block is { } block)
                {
                    Add(new Event(EventKind.EndBlock, at, proof.Scope) { Block = block });
                    proof.Block = null;
                }
            }
        }

        /// <summary>Holds each of <paramref name="proofs"/> no more from the token <paramref name="at"/> on.</summary>
        private void Drop(Proofs proofs, int at)
        {
            Suspend(proofs, at);

            foreach (var _ in proofs.Drained())
            {
            }
        }

        /// <summary>Ends what <c>&amp;&amp;</c> joins at <paramref name="at"/>: true where each of it is, and false for no one of them where there are several.</summary>
        private void EndAll(Condition condition, int at)
        {
            if (condition.Joined)
            {
                Drop(condition.False, at);
                condition.All.Take(condition.True);
                condition.True.Take(condition.All);
                condition.Joined = false;
            }

            condition.Other = false;
        }

        /// <summary>Ends what <c>||</c> joins at <paramref name="at"/>: false where each of it is, and true for no one of them where there are several.</summary>
        private void EndNone(Condition condition, int at)
        {
            EndAll(condition, at);

            if (condition.Either)
            {
                Drop(condition.True, at);
                condition.None.Take(condition.False);
                condition.False.Take(condition.None);
                condition.Either = false;
            }
        }

        /// <summary>The expression read in <paramref name="frame"/> ends at <paramref name="at"/>, and nothing it proves holds past it.</summary>
        private void Ended(Frame frame, int at)
        {
            if (frame.Condition is not { } condition)
            {
                return;
            }

            foreach (var proofs in (Proofs[])[condition.True, condition.False, condition.All, condition.None, condition.Last])
            {
                Drop(proofs, at);
            }

            while (condition.Conditionals.TryPop(out var conditional))
            {
                Drop(conditional.Middle, at);
                Drop(conditional.Last, at);
            }

            frame.Condition = null;
        }

        /// <summary>An operator at <paramref name="at"/> that joins nothing's truth: what the operand it stands in proves is not said by the whole.</summary>
        private void Other(int at)
        {
            if (Top.Condition is not { } condition)
            {
                if (!Top.Declares)
                {
                    Top.Condition = new Condition { Other = true };
                }

                return;
            }

            Drop(condition.True, at);
            Drop(condition.False, at);
            condition.Other = true;
        }

        /// <summary>One of the operators <c>&amp;&amp;</c> and <c>||</c> at <paramref name="at"/>: past it runs only what the operand before it lets.</summary>
        private void Join(int at, bool all)
        {
            var condition = Top.Condition ??= new Condition();

            if (all)
            {
                Drop(condition.False, at);
                condition.All.Take(condition.True);
                condition.Joined = true;
            }
            else
            {
                EndAll(condition, at);
                Drop(condition.True, at);
                condition.None.Take(condition.False);
                condition.Either = true;
            }

            condition.Other = false;
        }

        /// <summary>
        /// The test at <paramref name="at"/>, <c>instanceof</c>: of a variable, or of one given a value in the parenthesis before it, of a class
        /// the code writes, where it is an operand of its own, denied or not. It holds from its end on.
        /// </summary>
        private void Test(int at)
        {
            var start = _scan.Previous(at);

            if (Is(start, ")") && _scan.Match(start) is var held and >= 0 && _scan.Next(held) is var first && IsVariable(first) && Is(_scan.Next(first), "="))
            {
                (start, held) = (held, first);
            }
            else
            {
                held = start;
            }

            var type = _scan.Next(at);
            var before = _scan.Previous(start);
            var denied = false;

            for (; Is(before, "!"); before = _scan.Previous(before))
            {
                Work.Step();
                denied = !denied;
            }

            if (!IsVariable(held) || IsAccessor(_scan.Previous(held)) || _scan.Text(held) is "$this" || _scan.Text(held).StartsWith("$$", StringComparison.Ordinal)
                || type >= _scan.Count || !_scan.IsName(type) || IsVariable(type) || !Begins(before) || Top.Condition is { Other: true } or { Untold: true })
            {
                Other(at);
                return;
            }

            var condition = Top.Condition ??= new Condition();
            var proofs = denied ? condition.False : condition.True;
            var made = new Proofs();
            made.Add(new Proof(Top.Scope, _scan.Text(held), type, _scan.Next(type)));
            Hold(made, type);
            proofs.Take(made);
        }

        /// <summary>Whether an operand may begin past the token at <paramref name="before"/>: past no value, no cast and no operator that takes one.</summary>
        private bool Begins(int before)
            => before < 0 || (_scan[before].Kind == ScanTokenKind.Punctuation ? !Is(before, ")") && !Is(before, "]") : _scan.IsName(before) && !IsVariable(before) && BeforeValue.Contains(_scan.Text(before)));

        /// <summary>
        /// The parenthesis from <paramref name="open"/> to <paramref name="at"/> closes, in <paramref name="condition"/>: what it proves is what an
        /// <c>if</c> or a <c>while</c> stands on, or, where it holds an operand together, the operand's.
        /// </summary>
        private void Closed(Condition condition, int open, int at)
        {
            EndNone(condition, at);

            if (condition.Conditionals.Count > 0 || condition.Other || condition.Untold)
            {
                Drop(condition.True, at);
                Drop(condition.False, at);
            }

            var head = _scan.Previous(open);

            if (IsWord(head, "if") || IsWord(head, "elseif") || IsWord(head, "while"))
            {
                Branch(condition, head, at);
            }
            else if (Begins(Denials(head, out var denied)) && Top.Condition is not ({ Other: true } or { Untold: true }))
            {
                var around = Top.Condition ??= new Condition();
                around.True.Take(denied ? condition.False : condition.True);
                around.False.Take(denied ? condition.True : condition.False);
            }

            // What is left is held by nothing past here.
            foreach (var proofs in (Proofs[])[condition.True, condition.False, condition.All, condition.None, condition.Last])
            {
                Drop(proofs, at);
            }

            while (condition.Conditionals.TryPop(out var conditional))
            {
                Drop(conditional.Middle, at);
                Drop(conditional.Last, at);
            }
        }

        /// <summary>Whether <paramref name="frame"/> is the parenthesis of PHP's own <c>assert</c>, a name no code may declare a function by, in whatever namespace.</summary>
        private static bool IsAssert(Frame frame) => frame.Call is { Kind: CodeChangeKinds.Function } call && string.Equals(call.Name, "assert", StringComparison.OrdinalIgnoreCase);

        /// <summary>What <paramref name="condition"/>, whole at <paramref name="at"/>, proves where it is true, held nowhere from there on; <see langword="null"/> where that is not told.</summary>
        private Proofs? Settled(Condition? condition, int at)
        {
            if (condition is null)
            {
                return null;
            }

            EndNone(condition, at);

            if (condition.Conditionals.Count > 0 || condition.Other || condition.Untold)
            {
                return null;
            }

            Suspend(condition.True, at);
            var holds = new Proofs();
            holds.Take(condition.True);
            return holds;
        }

        /// <summary>
        /// The <c>assert</c> of <paramref name="frame"/> closes at <paramref name="at"/>, its last argument proving <paramref name="last"/>: what the assertion, its first,
        /// proves holds past it to the end of the block, as past an <c>if</c> that leaves where it fails - where it is a statement of its own, which
        /// nothing but the statement before it leads to.
        /// </summary>
        private void Asserted(Frame frame, Condition? last, int at)
        {
            var holds = frame.Argument == 0 ? Settled(last, at) : frame.Asserted;

            if (holds is not null && Top.IsStatements && StartsStatement(frame.Call!.Value.At) && _scan.EndsStatement(_scan.Next(at)))
            {
                Hold(holds, at, Top.Block);
            }
        }

        /// <summary>
        /// The call of a method <c>assertInstanceOf</c>, named at <paramref name="name"/>, whose parenthesis opens at <paramref name="open"/>, closes at <paramref name="at"/>:
        /// given a class the code writes, <c>T::class</c>, and a variable, on <c>$this</c>, or a class before <c>::</c>, it proves that the variable is a <c>T</c>, as an
        /// <c>assert</c> does and where one would, if what it calls is PHPUnit's (<see cref="Asserting"/>).
        /// </summary>
        private void InstanceAsserted(int name, int open, int at)
        {
            var on = _scan.Previous(_scan.Previous(name));
            var type = _scan.Next(open);
            var colons = _scan.Next(type);
            var comma = _scan.Next(_scan.Next(colons));
            var held = _scan.Next(comma);
            var past = _scan.Next(held);

            if (_scan.IsName(on) && (IsWord(on, "$this") || (!IsVariable(on) && Is(_scan.Next(on), "::"))) && Top.IsStatements && StartsStatement(on) && _scan.EndsStatement(_scan.Next(at))
                && _scan.IsName(type) && !IsVariable(type) && Is(colons, "::") && IsWord(_scan.Next(colons), "class") && Is(comma, ",")
                && IsVariable(held) && !IsWord(held, "$this") && !_scan.Text(held).StartsWith("$$", StringComparison.Ordinal) && (past == at || Is(past, ",")))
            {
                Add(new Event(EventKind.Proof, at, Top.Scope) { Block = Top.Block, Name = _scan.Text(held), From = type, To = colons, On = on });
            }
        }

        /// <summary>The token before the <c>!</c>s that end at <paramref name="before"/>, and whether they deny.</summary>
        private int Denials(int before, out bool denied)
        {
            for (denied = false; Is(before, "!"); before = _scan.Previous(before))
            {
                Work.Step();
                denied = !denied;
            }

            return before;
        }

        /// <summary>What <paramref name="condition"/>, of the <c>if</c> or the <c>while</c> at <paramref name="head"/>, proves is handed to what it stands before.</summary>
        private void Branch(Condition condition, int head, int close)
        {
            var body = _scan.Next(close);
            var (holds, fails) = (new Proofs(), new Proofs());
            holds.Take(condition.True);

            if (IsWord(head, "while"))
            {
                Drop(condition.False, close);
            }
            else
            {
                Suspend(condition.False, close);
                fails.Take(condition.False);
            }

            var whole = IsWord(head, "if") && Top.IsStatements && StartsStatement(head);

            if (Is(body, "{") || Is(body, ":"))
            {
                _tested[body] = new Tested(holds, fails, whole, Leaves: false, Chooses: !IsWord(head, "while"));
            }
            else
            {
                Untested().Push(new Tested(holds, fails, whole, _scan.IsName(body) && Leaving.Contains(_scan.Text(body)), Chooses: !IsWord(head, "while")));
            }
        }

        private Stack<Tested> Untested() => Top.Untested ??= new Stack<Tested>();

        /// <summary>Whether what follows what ends at <paramref name="at"/> is another branch of an <c>if</c>.</summary>
        private bool Branches(int at) => IsWord(at, "else") || IsWord(at, "elseif");

        /// <summary>The block of <paramref name="frame"/> has ended at <paramref name="at"/>, and with it the statement it is of, but where another branch follows it.</summary>
        private void Branched(Frame frame, int at)
        {
            var more = Branches(Is(at, "}") ? _scan.Next(at) : at);
            Ended(Top, at);

            if (frame.Tested is not { } tested)
            {
                Unwind(more, at);
                return;
            }

            if (!more || !tested.Chooses)
            {
                Unwind(more, at);
            }

            Drop(tested.Holds, at);
            Past(tested, tested.Whole && frame.Leaves, more && tested.Chooses, at);
        }

        /// <summary>
        /// What <paramref name="tested"/>'s condition proves where it does not hold: past its <c>if</c>, where what it stands before has
        /// <paramref name="left"/> the block; else in the branch that follows, where one does (<paramref name="more"/>), a statement in no braces
        /// of its own, which may be another <c>if</c>.
        /// </summary>
        private void Past(Tested tested, bool left, bool more, int at)
        {
            if (left)
            {
                Hold(tested.Fails, at, Top.Block);
            }
            else if (more)
            {
                Hold(tested.Fails, at);
                Untested().Push(new Tested(tested.Fails, new Proofs(), Whole: false, Leaves: false, Chooses: false));
                return;
            }

            Drop(tested.Fails, at);
        }

        /// <summary>
        /// Ends, at <paramref name="at"/>, the statements in no braces around the one that ends there: all of them, or, where another
        /// branch follows (<paramref name="more"/>), those in the innermost <c>if</c> it can be of, which PHP takes it to be.
        /// </summary>
        private void Unwind(bool more, int at)
        {
            while (Top.Untested is { } untested && untested.TryPop(out var tested))
            {
                Work.Step();
                Drop(tested.Holds, at);
                Past(tested, tested.Whole && tested.Leaves, more && tested.Chooses, at);

                if (more && tested.Chooses)
                {
                    return;
                }
            }
        }

        /// <summary>A statement ends at <paramref name="at"/>, and with it those in no braces it stands in.</summary>
        private void EndedStatement(int at)
        {
            Ended(Top, at);
            Unwind(Branches(_scan.Next(at)), at);
        }

        private void Begin(Loop loop, int at) => Add(new Event(EventKind.Loop, at, Top.Scope) { Loop = loop });

        private void End(Loop loop, int at)
        {
            loop.End = at;
            loop.Changes = variables._changes.Count;
            Add(new Event(EventKind.EndLoop, at, file) { Loop = loop });
        }

        /// <summary>The variable <paramref name="name"/> is given a value at <paramref name="at"/>: what the expression from <paramref name="from"/> gives, or one the code does not say.</summary>
        private void Given(Scope scope, Block block, string name, int at, int from = -1, bool sure = false)
        {
            scope.Of(name).Writes.Add(at);
            Add(new Event(EventKind.Value, at, scope) { Block = block, Name = name, From = from, To = at, Sure = sure });
        }

        private void Typed(Scope scope, Block block, string name, int at, int from, int to)
        {
            scope.Of(name).Writes.Add(at);
            Add(new Event(EventKind.Type, at, scope) { Block = block, Name = name, From = from, To = to, Sure = true });
        }

        private void Any(int at)
        {
            if (!Top.Declares)
            {
                Top.Scope.Any.Add(at);
                Add(new Event(EventKind.Any, at, Top.Scope));
            }
        }

        /// <summary>Reads the token at <paramref name="at"/>; answers the last it read.</summary>
        private int Token(int at)
        {
            Work.Step();

            switch (_scan[at].Kind)
            {
                case ScanTokenKind.Text:
                    // Code in a string that gives a variable a value: of which, the pass does not look.
                    if (variables._text.Interpolations.TryGetValue(_scan[at].Start, out var holes) && holes.Any(hole => Holds(hole.Item1, hole.Item2)))
                    {
                        Any(at);
                    }

                    return at;

                // ${$name} = 1: any variable, by a name the code computes. The $ before the brace is no token of its own.
                case ScanTokenKind.Punctuation when Is(at, "{") && _scan[at].Start > 0 && _scan.Source[_scan[at].Start - 1] == '$':
                    Any(at);
                    return Punctuation(at);

                case ScanTokenKind.Name:
                    return IsVariable(at) ? VariableAt(at) : Word(at);

                case ScanTokenKind.Punctuation:
                    return Punctuation(at);

                default:
                    return at;
            }
        }

        private bool Holds(long start, long end)
        {
            var called = false;

            for (var index = start; index < end; index++)
            {
                var character = _scan.Source[index];

                // Given a value, or to a call.
                if (character == '=' || (called && character == '$'))
                {
                    return true;
                }

                called |= character == '(';
            }

            return false;
        }

        private int Punctuation(int at)
        {
            if (_ending.Remove(at, out var ended))
            {
                End(ended, at);
            }

            if (Is(at, "(") || Is(at, "["))
            {
                // [$a, 'k' => $b] = f(): each it names is given what no code says.
                if (Is(at, "[") && Is(_scan.Next(_scan.CloseOf(at)), "=") && !EndsValue(_scan.Previous(at)))
                {
                    Target(at + 1, _scan.CloseOf(at));
                }

                var (call, computes) = Is(at, "(") && !Top.Declares && !_parameters.ContainsKey(at) ? Called(at) : (null, false);
                _frames.Push(new Frame(FrameKind.Group, Top.Scope, Top.Block) { Open = at, Declares = Top.Declares || _parameters.ContainsKey(at), Call = call, Computes = computes });
                return at;
            }

            if (Is(at, "{"))
            {
                Brace(at);
                return at;
            }

            if (Is(at, ")") || Is(at, "]") || Is(at, "}"))
            {
                if (_scan.Match(at) is not (var open and >= 0))
                {
                    return at;
                }

                while (_frames.Count > 1 && Top.Open != open)
                {
                    Leave(at);
                }

                if (_frames.Count > 1)
                {
                    var closed = Top;
                    var proved = Is(at, ")") ? closed.Condition : null;
                    closed.Condition = proved is null ? closed.Condition : null;
                    Leave(at);

                    if (IsAssert(closed))
                    {
                        Asserted(closed, proved, at);
                    }
                    else if (closed.Call is { Kind: CodeChangeKinds.Method, Name: var method, At: var name } && string.Equals(method, InstanceAssertion, StringComparison.OrdinalIgnoreCase))
                    {
                        InstanceAsserted(name, open, at);
                    }

                    if (Is(at, ")") && _scan.Previous(open) is var head && (IsWord(head, "if") || IsWord(head, "elseif")))
                    {
                        proved ??= new Condition();
                    }

                    if (proved is not null)
                    {
                        Closed(proved, open, at);
                    }

                    Handed(closed, at);
                }

                // Past a function's parameters, what it takes and its return type, to its body.
                return _parameters.TryGetValue(open, out var signature) ? Math.Max(at, signature.Body - 1) : at;
            }

            if (_scan.EndsStatement(at) || Is(at, ","))
            {
                LeaveExpressions(at);

                if (Is(at, ","))
                {
                    if (IsAssert(Top) && Top.Argument == 0)
                    {
                        Top.Asserted = Settled(Top.Condition, at);
                    }

                    Top.Argument++;
                    Ended(Top, at);
                }
                else
                {
                    EndedStatement(at);
                }

                return at;
            }

            if (Is(at, "=>"))
            {
                if (_bodies.TryGetValue(at, out var arrow))
                {
                    Enter(at, arrow, FrameKind.Arrow, open: -1);
                }
                else if (Top is { Kind: FrameKind.Type, Hooks: true })
                {
                    Enter(at, null, FrameKind.Arrow, open: -1);
                }
                else
                {
                    LeaveExpressions(at);
                    Ended(Top, at);
                }

                return at;
            }

            if (Is(at, "?"))
            {
                Top.Conditionals++;
                Chosen(at);
            }
            else if (Is(at, ":"))
            {
                Colon(at);
            }
            else if (Is(at, "&&") || Is(at, "||"))
            {
                Join(at, Is(at, "&&"));
            }
            else if (_scan.Text(at) is { } operation && operation != "!" && !Top.Declares)
            {
                // One that takes what stands before it whole, or gives a property it.
                if (operation == "??" || Assigns.Contains(operation))
                {
                    var began = Top.Condition is null or { Joined: false, Either: false, Conditionals.Count: 0 };
                    Ended(Top, at);
                    Top.Condition = operation == "=" && began ? null : new Condition { Untold = true };
                }
                else
                {
                    Other(at);
                }
            }

            return at;
        }

        /// <summary>A conditional operator's <c>?</c>: what the condition before it proves holds in its middle, or in its last.</summary>
        private void Chosen(int at)
        {
            if (Top.Declares)
            {
                return;
            }

            var condition = Top.Condition ??= new Condition();
            EndNone(condition, at);
            var (middle, last) = (new Proofs(), new Proofs());

            if (!condition.Untold)
            {
                Suspend(condition.False, at);
                middle.Take(condition.True);
                last.Take(condition.False);
            }

            Drop(condition.Last, at);
            condition.Conditionals.Push((middle, last));
        }

        /// <summary>
        /// What the parenthesis at <paramref name="at"/> calls, where it does: a function by its name, a method of whatever type, a
        /// constructor; or what the code computes.
        /// </summary>
        private ((string Kind, string Name, int At)? Call, bool Computes) Called(int at)
        {
            var name = _scan.Previous(at);

            if (Is(name, ")") || Is(name, "]"))
            {
                var head = _scan.Match(name) is var opened and >= 0 ? _scan.Previous(opened) : -1;
                return (null, Is(name, "]") || head < 0 || !_scan.IsName(head) || IsVariable(head) || !NoCalls.Contains(_scan.Text(head)));
            }

            if (Is(name, "}"))
            {
                return (null, _scan.Match(name) is var brace and >= 0 && IsAccessor(_scan.Previous(brace)));
            }

            if (name < 0 || !_scan.IsName(name))
            {
                return (null, false);
            }

            var before = _scan.Previous(name);

            return IsVariable(name) || (IsWord(name, "class") && !IsAccessor(before)) ? (null, true)
                : IsAccessor(before) ? ((CodeChangeKinds.Method, _scan.Text(name), name), false)
                : IsWord(before, "new") ? ((CodeChangeKinds.Method, "__construct", name), false)
                : NoCalls.Contains(_scan.Text(name)) ? (null, false)
                : ((CodeChangeKinds.Function, _scan.Text(name).TrimStart('\\').Replace('\\', '.'), name), false);
        }

        /// <summary>The call whose parenthesis <paramref name="frame"/> is ends at <paramref name="at"/>: each variable given to it may have been taken by reference.</summary>
        private void Handed(Frame frame, int at)
        {
            foreach (var (written, argument) in frame.Closures ?? [])
            {
                if (frame.Call is not { } called)
                {
                    break;
                }

                written.Change = variables._changes.Count;
                variables._changes.Add(new ExtractChange(called.Kind, called.Name) { Argument = argument, Closure = true });
                variables._callees.Add(called.At);
                Add(new Event(EventKind.Pass, at, frame.Scope));
            }

            foreach (var (name, argument) in frame.Passed ?? [])
            {
                var kept = variables.Kept(name);
                var closure = variables._closures.Contains(kept);

                if (frame.Call is not { } call)
                {
                    Given(frame.Scope, frame.Block, name, at);

                    if (closure)
                    {
                        variables._reboundNames.Add(kept);
                    }

                    continue;
                }

                var changes = variables._changes;

                if (closure)
                {
                    var first = changes.Count;

                    if (variables._handed.TryGetValue(kept, out var before))
                    {
                        changes[before.Last] = changes[before.Last] with { Next = first };
                        first = before.First;
                    }

                    variables._handed[kept] = (first, changes.Count);
                    changes.Add(new ExtractChange(call.Kind, call.Name) { Argument = argument, Closure = true });
                    variables._callees.Add(call.At);
                    Add(new Event(EventKind.Pass, at, frame.Scope));
                }

                var passes = frame.Scope.Of(name).Passes;

                if (passes.Count > 0)
                {
                    changes[passes[^1]] = changes[passes[^1]] with { Next = changes.Count };
                }

                passes.Add(changes.Count);
                changes.Add(new ExtractChange(call.Kind, call.Name) { Argument = argument });
                variables._callees.Add(call.At);
                Add(new Event(EventKind.Pass, at, frame.Scope) { Name = name });
            }
        }

        /// <summary>A colon: a conditional operator's, which ends what stands between; or what opens a block of the alternative syntax.</summary>
        private void Colon(int at)
        {
            if (_alternative.TryGetValue(at, out var ends))
            {
                LeaveExpressions(at);
                Enter(new Frame(FrameKind.Block, Top.Scope, new Block(Top.Block)) { Ends = ends, Switches = ends == "endswitch", Body = _looped.GetValueOrDefault(at), Tested = Taken(at) });
                return;
            }

            while (Top.Conditionals == 0 && Top.IsExpression)
            {
                Leave(at);
            }

            if (Top.Conditionals == 0)
            {
                Ended(Top, at);
                _began = Top.Kind == FrameKind.Case ? at : _began;
                return;
            }

            Top.Conditionals--;

            if (Top.Condition is { } condition)
            {
                EndNone(condition, at);
                Drop(condition.True, at);
                Drop(condition.False, at);

                if (condition.Conditionals.TryPop(out var conditional))
                {
                    Drop(conditional.Middle, at);
                    Hold(conditional.Last, at);
                    condition.Last.Take(conditional.Last);
                }

                condition.Other = true;
            }
        }

        private void Enter(Frame frame) => _frames.Push(frame);

        private Tested? Taken(int at) => _tested.Remove(at, out var tested) ? tested : null;

        private void Brace(int at)
        {
            if (_bodies.TryGetValue(at, out var signature))
            {
                Enter(at, signature, FrameKind.Function, at);
            }
            else if (Top is { Kind: FrameKind.Type, Hooks: true })
            {
                Enter(at, null, FrameKind.Function, at);
            }
            else if (_types.Contains(at) || Top.Kind == FrameKind.Type)
            {
                Enter(new Frame(FrameKind.Type, Top.Scope, Top.Block) { Open = at, Declares = true, Hooks = !_types.Contains(at) });
            }
            else
            {
                var block = new Block(Top.Block);

                Enter(new Frame(FrameKind.Block, Top.Scope, block) { Open = at, Declares = Top.Declares, Switches = _switches.Contains(at), Body = _looped.GetValueOrDefault(at), Tested = Taken(at) });

                if (_caught.TryGetValue(at, out var caught))
                {
                    Typed(Top.Scope, block, caught.Name, at, caught.From, caught.To);
                }
            }
        }

        /// <summary>Enters the body at <paramref name="at"/> of a function, a hook's where it has no signature: its parameters each of its declared type.</summary>
        private void Enter(int at, Signature? signature, FrameKind kind, int open)
        {
            var body = new Block(null);
            var scope = new Scope(signature is { Arrow: true } ? Top.Scope : null, at, body) { Closure = signature?.Closure };

            foreach (var (name, shared) in signature?.Takes ?? [])
            {
                if (shared)
                {
                    scope.Shared.Add(name);
                    Top.Scope.Shared.Add(name);
                }
                else
                {
                    scope.Takes.Add(name);
                }
            }

            Add(new Event(EventKind.Scope, at, scope));
            _frames.Push(new Frame(kind, scope, body) { Open = open });

            if (signature is null)
            {
                return;
            }

            foreach (var (start, end) in ScanCalls.Split(_scan, signature.Open + 1, signature.Close, null))
            {
                Parameter(scope, body, at, start, end);
            }
        }

        /// <summary>One parameter, from <paramref name="start"/> to <paramref name="end"/>: past its attributes, its type and its variable, one by reference shared with the caller's, a spread one a list.</summary>
        private void Parameter(Scope scope, Block body, int at, int start, int end)
        {
            while (start < end && Is(start, "#") && _scan.Opens(_scan.Next(start)))
            {
                start = Math.Min(_scan.Past(_scan.Next(start)), end);
            }

            var type = start;

            while (start < end && !IsVariable(start))
            {
                Work.Step();

                // private(set): a modifier's own parentheses; those of a type hold names the type is made of.
                if (_scan.IsName(start) && PhpReading.IsModifier(_scan, start))
                {
                    type = Is(_scan.Next(start), "(") ? _scan.Past(_scan.Next(start)) : _scan.Next(start);
                    start = type;
                    continue;
                }

                start = _scan.Next(start);
            }

            if (start >= end)
            {
                return;
            }

            var name = _scan.Text(start);
            var before = _scan.Previous(start);
            var spreads = Is(before, "...");
            before = spreads ? _scan.Previous(before) : before;

            if (Is(before, "&") && before >= type)
            {
                scope.Shared.Add(name);
            }
            else if (spreads)
            {
                Given(scope, body, name, at, sure: true);
            }
            else
            {
                Typed(scope, body, name, at, type, start);
            }
        }

        /// <summary>Whether the token at <paramref name="at"/> ends a value, which an operator or an element may follow.</summary>
        private bool EndsValue(int at)
            => at >= 0 && (_scan[at].Kind is ScanTokenKind.Text ? true
                : _scan.IsName(at) ? !BeforeReference.Contains(_scan.Text(at))
                : Is(at, ")") || Is(at, "]") || Is(at, "}"));

        /// <summary>The variables from <paramref name="from"/> to <paramref name="to"/> that stand there themselves are each given a value no code says.</summary>
        private void Target(int from, int to)
        {
            for (var index = from; index < to && index < _scan.Count; index++)
            {
                if (IsBare(index))
                {
                    _targets.Add(index);
                }
            }
        }

        private int VariableAt(int at)
        {
            var name = _scan.Text(at);
            var next = _scan.Next(at);

            if (Top.Declares || name == "$this" || IsAccessor(_scan.Previous(at)))
            {
                return at;
            }

            // $GLOBALS['x']: a variable of the top, by its name; by one the code computes, any of them.
            if (name == "$GLOBALS")
            {
                variables.Globals.Add(Is(next, "[") && _scan.Next(_scan.Next(next)) == _scan.CloseOf(next) && _scan.Value(_scan.Next(next)) is { } key ? $"${key}" : "*");
            }

            // $$name: any variable, by a name the code computes.
            if (name.StartsWith("$$", StringComparison.Ordinal))
            {
                Any(at);
                return at;
            }

            // f($x), f(a: $x): a variable given to a call as it is.
            if (Top is { Kind: FrameKind.Group } group && (group.Call is not null || group.Computes) && (Is(next, ",") || Is(next, ")")))
            {
                var before = _scan.Previous(at);
                var named = Is(before, ":") && _scan.Previous(_scan.Previous(before)) is var first && (first == group.Open || Is(first, ","));

                if (named || before == group.Open || Is(before, ","))
                {
                    (group.Passed ??= []).Add((name, named ? null : group.Argument));
                }
            }

            if (Is(_scan.Previous(at), "&") && IsBare(at) && !EndsValue(_scan.Previous(_scan.Previous(at))))
            {
                Top.Scope.Shared.Add(name);
            }

            if (_targets.Remove(at))
            {
                Given(Top.Scope, Top.Block, name, at);
                return at;
            }

            if (next >= _scan.Count || _scan[next].Kind != ScanTokenKind.Punctuation || _scan.Text(next) is not { } operation || !Assigns.Contains(operation))
            {
                return at;
            }

            var from = _scan.Next(next);
            var sure = operation != "??=" && Top.IsStatements && StartsStatement(at);

            if (operation == "=" && Is(from, "&"))
            {
                Top.Scope.Shared.Add(name);
            }

            _frames.Push(new Frame(FrameKind.Value, Top.Scope, Top.Block) { Name = name, From = operation is "=" or "??=" ? from : -1, Sure = sure });
            return next;
        }

        private bool StartsStatement(int at)
            => _scan.Previous(at) is var before && (before < 0 || Is(before, "{") || Is(before, "}") || _scan.EndsStatement(before) || before == _began || _alternative.ContainsKey(before));

        private int Word(int at)
        {
            var previous = _scan.Previous(at);

            if (IsAccessor(previous))
            {
                return at;
            }

            var word = _scan.Text(at).ToLowerInvariant();
            var next = _scan.Next(at);

            switch (word)
            {
                case "function" or "fn":
                    Function(at, word == "fn");
                    return at;

                case "class" or "interface" or "trait" or "enum":
                    if ((_scan.IsName(next) && !IsVariable(next)) || (word == "class" && (Is(next, "(") || Is(next, "{"))))
                    {
                        for (; next < _scan.Count && !Is(next, "{") && !_scan.EndsStatement(next) && !Is(next, "}"); next = _scan.Opens(next) ? _scan.Past(next) : _scan.Next(next))
                        {
                            Work.Step();
                        }

                        if (Is(next, "{"))
                        {
                            _types.Add(next);
                        }
                    }

                    return at;

                case "goto":
                    Top.Scope.Jumps = true;
                    return at;

                case "static" or "global" when IsVariable(next) && !Top.Declares:
                    Share(next, word == "global");
                    return at;
            }

            if (Top.Declares)
            {
                return at;
            }

            if (Leaving.Contains(word) && Top.IsStatements && StartsStatement(at))
            {
                Top.Leaves = true;
            }

            switch (word)
            {
                case "instanceof":
                    Test(at);
                    return at;

                case "do":
                    Do(at, next);
                    return at;

                case "while" or "for" or "foreach" when Is(next, "(") && !_closing.Remove(at):
                    Loops(at, next, word);
                    return at;

                case "if" or "elseif" when Is(next, "("):
                    Alternative(_scan.Next(_scan.CloseOf(next)), "endif", word == "elseif", at);
                    return at;

                case "else":
                    Alternative(next, "endif", again: true, at);
                    return at;

                case "declare" when Is(next, "("):
                    Alternative(_scan.Next(_scan.CloseOf(next)), "enddeclare", again: false, at);
                    return at;

                case "switch" when Is(next, "("):
                    var body = _scan.Next(_scan.CloseOf(next));

                    if (Is(body, "{"))
                    {
                        _switches.Add(body);
                    }

                    Alternative(body, "endswitch", again: false, at);
                    return at;

                case "case" or "default" when Top.Switches || Top.Kind == FrameKind.Case:
                    if (Top.Kind == FrameKind.Case)
                    {
                        Leave(at);
                    }

                    Enter(new Frame(FrameKind.Case, Top.Scope, new Block(Top.Block)));
                    return at;

                case "endif" or "endwhile" or "endfor" or "endforeach" or "endswitch" or "enddeclare":
                    Ends(at, word);
                    return at;

                case "catch" when Is(next, "("):
                    Catch(next);
                    return at;

                case "and" or "or" or "xor":
                    while (Top.Kind == FrameKind.Value)
                    {
                        Leave(at);
                    }

                    Ended(Top, at);
                    Top.Condition = new Condition { Untold = true };
                    return at;

                case "unset" or "list" when Is(next, "("):
                    if (word == "unset" || Is(_scan.Next(_scan.CloseOf(next)), "="))
                    {
                        Target(next + 1, _scan.CloseOf(next));
                    }

                    return at;
            }

            var function = word.TrimStart('\\');

            if (WritingAny.Contains(function) && !IsWord(previous, "function") && !IsWord(previous, "new") && (function is not ("extract" or "eval") || Is(next, "(")) && !Is(next, ":"))
            {
                Any(at);
            }
            else if (Is(next, "(") && Writing.TryGetValue(function, out var places) && !IsWord(previous, "function") && !IsWord(previous, "new"))
            {
                var given = ScanCalls.Split(_scan, next + 1, _scan.CloseOf(next), null);

                foreach (var place in places.Where(place => place < given.Count))
                {
                    if (IsBare(given[place].Start))
                    {
                        _targets.Add(given[place].Start);
                    }
                }
            }

            return at;
        }

        /// <summary>The variables a <c>global</c> or a <c>static</c> names from <paramref name="at"/>: each shared with code elsewhere, or with the next call.</summary>
        private void Share(int at, bool global)
        {
            var named = true;

            for (; at < _scan.Count && !_scan.EndsStatement(at) && !Is(at, "}") && !Is(at, ")"); at = _scan.Opens(at) ? _scan.Past(at) : _scan.Next(at))
            {
                Work.Step();

                if (named && IsVariable(at))
                {
                    Top.Scope.Shared.Add(_scan.Text(at));

                    if (global)
                    {
                        variables.Globals.Add(_scan.Text(at).StartsWith("$$", StringComparison.Ordinal) ? "*" : _scan.Text(at));
                    }
                }

                named = Is(at, ",");
            }
        }

        /// <summary>The signature of the function whose word stands at <paramref name="at"/>, kept for where its parameters open and its body begins.</summary>
        private void Function(int at, bool arrow)
        {
            var open = _scan.Next(at);
            open = Is(open, "&") ? _scan.Next(open) : open;
            open = !arrow && _scan.IsName(open) ? _scan.Next(open) : open;

            if (!Is(open, "(") || _scan.Match(open) is not (var close and > 0))
            {
                return;
            }

            var takes = new List<(string, bool)>();
            var body = _scan.Next(close);

            if (IsWord(body, "use") && _scan.Next(body) is var taken && Is(taken, "(") && _scan.Match(taken) is var past and > 0)
            {
                takes.AddRange(_scan.Code(taken + 1, past).Where(IsVariable).Select(index => (_scan.Text(index), Is(_scan.Previous(index), "&"))));
                body = _scan.Next(past);
            }

            while (body < _scan.Count && !Is(body, "{") && !Is(body, "=>") && !_scan.EndsStatement(body) && !Is(body, "}"))
            {
                Work.Step();
                body = _scan.Opens(body) ? _scan.Past(body) : _scan.Next(body);
            }

            var signature = new Signature(open, close, body, arrow, takes, arrow || _scan.Previous(open) == at || Is(_scan.Previous(open), "&") ? BindingOf(at) : null);
            _parameters[open] = signature;

            if (Is(body, arrow ? "=>" : "{"))
            {
                _bodies[body] = signature;
            }
        }

        /// <summary>How the expression the closure whose word is at <paramref name="at"/> stands in binds it.</summary>
        private Binding BindingOf(int at)
        {
            var binding = new Binding();
            var before = _scan.Previous(at);
            before = IsWord(before, "static") ? _scan.Previous(before) : before;

            // (function () {})->call($x), (fn () => 1)->bindTo($x, X::class)
            if (Is(before, "(") && _scan.Match(before) is var close and > 0 && variables.IsRebinding(_scan.Next(close)))
            {
                var name = _scan.Next(_scan.Next(close));
                Bind(binding, _scan.Next(name), 0);
                binding.OfThis = IsWord(name, "call");
                return binding;
            }

            if (Is(before, "=") && _scan.Previous(before) is var given && IsBare(given))
            {
                binding.Variable = _scan.Text(given);
                return binding;
            }

            if (Top is not { Kind: FrameKind.Group } group || (group.Call is null && !group.Computes))
            {
                return binding;
            }

            var named = Is(before, ":") && _scan.Previous(_scan.Previous(before)) is var first && (first == group.Open || Is(first, ","));

            if (before == group.Open && variables.IsBind(_scan.Previous(before)))
            {
                Bind(binding, group.Open, 1);
            }
            else if (named || before == group.Open || Is(before, ","))
            {
                binding.Untold = group.Computes;
                (group.Closures ??= []).Add((binding, named ? null : group.Argument));
            }

            return binding;
        }

        /// <summary>The arguments of the call at <paramref name="open"/> from the <paramref name="from"/>th on: what is to be <c>$this</c>, and the class.</summary>
        private void Bind(Binding binding, int open, int from)
        {
            var given = ScanCalls.Split(_scan, open + 1, _scan.CloseOf(open), null).ToList();
            binding.Untold = given.Count <= from;
            binding.This = given.Count > from ? given[from] : null;
            binding.Class = given.Count > from + 1 ? given[from + 1] : null;
        }

        private void Loops(int at, int open, string word)
        {
            var loop = new Loop();
            var close = _scan.CloseOf(open);
            var body = _scan.Next(close);

            Begin(loop, at);

            if (word == "foreach")
            {
                var given = open + 1;

                for (; given < close && !IsWord(given, "as"); given = _scan.Opens(given) ? _scan.Past(given) : _scan.Next(given))
                {
                    Work.Step();
                }

                Target(given, close);
            }

            Bodied(loop, body, $"end{word}");
        }

        /// <summary>The body of <paramref name="loop"/> at <paramref name="body"/>: a block, whose end is the loop's; none, a <c>;</c>; or one statement, whose loop is taken to last as long as what it stands in.</summary>
        private void Bodied(Loop loop, int body, string ends)
        {
            if (Is(body, "{"))
            {
                _looped[body] = loop;
            }
            else if (Is(body, ":"))
            {
                _looped[body] = loop;
                _alternative[body] = ends;
            }
            else if (_scan.EndsStatement(body) && !_ending.ContainsKey(body))
            {
                _ending[body] = loop;
            }
            else
            {
                (Top.Loose ??= new Stack<Loop>()).Push(loop);
            }
        }

        private void Do(int at, int body)
        {
            var loop = new Loop();
            Begin(loop, at);

            var word = Is(body, "{") ? _scan.Next(_scan.CloseOf(body)) : -1;
            var open = word < 0 ? -1 : _scan.Next(word);

            if (word >= 0 && IsWord(word, "while") && Is(open, "(") && _scan.Match(open) is var close and > 0)
            {
                _closing.Add(word);
                _ending[close] = loop;
            }
            else
            {
                (Top.Loose ??= new Stack<Loop>()).Push(loop);
            }
        }

        /// <summary>A block the alternative syntax may open at <paramref name="colon"/>, ended by <paramref name="ends"/>, or by the next branch, which this is where <paramref name="again"/>.</summary>
        private void Alternative(int colon, string ends, bool again, int at)
        {
            if (!Is(colon, ":"))
            {
                return;
            }

            if (again)
            {
                Ends(at, ends);
            }

            _alternative[colon] = ends;
        }

        /// <summary>Ends the block of the alternative syntax <paramref name="word"/> ends, where one stands open in the bracket or the braces around.</summary>
        private void Ends(int at, string word)
        {
            if (!_frames.TakeWhile(frame => frame.Open < 0).Any(frame => frame.Ends == word))
            {
                return;
            }

            while (Top.Ends != word)
            {
                Leave(at);
            }

            Leave(at);
        }

        private void Catch(int open)
        {
            var close = _scan.CloseOf(open);
            var body = _scan.Next(close);
            var variable = _scan.Previous(close);

            if (variable > open && IsVariable(variable) && Is(body, "{"))
            {
                _caught[body] = (open + 1, variable, _scan.Text(variable));
            }
        }
    }
}
