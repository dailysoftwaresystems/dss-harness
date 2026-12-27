using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>One declaration of what a file shows others (<see cref="TypeScriptDeclarations"/>).</summary>
/// <param name="Name">The name it is declared by at the file's top; <c>default</c> where it has none.</param>
/// <param name="Text">All of it, as the compiler writes it.</param>
/// <param name="Words">Each name it holds that is no member of what stands before it: the types it is made of, the members it declares.</param>
/// <param name="Modules">Each name of another module it holds by <c>import('./cart').Cart</c>, with the module; the name empty where it is the module whole.</param>
/// <param name="Unnamed">Whether, and how, it holds a type with no name, whose members the text gives and not where they are from.</param>
internal sealed record TypeScriptDeclared(string Name, string Text, IReadOnlySet<string> Words, IReadOnlySet<(string Module, string Name)> Modules, TypeScriptUnnamed Unnamed);

/// <summary>Whether a declaration holds a type with no name (<see cref="TypeScriptDeclared.Unnamed"/>).</summary>
internal enum TypeScriptUnnamed
{
    /// <summary>None the compiler wrote: it holds none, or is a type or an interface, which stands in the file as it does here.</summary>
    None,

    /// <summary>A value's whole type is one, with none in it: the literal the value is given, where that is written there.</summary>
    Value,

    /// <summary>Any other: a function's result, a member's type.</summary>
    Any,
}

/// <summary>
/// What a file shows the files that import it, read off the declarations the compiler writes of it (its <c>.d.ts</c>, inferred types
/// worked out): each declaration at its top by its name, what each name it exports is, and what each it takes of another module is there.
/// A name is told by where the grammar has it and by nothing else; whatever else a text holds, nothing of it is told.
/// </summary>
internal sealed class TypeScriptDeclarations
{
    /// <summary>What a module that gives one value whole exports it as (<c>export = cart</c>).</summary>
    public const string Whole = "=";

    /// <summary>The words that stand before what a statement declares.</summary>
    private static readonly HashSet<string> Before = new(StringComparer.Ordinal) { "export", "declare", "default", "abstract" };

    private readonly InterpolatedText _text;
    private readonly ScannedText _scan;
    private readonly List<TypeScriptDeclared> _rows = [];
    private readonly Dictionary<string, (string Module, string Name)> _taken = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string? Module, string Name)> _exports = new(StringComparer.Ordinal);
    private readonly List<string> _stars = [];

    private TypeScriptDeclarations(InterpolatedText text) => (_text, _scan) = (text, text.Scan);

    /// <summary>Each declaration at the file's top, one of several parts once a part, in the text's order.</summary>
    public IReadOnlyList<TypeScriptDeclared> Rows => _rows;

    /// <summary>Each name the file takes of another module, by what it calls it: the module, as it is written, and the name there; empty where it is the module whole.</summary>
    public IReadOnlyDictionary<string, (string Module, string Name)> Taken => _taken;

    /// <summary>Each name the file exports, with what it is: a name of the file's own, or of the module told; empty where it is that module whole.</summary>
    public IReadOnlyDictionary<string, (string? Module, string Name)> Exports => _exports;

    /// <summary>Each module all of whose names the file gives on (<c>export * from</c>).</summary>
    public IReadOnlyList<string> Stars => _stars;

    /// <summary>
    /// What the import clauses of <paramref name="text"/>, a file's own code, and its lists given on take of other modules: each name by what the file calls it - none of one it gives on alone -, with the
    /// module as it is written, where its string begins, and the name there, empty where it is the module whole. A step each token at the file's top.
    /// </summary>
    /// <param name="text">A file, scanned.</param>
    public static IReadOnlyList<(string? As, string Module, long At, string Name)> ClausesOf(InterpolatedText text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var clauses = new List<(string?, string, long, string)>();
        var scan = text.Scan;

        for (var at = 0; at < scan.Count; at = scan.Opens(at) ? scan.Past(at) : at + 1)
        {
            Work.Step();
            var listed = scan.Is(at, "export") && (scan.Is(at + 1, "{") || (scan.Is(at + 1, "type") && scan.Is(at + 2, "{")));

            if (scan.Is(at - 1, ".") || !(listed || (scan.Is(at, "import") && !scan.Is(at + 1, "(") && !scan.Is(at + 1, "."))))
            {
                continue;
            }

            var read = new TypeScriptDeclarations(text);

            // The module is the first string at the statement's own level: a list's names stand in its braces.
            var module = at + 1;

            while (module < scan.Count && !scan.IsString(scan[module]) && !scan.EndsStatement(module) && !(listed && scan.Is(module, "}") && !scan.Is(module + 1, "from")))
            {
                Work.Step();
                module = scan.Opens(module) && !scan.Is(module - 1, "require") ? scan.CloseOf(module) : module + 1;
                module = scan.Is(module, "}") && scan.Is(module + 1, "from") ? module + 1 : module;
            }

            if (module >= scan.Count || !scan.IsString(scan[module]) || !(listed ? read.Export(at, at + 1, module + 1) == true : read.Import(at, module + 1)))
            {
                continue;
            }

            clauses.AddRange(read._taken.Select(taken => ((string?)taken.Key, taken.Value.Module, scan[module].Start, taken.Value.Name)));
            clauses.AddRange(read._exports.Values.Where(given => given.Module is not null).Select(given => ((string?)null, given.Module!, scan[module].Start, given.Name)));
            at = module;
        }

        return clauses;
    }

    /// <summary>What <paramref name="text"/> shows: linear in it. Null where it holds a statement no compiler writes of a module, so that what it shows is not told.</summary>
    /// <param name="text">The declarations the compiler writes of one file.</param>
    public static TypeScriptDeclarations? Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var read = new TypeScriptDeclarations(JsLexer.Scan(CodeText.Of(text), markup: false));
        return read.Read() ? read : null;
    }

    /// <summary>Each module it names, as it is written.</summary>
    public IEnumerable<string> Modules => _taken.Values.Select(taken => taken.Module).Concat(_exports.Values.Select(given => given.Module).OfType<string>()).Concat(_stars).Concat(_rows.SelectMany(row => row.Modules.Select(module => module.Module))).Distinct(StringComparer.Ordinal);

    /// <summary>Reads each statement: one begins at a line's first character, as the compiler writes each, with all it holds set in from there.</summary>
    private bool Read()
    {
        for (var at = 0; at < _scan.Count;)
        {
            var end = at + 1;

            for (var cursor = at; cursor < _scan.Count; cursor = _scan.Opens(cursor) ? _scan.Past(cursor) : cursor + 1)
            {
                Work.Step();

                if (cursor > at && Begins(cursor))
                {
                    break;
                }

                end = _scan.Opens(cursor) ? _scan.Past(cursor) : cursor + 1;
            }

            if (!Statement(at, end))
            {
                return false;
            }

            at = end;
        }

        return true;
    }

    private bool Begins(int at) => _scan[at].Start is var start && (start == 0 || _scan.Source[start - 1] == '\n');

    private bool Statement(int at, int end)
    {
        if (_scan.Is(at, ";"))
        {
            return true;
        }

        if (_scan.Is(at, "import"))
        {
            return Import(at, end);
        }

        if (_scan.Is(at, "export") && Export(at, at + 1, end) is { } said)
        {
            return said;
        }

        return Declares(at, end);
    }

    /// <summary><c>import cart, { size as of } from './cart'</c>, <c>import * as cart from './cart'</c>, <c>import cart = require('./cart')</c>, <c>import size = cart.size</c>.</summary>
    private bool Import(int at, int end)
    {
        var next = at + 1;

        if (next < end && _scan.IsString(_scan[next]))
        {
            return true;
        }

        if (_scan.Is(next, "type") && !_scan.Is(next + 1, "from") && !_scan.Is(next + 1, ",") && !_scan.Is(next + 1, "="))
        {
            next++;
        }

        if (_scan.Is(next + 1, "="))
        {
            var name = _scan.Text(next);

            if (_scan.Is(next + 2, "require") && _scan.Is(next + 3, "(") && Written(next + 4) is { } required)
            {
                _taken[name] = (required, string.Empty);
            }
            else
            {
                Row(name, at, end);
            }

            return true;
        }

        var names = new List<(string Name, string As)>();

        for (; next < end && !_scan.Is(next, "from"); next++)
        {
            Work.Step();

            if (_scan.Is(next, "{"))
            {
                if (Listed(next) is not { } listed)
                {
                    return false;
                }

                names.AddRange(listed);
                next = _scan.CloseOf(next);
            }
            else if (_scan.Is(next, "*") && _scan.Is(next + 1, "as"))
            {
                names.Add((string.Empty, _scan.Text(next + 2)));
                next += 2;
            }
            else if (_scan.IsName(next))
            {
                names.Add(("default", _scan.Text(next)));
            }
            else if (!_scan.Is(next, ","))
            {
                return false;
            }
        }

        if (Written(next + 1) is not { } module)
        {
            return false;
        }

        foreach (var (name, held) in names)
        {
            _taken[held] = (module, name);
        }

        return true;
    }

    /// <summary>An export that declares nothing; null where the statement declares what it exports.</summary>
    private bool? Export(int first, int at, int end)
    {
        if (_scan.Is(at, "type") && (_scan.Is(at + 1, "{") || _scan.Is(at + 1, "*")))
        {
            at++;
        }

        if (_scan.Is(at, "*"))
        {
            var given = _scan.Is(at + 1, "as");

            if (Written(at + (given ? 4 : 2)) is not { } module)
            {
                return false;
            }

            if (given)
            {
                _exports[NameAt(at + 2)] = (module, string.Empty);
            }
            else
            {
                _stars.Add(module);
            }

            return true;
        }

        if (_scan.Is(at, "{"))
        {
            var from = _scan.CloseOf(at) + 1;
            var module = from < end && _scan.Is(from, "from") ? Written(from + 1) : null;

            if (Listed(at) is not { } listed || (module is null && from < end && _scan.Is(from, "from")))
            {
                return false;
            }

            foreach (var (name, given) in listed)
            {
                _exports[given] = (module, name);
            }

            return true;
        }

        // What is given whole, or as the default, by a name: more of it than one name is a declaration of its own.
        if (_scan.Is(at, "=") || (_scan.Is(at, "default") && _scan.IsName(at + 1) && (at + 2 >= end || _scan.Is(at + 2, ";") || _scan.Is(at + 2, "."))))
        {
            var given = _scan.Is(at, "=") ? Whole : "default";
            Row($"export {given}", first, end);
            _exports[given] = (null, $"export {given}");
            return true;
        }

        return _scan.Is(at, "as") ? false : null;
    }

    private bool Declares(int first, int end)
    {
        var at = first;
        var (exported, unnamed) = (false, false);

        for (; at < end && Before.Contains(_scan.Text(at)); at++)
        {
            exported |= _scan.Is(at, "export");
            unnamed |= _scan.Is(at, "default");
        }

        if (at >= end)
        {
            return false;
        }

        var names = new List<string>();

        switch (_scan.Text(at))
        {
            case "const" when _scan.Is(at + 1, "enum"):
                names.Add(_scan.Text(at + 2));
                break;

            case "const" or "let" or "var":
                for (var cursor = at + 1; cursor < end; cursor = _scan.Opens(cursor) ? _scan.Past(cursor) : cursor + 1)
                {
                    Work.Step();

                    if (_scan.IsName(cursor) && (cursor == at + 1 || (_scan.Is(cursor - 1, ",") && (_scan.Is(cursor + 1, ":") || _scan.Is(cursor + 1, "=")))))
                    {
                        names.Add(_scan.Text(cursor));
                    }
                }

                break;

            case "function" or "class" or "interface" or "type" or "enum" or "namespace" or "module":
                names.Add(at + 1 < end && _scan.IsName(at + 1) && !_scan.Is(at + 1, "extends") && !_scan.Is(at + 1, "implements") ? _scan.Text(at + 1) : "default");

                // A module named by a string is another's.
                if (names[0] == "default" && !unnamed)
                {
                    return false;
                }

                break;
        }

        if (names.Count == 0)
        {
            return false;
        }

        foreach (var name in names)
        {
            Row(name, first, end);

            if (exported)
            {
                _exports[unnamed ? "default" : name] = (null, name);
            }
        }

        return true;
    }

    /// <summary>The names the list at <paramref name="open"/> holds, each with what it is called on the other side; null where one is none.</summary>
    private List<(string Name, string As)>? Listed(int open)
    {
        var names = new List<(string, string)>();
        var close = _scan.CloseOf(open);

        for (var start = open + 1; start < close; start++)
        {
            var end = start;

            for (; end < close && !_scan.Is(end, ","); end++)
            {
                Work.Step();
            }

            // A list may end with a comma.
            if (end == start)
            {
                continue;
            }

            // One of types alone says so before its name, which may itself be "type".
            var at = _scan.Is(start, "type") && end - start is (2 or 4) ? start + 1 : start;

            if (end - at is not (1 or 3) || (end - at == 3 && !_scan.Is(at + 1, "as")))
            {
                return null;
            }

            names.Add((NameAt(at), NameAt(end - 1)));
            start = end;
        }

        return names;
    }

    private string NameAt(int at) => Written(at) ?? _scan.Text(at);

    /// <summary>What the string at <paramref name="at"/> holds; null where none stands there.</summary>
    private string? Written(int at) => at < _scan.Count && _scan.IsString(_scan[at]) ? _scan.Value(at) : null;

    /// <summary>Whether the statement from <paramref name="first"/> holds a type with no name: each brace but the one a class's own members stand in.</summary>
    private TypeScriptUnnamed UnnamedIn(int first, int end)
    {
        var at = first;

        while (at < end && Before.Contains(_scan.Text(at)))
        {
            at++;
        }

        if (_scan.Is(at, "interface") || _scan.Is(at, "type") || _scan.Is(at, "enum") || _scan.Is(at + 1, "enum") || _scan.Is(at, "import"))
        {
            return TypeScriptUnnamed.None;
        }

        var (value, body) = (_scan.Is(at, "const") || _scan.Is(at, "let") || _scan.Is(at, "var"), _scan.Is(at, "class") || _scan.Is(at, "namespace") || _scan.Is(at, "module") ? 1 : 0);
        var (deep, deepest) = (0, 0);

        for (; at < end; at++)
        {
            Work.Step();
            deep += _scan.Is(at, "{") ? 1 : _scan.Is(at, "}") ? -1 : 0;
            deepest = Math.Max(deepest, deep);
        }

        // A class built on what an expression gives has that one's members, and says so by the braces of what it extends.
        return deepest <= body ? TypeScriptUnnamed.None : value && deepest == 1 ? TypeScriptUnnamed.Value : TypeScriptUnnamed.Any;
    }

    private void Row(string name, int first, int end)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var modules = new HashSet<(string, string)>();
        var from = _scan[first].Start;
        var last = _scan[end - 1];
        Names(_scan, first, end);
        _rows.Add(new TypeScriptDeclared(name, _scan.Source.Slice(from, last.Start + last.Length).ToString(), words, modules, UnnamedIn(first, end)));

        void Names(ScannedText scan, int start, int past)
        {
            for (var at = start; at < past; at++)
            {
                Work.Step();

                // A type a template writes: `size-${Size}`.
                foreach (var (hole, close) in scan[at].Kind == ScanTokenKind.Text ? _text.Interpolations.GetValueOrDefault(scan[at].Start) ?? [] : [])
                {
                    foreach (var token in JsLexer.Scan(_scan.Source, hole, close, _text.Lines, markup: false, _text.Closes).Scan.Tokens.Where(token => token.Kind == ScanTokenKind.Name))
                    {
                        words.Add(_scan.Source.Substring(token.Start, token.Length));
                    }
                }

                if (scan.Is(at, "import") && scan.Is(at + 1, "(") && scan.IsString(scan[at + 2]) && scan.Value(at + 2) is { } module)
                {
                    var close = scan.CloseOf(at + 1);
                    modules.Add((module, scan.Is(close + 1, ".") && scan.IsName(close + 2) ? scan.Text(close + 2) : string.Empty));
                    at = close;
                }
                else if (scan.IsString(scan[at]) && scan.Value(at) is { Length: > 0 } written)
                {
                    words.Add(written);
                }
                else if (scan[at].Kind == ScanTokenKind.Name && !scan.Is(at - 1, "."))
                {
                    words.Add(scan.Text(at));
                }
            }
        }
    }
}
