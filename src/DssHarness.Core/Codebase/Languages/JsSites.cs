using System.Text.RegularExpressions;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>What a name does where it stands (<see cref="JsSite"/>).</summary>
internal enum JsSiteRole
{
    /// <summary>It is read, written or named.</summary>
    Read,

    /// <summary>It is called: a function by its name, a tagged template's, a decorator, a base's constructor, a markup element's component.</summary>
    Call,

    /// <summary>It is a member called on a value.</summary>
    MemberCall,

    /// <summary>A <c>new</c> makes a value of it.</summary>
    Make,

    /// <summary>A class or an interface extends it.</summary>
    Extends,

    /// <summary>A class implements it.</summary>
    Implements,

    /// <summary>It is a member an object literal gives, of a function.</summary>
    Given,

    /// <summary>It is a module's, as an import, an export or a call loads it.</summary>
    Module,

    /// <summary>It is a module's, as a test runner's mock names it, which no compiler reads.</summary>
    Mocked,
}

/// <summary>One name of a file's code a compiler is asked what it is bound to.</summary>
/// <param name="Name">The name as it is written; a module's whole.</param>
/// <param name="Role">What it does there.</param>
/// <param name="At">Where it begins in the text; inside its quotes where a string writes it.</param>
/// <param name="Line">The line it is on, from 1.</param>
internal readonly record struct JsSite(string Name, JsSiteRole Role, long At, int Line)
{
    /// <summary>How many arguments it is given, where it is called and that is told; null elsewhere.</summary>
    public int? Arity { get; init; }

    /// <summary>Whether it is a member of what stands before it, which only that one's type tells.</summary>
    public bool Member { get; init; }

    /// <summary>Whether nothing there may make a value of it, though code writes it as a value: a member is taken of it by a dot, <c>Cart</c> of <c>Cart.empty()</c>, a value is asked whether it is one, <c>one instanceof Cart</c>, or it is compared, as a <c>switch</c> does by a <c>case</c>, or it is given out whole, <c>export default Cart</c>, and what imports that names it itself.</summary>
    public bool Holding { get; init; }

    /// <summary>Whether it stands in a type a declaration or a cast is written of, which makes no value of it.</summary>
    public bool Erased { get; init; }

    /// <summary>Whether it stands in a type a component's compiler makes code of (<c>defineProps&lt;Props&gt;()</c>), which is not gone as the code runs.</summary>
    public bool Compiled { get; init; }

    /// <summary>
    /// Whether markup writes it, an element's tag or an attribute's name: an element's own is the platform's, and one of a component's
    /// that no prop of it is named by goes to its element, so neither is said to be missing.
    /// </summary>
    public bool Markup { get; init; }

    /// <summary>Whether its import is of types alone, which no run makes.</summary>
    public bool TypeOnly { get; init; }
}

/// <summary>
/// Every name of a JavaScript or TypeScript file's code that a declaration may stand behind, for the project's own compiler to
/// say which: found by the grammar alone, and nothing of what one means - no scope is kept, no type guessed. A name that is a
/// word of the language where it stands, or one the file itself declares there, is asked too where the grammar does not
/// tell it cheaply: the compiler answers it with nothing, or with its own place. What an object literal calls its data is no
/// name of anything else's and is not asked.
/// </summary>
internal static class JsSites
{
    /// <summary>The words no declaration is named by, wherever they stand but as a member's name.</summary>
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else", "enum", "export",
        "extends", "false", "finally", "for", "function", "if", "implements", "import", "in", "instanceof", "new", "null", "return", "this",
        "throw", "true", "try", "typeof", "var", "void", "while", "with", "yield", "let", "await",
    };

    /// <summary>The words the language gives a meaning only where one may stand, before the name they say more of: a declaration may be named by any.</summary>
    private static readonly HashSet<string> Modifiers = new(StringComparer.Ordinal)
    {
        "abstract", "accessor", "async", "asserts", "declare", "get", "global", "infer", "interface", "keyof", "module", "namespace", "override", "private", "protected", "public",
        "readonly", "set", "static", "type", "unique",
    };

    /// <summary>The words that stand between two others: x as T, x of y.</summary>
    private static readonly HashSet<string> Between = new(StringComparer.Ordinal) { "as", "is", "of", "satisfies" };

    /// <summary>The names the language itself gives, which nothing declares.</summary>
    private static readonly HashSet<string> Innate = new(StringComparer.Ordinal)
    {
        "any", "arguments", "bigint", "boolean", "globalThis", "intrinsic", "never", "number", "object", "string", "symbol", "undefined", "unknown",
    };

    /// <summary>Whether <paramref name="name"/> may be the language's own where no declaration of it is found: nothing is said to be missing then.</summary>
    /// <param name="name">A name written alone.</param>
    public static bool IsInnate(string name) => Innate.Contains(name) || Modifiers.Contains(name) || Between.Contains(name);

    /// <summary>The words that stand before what one object literal's member is, saying how it is given.</summary>
    private static readonly HashSet<string> Giving = new(StringComparer.Ordinal) { "async", "get", "set", "*" };

    /// <summary>The names of <paramref name="text"/>'s code, in the order it writes them, its templates' and its markup's among them: linear in the text.</summary>
    /// <param name="text">The file, scanned.</param>
    /// <param name="markup">Whether it may hold markup.</param>
    /// <param name="typescript">Whether it is TypeScript.</param>
    /// <param name="shapes">Told what else the grammar says of them.</param>
    public static List<JsSite> Of(InterpolatedText text, bool markup, bool typescript, JsShapes shapes)
    {
        var sites = new List<JsSite>();
        var texts = new Stack<InterpolatedText>([text]);

        while (texts.TryPop(out var one))
        {
            new Reading(one, typescript, sites, shapes).Read(hole => texts.Push(JsLexer.Scan(one.Scan.Source, hole.Start, hole.End, one.Lines, markup, one.Closes)));
        }

        // The types of JavaScript are written in its comments, each module of theirs one the file's own types are told through.
        foreach (var comment in typescript ? [] : text.Scan.Comments)
        {
            Work.Step();
            var written = text.Scan.Source.Substring(comment.Start, comment.Length);

            if (written.StartsWith("/**", StringComparison.Ordinal))
            {
                sites.AddRange(CommentModule.Matches(written).Select(match => match.Groups["module"]).Select(name => new JsSite(name.Value, JsSiteRole.Module, comment.Start + name.Index, text.Lines.LineAt(comment.Start + name.Index)) { TypeOnly = true }));
            }
        }

        sites.Sort((left, right) => left.At.CompareTo(right.At));
        return sites;
    }

    /// <summary>A module a comment's types name: <c>import('./cart').Cart</c>, <c>@import { Cart } from './cart'</c>.</summary>
    private static readonly Regex CommentModule = LinearRegex.Compile(@"(?:\bimport\(\s*|@import\s[^'""@]*?\bfrom\s*)['""](?<module>[^'""\r\n]+)['""]");

    private sealed class Reading(InterpolatedText text, bool typescript, List<JsSite> sites, JsShapes shapes)
    {
        private readonly JsStatements _statements = new(text.Scan, typescript);
        private readonly ScannedText _scan = text.Scan;
        private readonly ScanCallRules _calls = (typescript ? JsReading.TsCalls : JsReading.JsCalls) with { Keywords = new HashSet<string>(StringComparer.Ordinal) };
        private readonly ScanTypeArguments? _types = typescript ? JsReading.TsTypes : null;

        /// <summary>The names a class or an interface is built on, by their token.</summary>
        private readonly Dictionary<int, JsSiteRole> _bases = [];

        /// <summary>The names a file gives out as its default, asks a value by or compares one with, by their token.</summary>
        private readonly HashSet<int> _held = [];

        /// <summary>What compares the values on both sides of it.</summary>
        private static readonly HashSet<string> Comparing = new(StringComparer.Ordinal) { "===", "!==", "==", "!=" };

        private bool Compares(int at) => at >= 0 && at < _scan.Count && Comparing.Contains(_scan.Text(at));

        /// <summary>The names a <c>new</c> makes a value of, by their token.</summary>
        private readonly HashSet<int> _made = [];

        public void Read(Action<(long Start, long End)> hole)
        {
            for (var at = 0; at < _scan.Count; at++)
            {
                Work.Step();
                var token = _scan[at];

                if (token.Kind == ScanTokenKind.Text)
                {
                    foreach (var span in text.Interpolations.GetValueOrDefault(token.Start) ?? [])
                    {
                        hole(span);
                    }

                    Elements(token);
                    Named(at);
                    continue;
                }

                var (previous, next) = (_scan.Previous(at), _scan.Next(at));

                // What stands after one of these is asked of or compared, and goes nowhere.
                if (_scan.IsName(next) && (Compares(at) || ((_scan.Is(at, "instanceof") || _scan.Is(at, "case")) && !JsReading.IsMember(_scan, previous))))
                {
                    _held.Add(LastOf(next));
                }

                if (token.Kind != ScanTokenKind.Name)
                {
                    continue;
                }

                var word = _scan.Text(at);

                if (JsReading.IsMember(_scan, previous))
                {
                    // new.target and import.meta are no value's members.
                    if (_scan.Is(_scan.Previous(previous), "new") || _scan.Is(_scan.Previous(previous), "import"))
                    {
                        continue;
                    }

                    if (_scan.Is(next, "="))
                    {
                        Gives(at, _scan.Next(next));
                        Values(at, _scan.Next(next), _statements.End(at, _scan.Count));
                    }

                    Name(at, word, next, member: true);
                    continue;
                }

                switch (word)
                {
                    case "import" or "require" when _scan.Is(next, "("):
                        Module(_scan.Next(next), JsSiteRole.Module, typeOnly: false);
                        continue;

                    case "import" when !JsReading.IsMember(_scan, next):
                        at = Binding(next) - 1;
                        continue;

                    case "export" when _scan.Is(next, "{") || _scan.Is(next, "*") || (_scan.Is(next, "type") && (_scan.Is(_scan.Next(next), "{") || _scan.Is(_scan.Next(next), "*"))):
                        at = Exporting(next) - 1;
                        continue;

                    case "export" when _scan.Is(next, "default") && _scan.Next(next) is var given && !_scan.Is(given, "class") && !_scan.Is(given, "function") && !_scan.Is(given, "async"):
                        Values(at, given, _statements.End(at, _scan.Count));
                        _held.Add(given);

                        // The compiler says it is declared at the word, or where its value begins.
                        if (shapes.Values.TryGetValue(token.Start, out var exported))
                        {
                            shapes.Values[_scan[next].Start] = shapes.Values[_scan[given].Start] = exported;
                        }

                        continue;

                    case "const" or "let" or "var" when _scan.IsName(next) && !_scan.Is(next, "enum"):
                        Declares(next);
                        continue;

                    case "function" when _scan.IsName(next) || (_scan.Is(next, "*") && _scan.IsName(_scan.Next(next))):
                        Runs(_scan.IsName(next) ? next : _scan.Next(next));
                        continue;

                    case "type" when typescript && _scan.IsName(next) && !Between.Contains(_scan.Text(next)):
                        Alias(next);
                        break;

                    case "class" or "interface" when _scan.IsName(next) || _scan.Is(next, "{") || _scan.Is(next, "<"):
                        Bases(next, word == "class");
                        continue;

                    case "new" when !_scan.Is(next, "("):
                        _made.Add(LastOf(next));
                        continue;

                    case "super" when _scan.Is(next, "("):
                        sites.Add(new("constructor", JsSiteRole.Call, token.Start, token.Line) { Arity = ScanCalls.CallArity(_scan, next, _scan.CloseOf(next), _calls) });
                        continue;
                }

                // new this(): of the class whose static member it stands in.
                if (word == "this" && _made.Contains(at))
                {
                    Name(at, word, next, member: false);
                    continue;
                }

                if (!Words.Contains(word) && word != "super" && !IsKeyword(at, word, previous, next))
                {
                    Name(at, word, next, member: false);
                }
            }
        }

        /// <summary>The name <paramref name="word"/> at <paramref name="at"/>, by what stands after it.</summary>
        private void Name(int at, string word, int next, bool member)
        {
            var token = _scan[at];
            JsSite Site(JsSiteRole role) => new(word, role, token.Start, token.Line) { Member = member, Holding = JsReading.IsMember(_scan, next) || Compares(next) || _held.Contains(at) };

            if (_bases.TryGetValue(at, out var built))
            {
                sites.Add(Site(built));
                return;
            }

            var call = ScanCalls.At(_scan, at, _calls);

            if (call is null && _scan.Is(next, "?.") && _scan.Is(_scan.Next(next), "("))
            {
                var open = _scan.Next(next);
                sites.Add(Site(member ? JsSiteRole.MemberCall : JsSiteRole.Call) with { Arity = ScanCalls.CallArity(_scan, open, _scan.CloseOf(open), _calls) });
                return;
            }

            if (_made.Contains(at))
            {
                sites.Add(Site(JsSiteRole.Make) with { Arity = call?.Arity });
                return;
            }

            if (call is { } called)
            {
                // A method an object literal gives, or a class declares, whose own place the compiler answers; no call.
                if (!member && _scan.Is(_scan.Next(called.Close), "{") && !_scan.Is(_scan.Previous(at), "function"))
                {
                    sites.Add(Site(JsSiteRole.Given));
                    return;
                }

                if (!member && typescript && _scan.Is(_scan.Next(called.Close), ":") && Begins(at))
                {
                    sites.Add(Site(JsSiteRole.Given));
                    return;
                }

                sites.Add(Site(member ? JsSiteRole.MemberCall : JsSiteRole.Call) with { Arity = called.Arity });

                if (!member && word == "defineModel" && _scan.Next(called.Open) is var first && first < _scan.Count && _scan[first].Kind != ScanTokenKind.Text)
                {
                    shapes.Model = token.Start;
                }

                if (member && JsTests.NamesModule(_scan.IsName(_scan.Previous(_scan.Previous(at))) ? _scan.Text(_scan.Previous(_scan.Previous(at))) : null, word))
                {
                    Module(_scan.Next(called.Open), JsSiteRole.Mocked, typeOnly: false);
                }

                return;
            }

            if (_scan.Is(_scan.Previous(at), "@") || IsTemplate(next))
            {
                sites.Add(Site(member ? JsSiteRole.MemberCall : JsSiteRole.Call));
                return;
            }

            if (!member && _scan.Is(next, ":") && Begins(at))
            {
                // { size: n } = shape: the member of what is taken apart, read.
                if (IsPattern(at))
                {
                    sites.Add(Site(JsSiteRole.Read) with { Member = true });
                    return;
                }

                Gives(at, _scan.Next(next));

                if (Enclosing(at) is >= 0 and var open && _scan.CloseOf(open) is var close)
                {
                    Values(at, _scan.Next(next), ScanCalls.TopLevel(_scan, next, close, ",", _types));
                }
            }

            if (!member && _scan.Is(next, ":") && !_scan.Is(_scan.Previous(at), "case") && !ScanCalls.IsConditionalColon(_scan, next))
            {
                // What an object literal calls a function it gives is a member's name where its type is told; what it calls its data, nobody else's.
                if (Begins(at) && IsFunction(_scan.Next(next)))
                {
                    sites.Add(Site(JsSiteRole.Given));
                }

                return;
            }

            if (!member && ScanCalls.NamesLabel(_scan, at))
            {
                return;
            }

            // { size }: the local it reads, and the member it gives.
            var shorthand = !member && Begins(at) && (_scan.Is(next, ",") || _scan.Is(next, "}")) && IsLiteral(at);

            if (shorthand)
            {
                shapes.Given[token.Start] = token.Start;
            }

            sites.Add(Site(shorthand ? JsSiteRole.Given : JsSiteRole.Read));
        }

        /// <summary>Tells that the member named at <paramref name="at"/> is given what begins at <paramref name="value"/>, where that is a name's value whole.</summary>
        private void Gives(int at, int value)
        {
            if (_scan.IsName(value) && !Words.Contains(_scan.Text(value)) && LastOf(value) is var last
                && _scan.Next(last) is var after && (_scan.Is(after, ",") || _scan.Is(after, "}") || _scan.EndsStatement(after) || after >= _scan.Count || _scan[after].Line > _scan[last].EndLine))
            {
                shapes.Given[_scan[at].Start] = _scan[last].Start;
            }
        }

        /// <summary>
        /// Whether <paramref name="word"/> at <paramref name="at"/> is the language's there: one that says more of the name, the
        /// brackets or the function it stands before, or one between two others.
        /// </summary>
        private bool IsKeyword(int at, string word, int previous, int next)
        {
            if (Between.Contains(word))
            {
                return JsReading.EndsOperand(_scan, previous) && (!_scan.Is(next, "(") || _scan[previous].EndLine == _scan[at].Line);
            }

            if (!Modifiers.Contains(word))
            {
                return false;
            }

            return next < _scan.Count && ((_scan.IsName(next) && !Between.Contains(_scan.Text(next)) && !_scan.Is(next, "in") && !_scan.Is(next, "instanceof"))
                || (word == "async" && (_scan.Is(next, "*") || (_scan.Is(next, "(") && _scan.Is(_scan.Next(_scan.CloseOf(next)), "=>"))))
                || (word is "static" or "global" && _scan.Is(next, "{"))
                || (word is "get" or "set" or "static" or "readonly" && _scan.Is(next, "[") && !JsReading.EndsOperand(_scan, previous))
                || (word is "module" or "get" or "set" or "static" && _scan[next].Kind == ScanTokenKind.Text));
        }

        /// <summary>A name a string writes: a member brackets read or call, one an object literal gives a function by.</summary>
        private void Named(int at)
        {
            if (!_scan.IsString(_scan[at]) || _scan.Value(at) is not { Length: > 0 } name)
            {
                return;
            }

            var (previous, next) = (_scan.Previous(at), _scan.Next(at));
            JsSite Site(JsSiteRole role) => new(name, role, _scan[at].Start + 1, _scan[at].Line) { Member = role != JsSiteRole.Given };

            if (_scan.Is(previous, "[") && _scan.Is(next, "]") && JsReading.EndsOperand(_scan, JsReading.Unasserted(_scan, _scan.Previous(previous))))
            {
                var open = _scan.Next(next);
                sites.Add(_scan.Is(open, "(") ? Site(JsSiteRole.MemberCall) with { Arity = ScanCalls.CallArity(_scan, open, _scan.CloseOf(open), _calls) } : Site(JsSiteRole.Read));
            }
            else if (Begins(at) && _scan.Is(next, ":") && IsFunction(_scan.Next(next)))
            {
                sites.Add(Site(JsSiteRole.Given));
            }
        }

        /// <summary>The components the markup at <paramref name="token"/> opens an element of: a name with a capital or a dot, any other an element of the page's own.</summary>
        private void Elements(ScanToken token)
        {
            foreach (var (start, end) in text.Elements?.GetValueOrDefault(token.Start) ?? [])
            {
                Work.Step();
                var written = _scan.Source.Slice(start, end).ToString();
                var from = 0;

                if (!written.Contains('.', StringComparison.Ordinal) && !char.IsUpper(written[0]) && written[0] is not ('_' or '$'))
                {
                    continue;
                }

                foreach (var part in written.Split('.'))
                {
                    var last = from + part.Length == written.Length;
                    sites.Add(new(part, last ? from > 0 ? JsSiteRole.MemberCall : JsSiteRole.Call : JsSiteRole.Read, start + from, text.Lines.LineAt(start)) { Member = from > 0 });
                    from += part.Length + 1;
                }
            }
        }

        /// <summary>An import's statement, whose names at <paramref name="at"/> bind and read nothing: its module alone. Answers where the reading goes on.</summary>
        private int Binding(int at)
        {
            var typeOnly = _scan.Is(at, "type") && !_scan.Is(_scan.Next(at), "from") && !_scan.Is(_scan.Next(at), ",") && !_scan.Is(_scan.Next(at), "=");

            for (var cursor = at; cursor < _scan.Count; cursor = _scan.Opens(cursor) ? _scan.Past(cursor) : _scan.Next(cursor))
            {
                Work.Step();

                if (_scan[cursor].Kind == ScanTokenKind.Text)
                {
                    Module(cursor, JsSiteRole.Module, typeOnly);
                    return cursor + 1;
                }

                // import x = require('./x'), import x = ns.y: what it is given is code.
                if (_scan.Is(cursor, "=") || _scan.EndsStatement(cursor))
                {
                    return cursor + 1;
                }
            }

            return _scan.Count;
        }

        /// <summary>A list a file exports at <paramref name="at"/>, which binds and reads nothing: the module it is of, where it is another's. Answers where the reading goes on.</summary>
        private int Exporting(int at)
        {
            var typeOnly = _scan.Is(at, "type");
            var cursor = typeOnly ? _scan.Next(at) : at;
            cursor = _scan.Is(cursor, "{") ? _scan.Past(cursor) : _scan.Next(cursor);

            // export * as ns from './x'
            if (_scan.Is(cursor, "as"))
            {
                cursor = _scan.Next(_scan.Next(cursor));
            }

            if (!_scan.Is(cursor, "from"))
            {
                return cursor;
            }

            Module(_scan.Next(cursor), JsSiteRole.Module, typeOnly);
            return _scan.Next(cursor) + 1;
        }

        /// <summary>The module the string at <paramref name="at"/> names whole, where one stands there and no code makes more of it.</summary>
        private void Module(int at, JsSiteRole role, bool typeOnly)
        {
            var next = _scan.Next(at);

            if (at < _scan.Count && _scan.IsString(_scan[at]) && _scan.Value(at) is { Length: > 0 } name && (!(_scan.Is(_scan.Previous(at), "(")) || _scan.Is(next, ")") || _scan.Is(next, ",")))
            {
                sites.Add(new(name, role, _scan[at].Start + 1, _scan[at].Line) { TypeOnly = typeOnly });
            }
        }

        /// <summary>Tells what each name declared from <paramref name="at"/> on, after a <c>const</c>, a <c>let</c> or a <c>var</c>, is given.</summary>
        private void Declares(int at)
        {
            for (var end = _statements.End(at, _scan.Count); at < end;)
            {
                Work.Step();
                var stop = ScanCalls.TopLevel(_scan, at, end, ",", _types);

                if (_scan.IsName(at) && ScanCalls.TopLevel(_scan, at, stop, "=", _types) is var assign && assign < stop)
                {
                    Values(at, _scan.Next(assign), stop);
                }

                at = _scan.Next(stop);
            }
        }

        /// <summary>Tells the code the function named at <paramref name="at"/> runs.</summary>
        private void Runs(int at)
        {
            var end = _statements.End(at, _scan.Count);
            var open = ScanCalls.TopLevel(_scan, _scan.CloseOf(ScanCalls.TopLevel(_scan, at, end, "(", types: null)), end, "{", types: null);

            if (open < end)
            {
                shapes.Values[_scan[at].Start] = new JsValue(_scan[open].Start, _scan[_scan.LastOf(_scan.Past(open))].End, true, []);
            }
        }

        /// <summary>Tells what the name at <paramref name="at"/> is given, from <paramref name="value"/> to <paramref name="stop"/>: a function's code, or the names the value is made of.</summary>
        private void Values(int at, int value, int stop)
        {
            if (value >= stop || value >= _scan.Count)
            {
                return;
            }

            var names = new List<long>();
            var function = IsFunction(value);

            for (var index = function ? stop : value; index < stop;)
            {
                Work.Step();

                if (IsFunction(index))
                {
                    // A function it is given says what is done with the value, not what the value is.
                    index = _scan.Is(index, "async") ? _scan.Next(index) : index;
                    index = _scan.Is(index, "function") ? _scan.Past(ScanCalls.TopLevel(_scan, index, stop, "(", types: null)) : _scan.Opens(index) ? _scan.Past(index) : _scan.Next(index);
                }
                else if (_scan.Is(index, "{") || _scan.Is(index, "["))
                {
                    index = _scan.Past(index);
                }
                else if (_scan.Is(index, "<") && _types is { } types && ScanCalls.TypeArgumentsEnd(_scan, index, types) is var past && past > index)
                {
                    index = past;
                }
                else
                {
                    if (_scan.IsName(index) && !Words.Contains(_scan.Text(index)))
                    {
                        names.Add(_scan[index].Start);
                    }

                    index = _scan.Next(index);
                }
            }

            shapes.Values[_scan[at].Start] = new JsValue(_scan[value].Start, _scan[_scan.LastOf(stop)].End, function, names);
        }

        /// <summary>Tells the type alias named at <paramref name="at"/> where it is more than the members its braces write.</summary>
        private void Alias(int at)
        {
            var end = _statements.End(at, _scan.Count);
            var assign = ScanCalls.TopLevel(_scan, at, end, "=", _types);

            if (assign < end && _scan.Next(assign) is var open && !(_scan.Is(open, "{") && _scan.LastOf(end) is var last && (_scan.Is(last, ";") ? _scan.Previous(last) : last) == _scan.CloseOf(open)))
            {
                shapes.Worked.Add(_scan[at].Start);
            }
        }

        /// <summary>What the class or the interface whose name or body begins at <paramref name="at"/> is built on: the last name of each chain its clauses list, outside their type arguments.</summary>
        /// <param name="at">Where its name begins, or its body.</param>
        /// <param name="isClass">Whether it is a class.</param>
        private void Bases(int at, bool isClass)
        {
            JsSiteRole? clause = null;
            var (extends, named, listed) = (false, (long?)null, new List<JsListed>());
            var cursor = at;

            for (; cursor < _scan.Count && !_scan.Is(cursor, "{") && !_scan.EndsStatement(cursor);)
            {
                Work.Step();

                if (_scan.Is(cursor, "extends") || _scan.Is(cursor, "implements"))
                {
                    clause = _scan.Is(cursor, "extends") ? JsSiteRole.Extends : JsSiteRole.Implements;
                    extends |= isClass && clause == JsSiteRole.Extends;
                    cursor = _scan.Next(cursor);
                }
                else if (_scan.Is(cursor, "<") && _types is { } types && ScanCalls.TypeArgumentsEnd(_scan, cursor, types) is var past && past > cursor)
                {
                    cursor = past;
                }
                else if (_scan.Opens(cursor))
                {
                    cursor = _scan.Past(cursor);
                }
                else if (clause is { } built && _scan.IsName(cursor))
                {
                    var last = LastOf(cursor);

                    // What a call answers is built on, and the call made: class A extends mixin(B).
                    if (!_scan.Is(_scan.Next(last), "("))
                    {
                        _bases[last] = built;

                        if (isClass && built == JsSiteRole.Extends)
                        {
                            named = _scan[last].Start;
                        }
                        else
                        {
                            var end = _types is { } given && _scan.Is(_scan.Next(last), "<") && ScanCalls.TypeArgumentsEnd(_scan, _scan.Next(last), given) is var after && after > last ? after : _scan.Next(last);
                            listed.Add(new JsListed(_scan.Spelled(cursor, end), _scan[last].Start, end > _scan.Next(last)));
                        }
                    }

                    cursor = _scan.Next(last);
                }
                else
                {
                    cursor = _scan.Next(cursor);
                }
            }

            if ((extends || listed.Count > 0) && _scan.Is(cursor, "{") && _scan.Match(cursor) is var close and > 0)
            {
                shapes.Built.Add(new JsBuilt(_scan[close].Start, isClass, extends, named, listed));
            }
        }

        /// <summary>The token of the last name of the chain that begins at <paramref name="at"/>: <c>c</c> of <c>a.b.c</c>.</summary>
        private int LastOf(int at)
        {
            while (_scan.Is(_scan.Next(at), ".") && _scan.IsName(_scan.Next(_scan.Next(at))))
            {
                Work.Step();
                at = _scan.Next(_scan.Next(at));
            }

            return at;
        }

        /// <summary>Whether the token at <paramref name="at"/> begins a piece between braces or commas, as a member an object literal gives does, past the words that say how.</summary>
        private bool Begins(int at)
        {
            var before = _scan.Previous(at);

            while (before >= 0 && Giving.Contains(_scan.Text(before)))
            {
                before = _scan.Previous(before);
            }

            return _scan.Is(before, "{") || _scan.Is(before, ",");
        }

        /// <summary>Whether a function is what begins at <paramref name="at"/>: written as one, or an arrow.</summary>
        private bool IsFunction(int at)
            => _scan.Is(at, "async") || _scan.Is(at, "function")
                || (_scan.IsName(at) && _scan.Is(_scan.Next(at), "=>"))
                || (_scan.Is(at, "<") && typescript)
                || (_scan.Is(at, "(") && _scan.Match(at) is var close and > 0 && (_scan.Is(_scan.Next(close), "=>") || (typescript && _scan.Is(_scan.Next(close), ":"))));

        /// <summary>
        /// Whether the braces the name at <paramref name="at"/> stands alone between, or beside commas, are an object's a value is
        /// made of, and no pattern's, which takes a value apart, nor a block's.
        /// </summary>
        private bool IsLiteral(int at)
            => !IsPattern(at) && Enclosing(at) is >= 0 and var open && _scan.Previous(open) is var before
                && (_scan.Is(before, "=") || _scan.Is(before, "return") || _scan.Is(before, ":") || _scan.Is(before, "?") || _scan.Is(before, "[") || _scan.Is(before, "(") || _scan.Is(before, ","));

        /// <summary>Whether the braces around the name at <paramref name="at"/> take a value apart: <c>{ size: n } = shape</c>, <c>({ size }) =></c>, <c>for (const { size } of all)</c>.</summary>
        private bool IsPattern(int at) => Enclosing(at) is >= 0 and var open && _patterns!.Contains(open);

        /// <summary>
        /// Whether the bracket at <paramref name="open"/>, whose own is <paramref name="around"/>, opens a pattern: one a value is
        /// given to, a parameter's, or a part of one.
        /// </summary>
        private bool OpensPattern(int open, int around)
        {
            if (!_scan.Is(open, "{") && !_scan.Is(open, "["))
            {
                return false;
            }

            var (before, after) = (_scan.Previous(open), _scan.Next(_scan.CloseOf(open)));

            if (_scan.Is(after, "=") || ((_scan.Is(after, "of") || _scan.Is(after, "in")) && (_scan.Is(before, "const") || _scan.Is(before, "let") || _scan.Is(before, "var"))))
            {
                return !JsReading.EndsOperand(_scan, before);
            }

            if (around < 0 || !(_scan.Is(before, "(") || _scan.Is(before, ",") || _scan.Is(before, "...") || _scan.Is(before, ":") || _scan.Is(before, "[")))
            {
                return false;
            }

            if (_patterns!.Contains(around))
            {
                return true;
            }

            // ({ size }) => and function f({ size }) take one apart; f({ size }) gives one.
            return !_scan.Is(before, ":") && _scan.Is(around, "(") && _scan.Next(_scan.CloseOf(around)) is var past
                && (_scan.Is(past, "=>") || _scan.Is(past, "{") || (typescript && _scan.Is(past, ":") && !ScanCalls.IsConditionalColon(_scan, past)));
        }

        /// <summary>The bracket open around the token at <paramref name="at"/>, found once for each token of the text; -1 where none is.</summary>
        private int Enclosing(int at) => (_around ??= Around())[at];

        private int[]? _around;

        /// <summary>The brackets that open a pattern (<see cref="OpensPattern"/>), told once those around each token are.</summary>
        private HashSet<int>? _patterns;

        private int[] Around()
        {
            var around = new int[_scan.Count];
            var open = new Stack<int>();
            _patterns = [];

            for (var at = 0; at < _scan.Count; at++)
            {
                Work.Step();

                while (open.TryPeek(out var top) && _scan.Match(top) is var close && (close < 0 || close <= at))
                {
                    open.Pop();
                }

                around[at] = open.TryPeek(out var held) ? held : -1;

                if (_scan.Opens(at) && _scan.Match(at) > at)
                {
                    if (OpensPattern(at, around[at]))
                    {
                        _patterns.Add(at);
                    }

                    open.Push(at);
                }
            }

            return around;
        }

        private bool IsTemplate(int at) => at >= 0 && at < _scan.Count && _scan[at].Kind == ScanTokenKind.Text && _scan.Source[_scan[at].Start] == '`';
    }
}
