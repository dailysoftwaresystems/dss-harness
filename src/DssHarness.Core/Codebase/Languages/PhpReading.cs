using System.Globalization;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// One PHP file's reading over the structural scanner: its namespaces, its <c>use</c> declarations and the files it
/// includes; what stands in each namespace - each class, interface, trait, enum, function and constant, a <c>const</c>'s
/// or a <c>define</c>'s - and in each type - each method, constructor and its promoted properties, property, constant and
/// enum case - with its lines, signature and summary; and each call a body makes by its name, with what its
/// receiver is where a declaration says, each constant it reads and each <c>new</c> it makes.
/// </summary>
/// <remarks>
/// <para>
/// PHP names a declaration by its namespace, which the reader writes as the model does, a dot for PHP's <c>\</c>: the
/// namespace <c>App\Models</c> is the open scope <c>App.Models</c>, of no other - PHP looks in no namespace around another
/// - a type an open scope of its own in it. Every name a reference writes is written out to the name it stands for as PHP
/// resolves it, by the file's <c>use</c> declarations and its namespace: a class's in the namespace that declares it and
/// nowhere else; a function's and a constant's - the names PHP gives no class - the one a <c>use function</c> or a
/// <c>use const</c> names, else in its namespace and then the global one (<see cref="CodeQualifierKinds.Scope"/>), never
/// among the members of the class the code is written in, which PHP reaches through <c>$this-&gt;</c>, <c>self::</c>,
/// <c>static::</c> and <c>parent::</c> alone; a name in the global namespace, or after a leading <c>\</c>, the
/// repository's own top. No reference the reader writes is unqualified: none is looked for through the scopes its code is
/// in. A call reaches a function or a method alone, a read a constant, a case or a property alone, a <c>new</c> a class
/// alone (<see cref="FileExtract.KindsApart"/>), and every class name is found as the whole name it is written out to
/// (<see cref="FileExtract.WrittenWhole"/>). What a body declares - an anonymous class's bases, traits, members' types and
/// names, a class a function declares, an enum's cases - is read as declared: the types it names references of the code,
/// the names it declares no use, a property's hooks' names among them, what its hooks call and read the code's own - and in
/// the body of an anonymous class <c>$this</c>, <c>self</c> and <c>static</c> are the anonymous class's own, a type the
/// extract holds no node of. A
/// property is named by its variable, <c>$name</c>, as PHP writes it, so it is no method of its name; a constructor is
/// <c>__construct</c>. A <c>define</c> whose first argument is a text naming a name declares a constant of the namespace
/// that name writes - the current one does not apply to it.
/// </para>
/// <para>
/// PHP has no compiler that says what a call reaches, so a call is bound by PHP's own rules and the types its code declares, and by
/// nothing else (<see cref="FileExtract.ByDeclaration"/>): what a receiver is is a class the code writes, the type around it, a
/// variable as it stands there (<see cref="PhpVariables"/>), or what the call or the member before it is declared to give, linked to
/// that one's reference. One no declaration says is a value of nothing said, bound to nothing.
/// </para>
/// <para>
/// What it cannot bind is marked dynamic: a call of a method or a function the code names by a variable, of a value
/// it computes, a <c>new</c> or a static call of a class the code computes, a property it names by a variable,
/// <c>call_user_func</c> and <c>eval</c>, PHP's reflection and the functions that list or look for
/// declarations. What a text left open takes in is marked unread. A path the code makes is kept with the strings it is
/// made of, as <see cref="PhpPaths"/> says PHP makes one; an inclusion whose file the reader finds is an import, and no
/// string of it names a file again.
/// </para>
/// <para>
/// A class that extends PHPUnit's <c>TestCase</c>, by its whole name, is a test class; so is one that extends a class where the
/// linker finds that one among its bases (<see cref="ExtractNode.TestByType"/>), and the one PHPUnit runs of a file its suites take
/// by default, <c>...Test.php</c>, whose name ends with the file's. The public methods of either named <c>test...</c>, and its methods marked <c>#[Test]</c> or <c>@test</c>, are tests, and
/// a trait's are those of the test classes that use it; each has what its marks say (<see cref="PhpMarks"/>) - its title,
/// its groups, its data providers and the tests it depends on, each a call of the method named, or a reference of the class
/// whose every test it depends on. In a file under <c>tests/</c> or <c>test/</c>, each of Pest's <c>test</c>, <c>it</c>,
/// <c>todo</c>, <c>arch</c> and <c>describe</c> calls is a node of its own, named by its description, the code of that, what
/// it is given and the calls chained on it its own - so a group's hooks are the group's code, and a file's the script's, and
/// a call in a description makes no test - and each <c>dataset</c> a fixture the tests given it name. What Pest loads before
/// a folder's tests is a fixture each of them is given.
/// What the file's top does outside its declarations is the calls of its <c>(script)</c> node.
/// </para>
/// <para>
/// PHP runs with its type, and not by a call of its name alone, a constructor, a destructor, every other method whose name
/// begins with <c>__</c>, and the methods of its own interfaces; PHPUnit, what stands around a class's tests; and Laravel,
/// a trait's method named for the trait (<see cref="ExtractNode.WithHolder"/>).
/// </para>
/// <para>
/// Nothing it reads nests it past its stack, however deep the text nests: a block's statements and a type's members are
/// walks on a stack of their own (<see cref="ScanStack"/>), and the code a body runs - a string's interpolations, the
/// arguments of an attribute, a test call's own - runs of code on another, each read in the order the text writes it.
/// </para>
/// </remarks>
internal sealed class PhpReading
{
    /// <summary>
    /// The kinds of the marks the reading makes, each the sign of a limit of PHP's help (<see cref="CodeGraphLimit.Signs"/>): a call or
    /// a property of what the code names by a variable or computes, an inclusion the reader cannot follow to a file of the tree, a
    /// declaration looked for while the code runs, and text left open.
    /// </summary>
    internal const string
        VariableCall = "variable-call",
        UnfollowedInclude = "unfollowed-include",
        Reflection = "reflection",
        Unclosed = "unclosed";

    /// <summary>The name of the node of what a file's top does outside its declarations.</summary>
    private const string Script = "(script)";

    /// <summary>
    /// How PHP compares the names it declares: a namespace's, a class's - an interface's, a trait's, an enum's - a function's, a
    /// method's and a constructor's without regard to the case of the letters A to Z alone, as PHP lowers a name it looks up
    /// (<see cref="NameCase.OfAsciiLetters"/>); a constant's, an enum case's, a property's and a test's as they are written.
    /// </summary>
    internal static NameCase NameCase { get; } = NameCase.OfAsciiLetters(
        static (kind, subKind, _) => kind is CodeNodeKinds.Namespace or CodeNodeKinds.Type || (kind == CodeNodeKinds.Member && subKind is "function" or "method" or "constructor"));

    /// <summary>
    /// The words a parenthesis follows that call nothing: PHP's statements - a loop's <c>break</c> and <c>continue</c> among them, whose
    /// number of loops may stand in parentheses, <c>break (2);</c> - and the constructs that read like calls.
    /// </summary>
    private static readonly HashSet<string> NoCalls = new(StringComparer.OrdinalIgnoreCase)
    {
        "if", "elseif", "else", "while", "do", "for", "foreach", "switch", "match", "case", "default", "catch", "try", "finally", "break", "continue",
        "array", "list", "isset", "unset", "empty", "exit", "die", "echo", "print", "return", "fn", "function", "include",
        "include_once", "require", "require_once", "declare", "new", "clone", "use", "and", "or", "xor", "instanceof",
        "insteadof", "global", "static", "yield", "throw", "as", "goto", "const", "abstract", "final", "class", "interface",
        "trait", "enum", "namespace", "extends", "implements", "public", "protected", "private", "readonly", "var", "eval",
        "self", "parent", "__halt_compiler",
    };

    /// <summary>The types PHP declares, which no class of the repository is: no type a reference names.</summary>
    private static readonly HashSet<string> Builtins = new(StringComparer.OrdinalIgnoreCase)
    {
        "int", "float", "string", "bool", "array", "callable", "iterable", "object", "mixed", "void", "never", "null", "false", "true",
        "self", "static", "parent",
    };

    /// <summary>The words that name no value before a parenthesis that may follow theirs: a condition's, a construct's, a closure's.</summary>
    private static readonly HashSet<string> Headed = new(StringComparer.OrdinalIgnoreCase)
    {
        "if", "elseif", "while", "for", "foreach", "switch", "catch", "match", "declare", "array", "list", "isset", "unset", "empty", "exit",
        "die", "function", "fn", "use", "eval", "new",
    };

    /// <summary>The types a cast names: <c>(int)</c> and the rest, whose parentheses are no value called.</summary>
    private static readonly HashSet<string> Casts = new(StringComparer.OrdinalIgnoreCase)
    {
        "int", "integer", "bool", "boolean", "float", "double", "real", "string", "binary", "array", "object", "unset",
    };

    /// <summary>
    /// The words no use is of: those no call is, the types the language declares, a cast's, an alternative syntax's ends
    /// (<c>endif</c>, <c>endforeach</c> and the rest) and the magic constants, which the language holds.
    /// </summary>
    private static readonly HashSet<string> NoUses = new(
        [
            .. NoCalls, .. Builtins, .. Casts, "endif", "endforeach", "endfor", "endwhile", "endswitch", "enddeclare",
            "__CLASS__", "__DIR__", "__FILE__", "__FUNCTION__", "__LINE__", "__METHOD__", "__NAMESPACE__", "__TRAIT__", "__PROPERTY__",
        ],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>The words that may stand before a class's declaration.</summary>
    private static readonly HashSet<string> TypeModifiers = new(StringComparer.OrdinalIgnoreCase) { "abstract", "final", "readonly" };

    /// <summary>The words that may stand before a member's declaration, or a promoted parameter's.</summary>
    private static readonly HashSet<string> MemberModifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        "public", "protected", "private", "static", "abstract", "final", "readonly", "var",
    };

    /// <summary>The visibilities a constructor's parameter is promoted to a property by.</summary>
    private static readonly HashSet<string> Visibilities = new(StringComparer.OrdinalIgnoreCase) { "public", "protected", "private", "readonly" };

    /// <summary>Whether the token at <paramref name="at"/> of <paramref name="scan"/> is a word a parameter's type may follow: what promotes it to a property.</summary>
    internal static bool IsModifier(ScannedText scan, int at) => Visibilities.Contains(scan.Text(at));

    /// <summary>Pest's calls that declare a test or a group of them.</summary>
    private static readonly HashSet<string> TestCalls = new(StringComparer.Ordinal) { "test", "it", "todo", "arch", "describe" };

    /// <summary>The files Pest loads from its folder of tests before any of them: what their top does is given to every test below it.</summary>
    private static readonly HashSet<string> PestFiles = new(StringComparer.Ordinal) { "Pest.php", "Helpers.php", "Expectations.php" };

    /// <summary>The methods PHPUnit runs around a class's tests, or around all of them, by their names.</summary>
    private static readonly HashSet<string> AroundTests = new(StringComparer.OrdinalIgnoreCase)
    {
        "setUp", "tearDown", "setUpBeforeClass", "tearDownAfterClass", "assertPreConditions", "assertPostConditions",
    };

    /// <summary>The methods PHP calls itself of a value of a class that implements one of its own interfaces: where it is counted, looped over, read as an array, or written as JSON.</summary>
    private static readonly HashSet<string> CalledByPhp = new(StringComparer.OrdinalIgnoreCase)
    {
        "count", "getIterator", "current", "key", "next", "rewind", "valid", "hasChildren", "getChildren", "accept",
        "offsetExists", "offsetGet", "offsetSet", "offsetUnset", "jsonSerialize", "serialize", "unserialize",
    };

    /// <summary>The functions that list what is declared, whatever they are given.</summary>
    private static readonly HashSet<string> Listing = new(StringComparer.OrdinalIgnoreCase)
    {
        "get_declared_classes", "get_declared_interfaces", "get_declared_traits", "get_defined_functions", "get_defined_constants", "get_class_methods", "get_class_vars",
    };

    /// <summary>The functions that look for a declaration by its name, with the place of that name among their arguments.</summary>
    private static readonly Dictionary<string, int> Finding = new(StringComparer.OrdinalIgnoreCase)
    {
        ["class_exists"] = 0, ["interface_exists"] = 0, ["trait_exists"] = 0, ["enum_exists"] = 0, ["function_exists"] = 0, ["constant"] = 0, ["defined"] = 0,
        ["method_exists"] = 1, ["property_exists"] = 1,
    };

    /// <summary>The words that include a file.</summary>
    private static readonly HashSet<string> Includes = new(StringComparer.OrdinalIgnoreCase) { "require", "require_once", "include", "include_once" };

    /// <summary>How PHP writes its calls: a comma may end the arguments, with none after it.</summary>
    private static readonly ScanCallRules PhpCalls = new(NoCalls, null, TrailingComma: true);

    /// <summary>How PHP writes a member's call, whose name after its receiver's arrow or colons no keyword is: <c>$x-&gt;list(...)</c>.</summary>
    private static readonly ScanCallRules PhpMemberCalls = PhpCalls with { Keywords = new HashSet<string>(StringComparer.Ordinal) };

    private readonly InterpolatedText _text;
    private readonly ScannedText _scan;
    private readonly string _prefix;
    private readonly string _path;
    private readonly bool _testFile;
    private readonly ScanExtract _extract = new();

    /// <summary>The walks of the file's statements, members and hooks.</summary>
    private readonly ScanStack _walks = new();

    /// <summary>
    /// The reference each function's, method's and member's name was made, by its text and its token: what a member of what it gives
    /// is linked to (<see cref="ExtractQualifier.Link"/>).
    /// </summary>
    private readonly Dictionary<(ScannedText Scan, int At), int> _made = [];

    /// <summary>A value of a type no code says: what a member of it is, nothing binds.</summary>
    private static readonly ExtractQualifier Untold = new(CodeQualifierKinds.Value);

    /// <summary>What each variable of the file's code is, where the code says.</summary>
    private readonly PhpVariables _variables;

    /// <summary>The types the file declares, by their whole names.</summary>
    private readonly HashSet<QualifiedName> _types = [];

    /// <summary>The names <c>class_alias</c> gives, each with the class it names and where.</summary>
    private readonly List<(QualifiedName Alias, QualifiedName Type, int At, ScannedCall Call)> _aliases = [];

    /// <summary>The class each class of the file extends.</summary>
    private readonly Dictionary<QualifiedName, QualifiedName> _extended = [];

    /// <summary>The traits the file declares, in which <c>self</c> and a <c>new self</c> are of whichever class uses them.</summary>
    private readonly HashSet<QualifiedName> _traits = [];

    /// <summary>What each type under way uses of its traits, and declares (<see cref="Adapted"/>).</summary>
    private readonly Dictionary<QualifiedName, TypeMembers> _members = [];

    /// <summary>The type the code being read is written in, as <see cref="Calls"/> was given it: what <c>self</c> names in it.</summary>
    private QualifiedName? _owner;

    /// <summary>
    /// The brace that opens the body of an anonymous class, by its text and token (<see cref="Instantiated"/>): the body is
    /// read as a run of its own, whose type is the anonymous class (<see cref="AnonymousClass"/>).
    /// </summary>
    private readonly HashSet<(ScannedText Scan, int Open)> _classBodies = [];

    /// <summary>
    /// The type the code of an anonymous class's body is written in, as <c>$this</c>, <c>self</c>, <c>static</c> and <c>parent</c> name
    /// it there: the anonymous class, which the extract holds no node of - so a member of it is qualified
    /// <see cref="CodeQualifierKinds.Anonymous"/> and found nowhere (<see cref="Own(QualifiedName?)"/>), and <c>new self</c> makes no node
    /// (<see cref="Made"/>). Known by being the very name.
    /// </summary>
    private static readonly QualifiedName AnonymousClass = QualifiedName.Of("class");

    /// <summary>
    /// The classes, and the namespaces, the file's <c>use</c> declarations name, by the name each is reached by - compared by PHP's
    /// one rule of such names (<see cref="NameCase"/>), alike whatever the case of the letters A to Z alone.
    /// </summary>
    private readonly Dictionary<string, QualifiedName> _classes = new(NameCase.Comparer);

    /// <summary>
    /// The functions the file's <c>use function</c> declarations name, by the name each is reached by - compared by PHP's one rule
    /// of such names (<see cref="NameCase"/>), alike whatever the case of the letters A to Z alone.
    /// </summary>
    private readonly Dictionary<string, QualifiedName> _functions = new(NameCase.Comparer);

    /// <summary>
    /// The constants the file's <c>use const</c> declarations name, by the name each is reached by - matched by its case, as PHP
    /// matches a constant's.
    /// </summary>
    private readonly Dictionary<string, QualifiedName> _constants = new(StringComparer.Ordinal);

    /// <summary>The paths the file includes, each imported once - and once more where one is a text alone and another begins at the file's directory, which look for it otherwise.</summary>
    private readonly HashSet<(string Path, bool Anchored)> _included = [];

    /// <summary>The paths the file's code makes.</summary>
    private readonly ScanPaths _paths;

    /// <summary>Each group of Pest's tests, by its key.</summary>
    private readonly Dictionary<QualifiedName, TitledGroup> _groups = [];

    /// <summary>Where the call of each of Pest's tests and groups the file's own text writes stands, by its node's key.</summary>
    private readonly Dictionary<QualifiedName, int> _calledAt = [];

    /// <summary>
    /// For each token of the file's own text, where the innermost closure it stands in that the file keeps rather than calls
    /// where it writes it begins (<see cref="KeptClosures"/>); -1 where it stands in none. Made the first time a test is met.
    /// </summary>
    private int[]? _keptAround;

    /// <summary>Each of Pest's tests by the name it prints, the first of each.</summary>
    private readonly Dictionary<string, QualifiedName> _printed = new(StringComparer.Ordinal);

    /// <summary>The tests each of Pest's tests depends on, by the names they print, told once every test of the file is read.</summary>
    private readonly List<(QualifiedName From, string Name, int Line)> _depends = [];

    /// <summary>The scope what Pest loads before the tests of the file's directory is declared in, where the file is one of those it loads; <see langword="null"/> where not.</summary>
    private readonly QualifiedName? _loaded;

    /// <summary>The namespace the file's code is in, as the model names it; <see langword="null"/> in the global one.</summary>
    private QualifiedName? _namespace;

    /// <summary>The key of the node the file's top code is the calls of, once made.</summary>
    private QualifiedName? _scriptKey;

    /// <summary>Reads <paramref name="text"/>, the file <paramref name="path"/>.</summary>
    /// <param name="language">The implementation's name, which prefixes every id.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="text">Its text.</param>
    public PhpReading(string language, string path, CodeText text)
    {
        _text = PhpLexer.Scan(text);
        _extract.Steps = (registered, own) => ScanSteps.OfBraces(_text!, (start, end) => PhpLexer.Scan(_scan!.Source, start, end, _text!.Lines, _text!.Closes), _scan!.StatementEnd, registered, own, keys: true, keeping: "+");
        _scan = _text.Scan;
        _variables = new PhpVariables(_text, (from, to) => ValueOf(_scan, from, to, null, _owner), (from, to) => TypeIn(from, to, _owner) is { } type ? new ExtractQualifier(CodeQualifierKinds.Type, type) { OfValue = true } : null, CalledOn);
        _prefix = $"{language}:";
        _path = path;
        _testFile = path.StartsWith("tests/", StringComparison.Ordinal) || path.Contains("/tests/", StringComparison.Ordinal)
            || path.StartsWith("test/", StringComparison.Ordinal) || path.Contains("/test/", StringComparison.Ordinal);

        // A name a use gives a class, written as one, is what a new makes, though PHP has a function of that name: new Glob($x).
        _paths = new ScanPaths(_extract, path, PhpPaths.Of(
            path,
            written => char.IsUpper(written[0]) && _classes.ContainsKey(written) ? null : WholeName(written, _functions)?.Whole() ?? written,
            ClassName));

        _loaded = LoadedFrom(path) is { } directory ? QualifiedName.Of(directory).Under("(pest)") : null;
    }

    /// <summary>
    /// The folder of tests Pest loads the file <paramref name="path"/> from before any test below it, by Pest's own list
    /// (<c>BootFiles</c>): <c>Pest.php</c>, <c>Helpers.php</c> and <c>Expectations.php</c> in it, and every file of its folders
    /// <c>Helpers</c> and <c>Expectations</c>; <see langword="null"/> where it loads it from none.
    /// </summary>
    private static string? LoadedFrom(string path)
    {
        var directory = CodeGraphIds.DirectoryOf(path);

        if (PestFiles.Contains(CodeGraphIds.FileName(path)) && CodeGraphIds.FileName(directory) is "tests" or "test")
        {
            return directory;
        }

        for (var at = path.IndexOf('/', StringComparison.Ordinal); at >= 0; at = path.IndexOf('/', at + 1))
        {
            if (CodeGraphIds.FileName(path[..at]) is "tests" or "test" && (path.AsSpan(at + 1).StartsWith("Helpers/", StringComparison.Ordinal) || path.AsSpan(at + 1).StartsWith("Expectations/", StringComparison.Ordinal)))
            {
                return path[..at];
            }
        }

        return null;
    }

    /// <summary>The file's extract, which says of PHP that it keeps its names' kinds apart and writes its class names whole.</summary>
    public FileExtract Read()
    {
        _walks.Walk(0, _scan.Count, at => Statement(at, _scan.Count, ScanFrame.Top));

        foreach (var (from, name, line) in _depends)
        {
            if (_printed.TryGetValue(name, out var depended))
            {
                _extract.Reference(from, CodeEdgeKinds.References, name, line, qualifier: new ExtractQualifier(CodeQualifierKinds.Own, depended));
            }
        }

        // class_alias, of a name no type the file writes has: the stub beside one says its type itself.
        foreach (var (alias, named, at, call) in _aliases.Where(alias => !_types.Contains(alias.Alias)))
        {
            var whole = alias.Whole();
            var scope = whole.LastIndexOf('.') is var dot and > 0 ? QualifiedName.Of(whole[..dot]) : null;
            var (line, end) = (_scan[at].Line, _scan[_scan.LastOf(call.Close)].EndLine);
            var key = _extract.Add(new ExtractNode(Id(alias), CodeNodeKinds.Type, Simple(whole), alias, line, end, _scan.Signature(at, call.Close + 1)) { SubKind = "class", Scope = scope, Parent = NamespaceOf(scope, line, end) });

            _extract.Scope(alias, open: true, parent: scope);
            Mention(key, CodeEdgeKinds.Inherits, named, line);
        }

        UnclosedMarks.Add(_extract, _scan, Unclosed);
        _extract.Generated = ScanComments.Generated(_scan);

        // PHP keeps its functions, its constants and its classes apart, and every class name a reference or a type writes is
        // written out whole by the file's use declarations and its namespace: said here, by the reader alone, of the extract it built.
        return _extract.Build() with
        {
            KindsApart = true,
            WrittenWhole = true,
            ByDeclaration = true,
            Changes = _variables.Changes is { Count: > 0 } changes ? changes : null,
            Unless = _variables.Unless is { Count: > 0 } unless ? unless : null,
            Globals = _variables.Globals is { Count: > 0 } globals ? [.. globals] : null,
        };
    }

    // ---- Statements ----

    /// <summary>The statement at <paramref name="at"/>, at the file's top, in a namespace or in a block of either, read in <paramref name="frame"/>; answers where the next begins.</summary>
    private int Statement(int at, int end, ScanFrame frame)
    {
        if (_scan.EndsStatement(at))
        {
            return at + 1;
        }

        // A namespace is declared at the file's top alone: one nested in another, or in a block, is none.
        if (IsWord(_scan, at, "namespace") && (_scan.IsName(_scan.Next(at)) || _scan.Is(_scan.Next(at), "{")) && frame.Depth == 0)
        {
            return Namespace(at, end);
        }

        if (IsWord(_scan, at, "use") && _scan.IsName(_scan.Next(at)))
        {
            Use(at, end);
            return _scan.StatementEnd(at, end);
        }

        if (IsWord(_scan, at, "declare") && _scan.Is(_scan.Next(at), "("))
        {
            return Directive(at, end, frame);
        }

        var start = at;
        var marks = new List<string>();
        at = Attributes(_scan, at, end, marks);

        var word = at;
        var modifiers = new List<string>();

        while (_scan.IsName(word) && TypeModifiers.Contains(_scan.Text(word)))
        {
            modifiers.Add(_scan.Text(word).ToLowerInvariant());
            word = _scan.Next(word);
        }

        foreach (var kind in (string[])["class", "interface", "trait", "enum"])
        {
            if (IsWord(_scan, word, kind) && _scan.IsName(_scan.Next(word)))
            {
                return Type(start, at, _scan.Next(word), end, frame, kind, modifiers, marks);
            }
        }

        if (IsWord(_scan, at, "function") && FunctionName(at) is var nameAt and >= 0)
        {
            return Callable(start, at, nameAt, end, frame, marks, [], "function", holder: null);
        }

        if (IsWord(_scan, at, "const") && marks.Count == 0)
        {
            return Constants(start, at, _scan.Next(at), end, frame, []);
        }

        if (IsWord(_scan, at, "if") && _scan.Is(_scan.Next(at), "("))
        {
            return Conditional(at, end, frame);
        }

        return Code(start, end);
    }

    /// <summary>
    /// A namespace's declaration at <paramref name="at"/>: one in braces over them, the global one's among them; one ended
    /// by its <c>;</c> over what follows to the next namespace's or the file's end - the namespace node over its lines, its
    /// open scope, and each statement read in it, the <c>use</c> declarations of another namespace forgotten.
    /// </summary>
    private int Namespace(int at, int end)
    {
        // What the code before it gave its variables is read by the names it had.
        _variables.Reach(at);

        var next = _scan.Next(at);
        var name = _scan.IsName(next) ? Dotted(_scan.Text(next).TrimStart('\\')) : null;
        var open = name is null ? next : _scan.Next(next);
        var braced = _scan.Is(open, "{");
        int from, to, past;

        if (braced)
        {
            (to, past) = _scan.Bounds(open, end);
            from = open + 1;
        }
        else
        {
            from = _scan.StatementEnd(at, end);
            to = past = NextNamespace(from, end);
        }

        _namespace = name is null ? null : QualifiedName.Of(name);
        _classes.Clear();
        _functions.Clear();
        _constants.Clear();
        var frame = ScanFrame.Top.Deeper();

        if (name is not null)
        {
            var last = Math.Clamp(braced ? to : _scan.LastOf(to), at, Math.Max(_scan.Count - 1, 0));
            var key = _extract.Part(new ExtractNode(Id(name), CodeNodeKinds.Namespace, Simple(name), name, _scan[at].Line, _scan[last].EndLine, _scan.Signature(at, Math.Min(open, to)))
            {
                SubKind = "namespace",
                Summary = ScanComments.Summary(_scan, at),
            });

            _extract.Scope(name, open: true, parent: null);
            frame = ScanFrame.Top.Inside(name, name, key, null);
        }

        _walks.Walk(from, to, index => Statement(index, to, frame));
        return past;
    }

    /// <summary>Where the next namespace ended by its <c>;</c> begins, from <paramref name="at"/>: a <c>namespace</c> at the file's top, outside every group; the end where none does.</summary>
    private int NextNamespace(int at, int end)
    {
        for (var index = at; index < end && index < _scan.Count; index++)
        {
            if (_scan.Opens(index))
            {
                index = Math.Min(_scan.Past(index), end) - 1;
            }
            else if (IsWord(_scan, index, "namespace") && (_scan.IsName(_scan.Next(index)) || _scan.Is(_scan.Next(index), "{")))
            {
                return index;
            }
        }

        return end;
    }

    /// <summary>
    /// An <c>if</c> at the top or in a namespace, and its <c>elseif</c>s and <c>else</c>: what its conditions call the
    /// script's, and each block read as statements, so a function or a class declared in one - as one is where it is not
    /// yet - is declared. Its branches are found first, then read in turn as a walk of their own - each condition's calls,
    /// then its block's statements, a walk on the stack - so whatever the blocks nest, each is read in the order the text
    /// writes it.
    /// </summary>
    private int Conditional(int at, int end, ScanFrame frame)
    {
        // Each piece in order: a condition's code, a block's statements, or a statement alone that ends it.
        var pieces = new List<(int From, int To, bool Block)>();
        int past;

        while (true)
        {
            var open = _scan.Next(at);

            if (_scan.Is(open, "("))
            {
                var close = Math.Min(_scan.Bounds(open, end).Inner, end);
                pieces.Add((open + 1, close, Block: false));
                at = close;
                open = _scan.Next(close);
            }

            if (!_scan.Is(open, "{"))
            {
                // A statement alone, or a block the alternative syntax writes: code of the script's, past its condition.
                var start = Math.Min(at + 1, end);
                past = _scan.StatementEnd(start, end);
                pieces.Add((start, past, Block: false));
                break;
            }

            var (inner, after) = _scan.Bounds(open, end);
            pieces.Add((open + 1, inner, Block: true));

            if (IsWord(_scan, after, "elseif") || IsWord(_scan, after, "else"))
            {
                at = IsWord(_scan, after, "else") && IsWord(_scan, _scan.Next(after), "if") ? _scan.Next(after) : after;
                continue;
            }

            past = after;
            break;
        }

        var inside = frame.Deeper();

        _walks.Walk(0, pieces.Count, piece =>
        {
            var (from, to, block) = pieces[piece];

            if (block)
            {
                _walks.Walk(from, to, index => Statement(index, to, inside));
            }
            else
            {
                Calls(_text, from, to, null, null);
            }

            return piece + 1;
        });

        return past;
    }

    /// <summary>
    /// A <c>declare(...)</c> at <paramref name="at"/>, which declares nothing: the statements it may be written with - in
    /// braces, or after a colon, up to an <c>enddeclare</c> - read as those around it are.
    /// </summary>
    private int Directive(int at, int end, ScanFrame frame)
    {
        var block = _scan.Next(_scan.CloseOf(_scan.Next(at)));

        if (block < end && _scan.Is(block, ":"))
        {
            return block + 1;
        }

        if (block >= end || !_scan.Is(block, "{"))
        {
            return _scan.StatementEnd(at, end);
        }

        var (inner, past) = _scan.Bounds(block, end);
        var inside = frame.Deeper();

        _walks.Walk(block + 1, inner, index => Statement(index, inner, inside));
        return past;
    }

    /// <summary>Code at the top from <paramref name="start"/> to its statement's end: what it calls, the calls of the file's <c>(script)</c> node.</summary>
    private int Code(int start, int end)
    {
        var stop = _scan.StatementEnd(start, end);
        Calls(_text, start, stop, null, null);
        return stop;
    }

    /// <summary>The index of the name a <c>function</c> at <paramref name="at"/> declares - past a reference's <c>&amp;</c> - where its parameters follow; -1 where it declares none, a closure.</summary>
    private int FunctionName(int at)
    {
        var name = _scan.Next(at);

        if (_scan.Is(name, "&"))
        {
            name = _scan.Next(name);
        }

        return _scan.IsName(name) && _scan.Is(_scan.Next(name), "(") && _scan.Text(name)[0] != '$' ? name : -1;
    }

    // ---- Use and include ----

    /// <summary>
    /// A <c>use</c> declaration at <paramref name="at"/>: each class or namespace it names an import of it by the name it is
    /// reached by, which the file's references are written out from; each function's and constant's an import of its
    /// namespace showing that name - a group's (<c>use A\{B, C as D}</c>) each.
    /// </summary>
    private void Use(int at, int end)
    {
        var stop = _scan.StatementEnd(at, end);
        var boundary = Ending(stop);
        var line = _scan[at].Line;
        var first = _scan.Next(at);
        var kind = IsWord(_scan, first, "function") ? "function" : IsWord(_scan, first, "const") ? "const" : "class";
        var from = kind == "class" ? first : _scan.Next(first);

        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, from, boundary, null))
        {
            if (!_scan.IsName(pieceStart))
            {
                continue;
            }

            var written = _scan.Text(pieceStart).TrimStart('\\');
            var next = _scan.Next(pieceStart);

            // A group: the prefix, its separator, and each name in its braces.
            if (_scan.Is(next, "\\") && _scan.Is(_scan.Next(next), "{"))
            {
                var open = _scan.Next(next);
                var close = Math.Min(_scan.Bounds(open, pieceEnd).Inner, pieceEnd);

                foreach (var (itemStart, itemEnd) in ScanCalls.Split(_scan, open + 1, close, null))
                {
                    var item = itemStart;
                    var itemKind = kind;

                    if (IsWord(_scan, item, "function") || IsWord(_scan, item, "const"))
                    {
                        itemKind = _scan.Text(item).ToLowerInvariant();
                        item = _scan.Next(item);
                    }

                    if (_scan.IsName(item) && item < itemEnd)
                    {
                        Used(itemKind, $"{written}\\{_scan.Text(item)}", Alias(item, itemEnd), line);
                    }
                }

                continue;
            }

            Used(kind, written, Alias(pieceStart, pieceEnd), line);
        }
    }

    /// <summary>The name a <c>use</c>'s item at <paramref name="at"/> gives: the one after its <c>as</c>; <see langword="null"/> where it gives none, its own last part.</summary>
    private string? Alias(int at, int end)
        => _scan.Next(at) is var next && next < end && IsWord(_scan, next, "as") && _scan.IsName(_scan.Next(next)) && _scan.Next(next) < end ? _scan.Text(_scan.Next(next)) : null;

    /// <summary>One name a <c>use</c> declares, <paramref name="written"/> as PHP writes it: imported, and the name it is reached by written out to it - a function's and a constant's written out from the name it is reached by (<see cref="_functions"/>, <see cref="_constants"/>).</summary>
    private void Used(string kind, string written, string? alias, int line)
    {
        var name = Dotted(written);
        var reached = alias ?? Simple(name);

        if (kind == "class")
        {
            _classes[reached] = name;
            _extract.Import(new ExtractImport(CodeImportForms.Scope, name, line) { Prefix = reached });
            return;
        }

        if (kind is "function" or "const")
        {
            (kind == "function" ? _functions : _constants)[reached] = QualifiedName.Of(name);
        }

        if (name.LastIndexOf('.') is var dot and > 0)
        {
            _extract.Import(new ExtractImport(CodeImportForms.Scope, name[..dot], line) { Show = [name[(dot + 1)..]] });
        }
    }

    /// <summary>
    /// The file an inclusion at <paramref name="at"/> names, where the code writes its path: a text, or <c>__DIR__</c> - or
    /// <c>dirname(__FILE__)</c>, <c>dirname(__DIR__)</c>, <c>dirname(__DIR__, n)</c> - joined to one - an import of it, by a
    /// path from the file's directory, and where a text alone names none there, by the end of its path, as PHP looks along
    /// its include_path and where it runs; one the code computes marked dynamic, and read as code, the path it makes with
    /// it. Answers where the inclusion ends.
    /// </summary>
    private int Included(ScannedText scan, int at, int to)
    {
        var line = scan[at].Line;
        var path = IncludedPath(scan, scan.Next(at), to, _path.Count(character => character == '/'), out var past, out var anchored, out var above);

        if (above is { } levels)
        {
            _extract.Dynamic(line, $"an inclusion of a file outside the tree: dirname climbs {levels} directories, above the tree's root", UnfollowedInclude);

            while (!EndsInclusion(scan, past, to))
            {
                past = scan.Opens(past) ? Math.Min(scan.Past(past), to) : past + 1;
            }

            return past;
        }

        if (path is null)
        {
            // What computes it is read as the code it is: what it loads may declare anything.
            _extract.Dynamic(line, "an inclusion of a file whose path the code computes", UnfollowedInclude);
            return scan.Next(at);
        }

        if (path.Length > 0 && _included.Add((path, anchored)))
        {
            // An absolute path is the machine's, read where the tree stands: PHP looks along no include_path for it (the manual's
            // include: "the include_path will be ignored altogether").
            if (!anchored && CodeGraphTreeRoot.IsAbsolute(path))
            {
                _extract.Import(new ExtractImport(CodeImportForms.Machine, CodeGraphIds.Slashed(path), line));
            }
            else
            {
                _extract.Import(new ExtractImport(CodeImportForms.Relative, path, line));

                if (!anchored)
                {
                    _extract.Import(new ExtractImport(CodeImportForms.Ending, path, line) { Fallback = true });
                }
            }
        }

        return past;
    }

    /// <summary>
    /// The path the code from <paramref name="at"/> on names from the file's directory, where it writes it and nothing more
    /// before the inclusion ends - <c>dirname(__DIR__, n)</c> climbing any n - or the machine's, as written, where a text alone
    /// is absolute (<see cref="CodeGraphTreeRoot.IsAbsolute"/>); empty where it is no file's;
    /// <see langword="null"/> where the code computes it, or where it climbs past the tree's root, with
    /// <paramref name="above"/> the levels it climbs. It reads no further than what it names, so inclusions one in another
    /// cost what each writes.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">Where the path's code begins.</param>
    /// <param name="to">Where the code it stands in ends.</param>
    /// <param name="depth">How many directories deep the file is: the most a path from its directory climbs in the tree.</param>
    /// <param name="past">Where the inclusion ends, where the code writes its path; where that climbs past the tree's root, past what says so.</param>
    /// <param name="anchored">Whether the path begins at the file's directory, and not wherever PHP looks.</param>
    /// <param name="above">How many directories the path climbs, where that is past the tree's root; none where it is not.</param>
    private static string? IncludedPath(ScannedText scan, int at, int to, int depth, out int past, out bool anchored, out string? above)
    {
        anchored = false;
        above = null;

        // include('x.php'): its parentheses, where they hold the whole of it.
        var held = scan.Is(at, "(") && scan.Match(at) is var match && match > at && match < to && EndsInclusion(scan, scan.Next(match), to) ? match : -1;

        at = past = held >= 0 ? scan.Next(at) : at;

        // __DIR__ . 'x', dirname(__FILE__) . 'x', dirname(__DIR__) . 'x', dirname(__DIR__, n) . 'x': the file's directory, or one n
        // above it, joined to a text.
        var climbs = -1;

        if (scan.Is(at, "__DIR__") && scan.Is(scan.Next(at), "."))
        {
            climbs = 0;
            at = scan.Next(scan.Next(at));
        }
        else if ((IsWord(scan, at, "dirname") || IsWord(scan, at, "\\dirname")) && scan.Next(at) is var open && scan.Is(open, "(") && scan.Match(open) is var close && close > open && close < to)
        {
            var of = scan.Next(open);
            var comma = scan.Next(of);

            // The levels as written, any number of them: one past the file's depth leaves the tree, however many past it.
            var levels = scan.Is(comma, ",") && scan.Next(scan.Next(comma)) == close ? scan.Text(scan.Next(comma)) : null;

            if (comma == close)
            {
                climbs = scan.Is(of, "__FILE__") ? 0 : scan.Is(of, "__DIR__") ? 1 : -1;
            }
            else if (scan.Is(of, "__DIR__") && levels is { Length: > 0 } && levels.All(char.IsAsciiDigit) && levels.TrimStart('0').Length > 0)
            {
                var digits = levels.TrimStart('0');
                climbs = digits.Length > 9 ? int.MaxValue : int.Parse(digits, CultureInfo.InvariantCulture);
            }

            at = scan.Next(scan.Next(close));

            if (climbs < 0 || !scan.Is(scan.Next(close), ".") || EndsInclusion(scan, at, to))
            {
                return null;
            }

            if (climbs > depth)
            {
                past = scan.Next(held >= 0 ? held : close);
                above = climbs == int.MaxValue ? levels!.TrimStart('0') : climbs.ToString(CultureInfo.InvariantCulture);
                return null;
            }
        }

        past = held >= 0 ? scan.Next(held) : scan.Next(at);

        if (at >= to || (held >= 0 ? scan.Next(at) != held : !EndsInclusion(scan, past, to)) || WrittenStrings.Of(scan, at, at + 1) is not { } written)
        {
            return null;
        }

        anchored = climbs >= 0;

        var named = anchored ? written.TrimStart('/', '\\') : written;

        // A text alone that is absolute is the machine's path, which PHP reads whatever its include_path; one from a disk's own
        // directory (C:x) no tree says.
        return string.IsNullOrWhiteSpace(named) || named.Contains("://", StringComparison.Ordinal) || (!anchored && CodeGraphTreeRoot.IsRooted(named) && !CodeGraphTreeRoot.IsAbsolute(named)) ? string.Empty
            : anchored ? string.Concat(Enumerable.Repeat("../", climbs)) + named
            : named;
    }

    /// <summary>
    /// Whether an inclusion ends before the token at <paramref name="at"/>: at its statement's end, at what parts or closes
    /// the expression it is in, or where that code ends, at <paramref name="to"/>.
    /// </summary>
    private static bool EndsInclusion(ScannedText scan, int at, int to)
        => at >= to || at >= scan.Count || scan.EndsStatement(at) || scan.Is(at, ",") || scan.Is(at, ")") || scan.Is(at, "]") || scan.Is(at, "}");

    // ---- Attributes ----

    /// <summary>Past the attributes at <paramref name="at"/> of <paramref name="scan"/> - <c>#[A]</c>, <c>#[A(...), B]</c> - each named among <paramref name="marks"/> as <c>#[A]</c>.</summary>
    private static int Attributes(ScannedText scan, int at, int end, List<string>? marks)
    {
        var (attributes, past) = AttributesOf(scan, at, end);

        marks?.AddRange(attributes.Where(attribute => attribute.Name >= 0).Select(attribute => $"#[{Simple(Dotted(scan.Text(attribute.Name).TrimStart('\\')))}]"));
        return past;
    }

    /// <summary>
    /// Each attribute of the lists written at <paramref name="at"/> of <paramref name="scan"/> one after another -
    /// <c>#[A]</c>, <c>#[A(...), B]</c> - in order, and where the text goes on past them: the one reading of where an
    /// attribute is written.
    /// </summary>
    private static (List<PhpAttribute> Attributes, int Past) AttributesOf(ScannedText scan, int at, int end)
    {
        var attributes = new List<PhpAttribute>();

        while (at < end && scan.Is(at, "#") && scan.Is(scan.Next(at), "[") && scan[scan.Next(at)].Start == scan[at].End)
        {
            var open = scan.Next(at);
            var (inner, past) = scan.Bounds(open, end);

            foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(scan, open + 1, inner, null))
            {
                var opened = ScanCalls.TopLevel(scan, pieceStart, pieceEnd, "(", null);
                var (from, to) = opened < pieceEnd ? (opened + 1, scan.Bounds(opened, pieceEnd).Inner) : (pieceEnd, pieceEnd);

                attributes.Add(new PhpAttribute(scan.IsName(pieceStart) ? pieceStart : -1, from, to));
            }

            at = past;
        }

        return (attributes, at);
    }

    /// <summary>
    /// What the arguments of the attributes from <paramref name="at"/> to <paramref name="end"/> read and hold -
    /// <c>#[Route('/users')]</c> - as code of the node of <paramref name="key"/> they mark, the script's where none is
    /// given; answers past them.
    /// </summary>
    private int AttributeArguments(InterpolatedText text, int at, int end, QualifiedName? key, QualifiedName? owner)
    {
        var (attributes, past) = AttributesOf(text.Scan, at, end);

        foreach (var attribute in attributes)
        {
            Calls(text, attribute.From, attribute.To, key, owner);
        }

        return past;
    }

    /// <summary>
    /// What the value a declaration's <c>=</c> gives from <paramref name="start"/> to <paramref name="end"/> reads and
    /// holds - a constant's, a property's, an enum case's, a parameter's default - as code of the node of
    /// <paramref name="key"/>; none where no <c>=</c> stands at its top.
    /// </summary>
    private void Valued(int start, int end, QualifiedName key, QualifiedName? owner)
    {
        if (ScanCalls.TopLevel(_scan, start, end, "=", null) is var assign && assign < end)
        {
            Calls(_text, assign + 1, end, key, owner);
        }
    }

    // ---- Types ----

    /// <summary>Which methods of a type, of those named or marked as PHPUnit's tests, are tests.</summary>
    private enum Testing
    {
        /// <summary>None: it is no class, or one that extends none, which no test class is.</summary>
        None,

        /// <summary>A trait's: each is a test of every test class that uses the trait.</summary>
        Mixed,

        /// <summary>Those of a class that extends one: it is a test class where the linker finds one among its bases.</summary>
        ByType,

        /// <summary>A test class's.</summary>
        Case,
    }

    /// <summary>What a type says of its methods.</summary>
    /// <param name="SubKind">Its kind within its kind.</param>
    /// <param name="Name">Its own name.</param>
    /// <param name="Testing">Which of its methods are tests.</param>
    /// <param name="Built">Whether it extends or implements anything.</param>
    /// <param name="Tags">The groups of tests it is in.</param>
    private sealed record Holder(string SubKind, string Name, Testing Testing, bool Built, CarriedTags Tags);

    /// <summary>
    /// A class, an interface, a trait or an enum named at <paramref name="nameAt"/>: a type node over its head and body, an
    /// open scope of its own, its clauses' edges, and its members read in its scope. PHPUnit runs no test of an abstract
    /// class, an interface or a trait itself.
    /// </summary>
    private int Type(int start, int head, int nameAt, int end, ScanFrame frame, string subKind, List<string> modifiers, List<string> marks)
    {
        var name = _scan.Text(nameAt);

        if (name[0] == '$' || name.Contains('\\', StringComparison.Ordinal))
        {
            return _scan.Next(nameAt);
        }

        var open = BodyOpen(_scan.Next(nameAt), end);

        if (open < 0)
        {
            return _scan.StatementEnd(head, end);
        }

        var (inner, close) = _scan.Bounds(open, end);
        var qualified = frame.Qualify(name);
        var said = MarksOf(start, head);
        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Type, name, qualified, _scan[start].Line, _scan[Math.Min(inner, _scan.Count - 1)].EndLine, _scan.Signature(head, open))
        {
            SubKind = subKind,
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = _scan[open].Line,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = [.. modifiers, .. marks],
            RunsNone = subKind is "interface" or "trait" || modifiers.Contains("abstract", StringComparer.Ordinal),
        });

        _extract.Scope(qualified, open: true, parent: frame.Scope);

        _types.Add(qualified);

        if (subKind == "trait")
        {
            _traits.Add(qualified);
        }

        var (extends, implements, testCase) = Clauses(key, _scan.Next(nameAt), open, qualified);
        var testing = subKind == "trait" ? Testing.Mixed
            : subKind != "class" || !extends ? Testing.None
            : testCase || IsRunByName(name) ? Testing.Case
            : Testing.ByType;

        if (testing is Testing.Case or Testing.ByType)
        {
            _extract.Change(key, node => node with { Test = testing == Testing.Case, TestBase = testing == Testing.Case, TestByType = testing == Testing.ByType });
        }

        var inside = frame.Inside(qualified, qualified, key, name);

        AttributeArguments(_text, start, head, key, inside.Prefix);

        if (subKind == "enum")
        {
            OwnMethods(inside, start, isBacked: Enumerable.Range(nameAt, open - nameAt).Any(at => _scan.Is(at, ":")));
        }

        Members(open, inner, inside, new Holder(subKind, name, testing, extends || implements, CarriedTags.None.With(said.Tags)));
        return close;
    }

    /// <summary>
    /// The methods PHP itself gives the enum of <paramref name="frame"/>, which no code writes and code calls: <c>cases()</c>, which answers its cases in the order they are written in, and of a
    /// backed one <c>from()</c> and <c>tryFrom()</c>, which find one by its value. Each names every case (<see cref="Case"/>), so what calls one is reached by a change of any, and by one put in or
    /// taken out; and what names a case alone is not.
    /// </summary>
    private void OwnMethods(ScanFrame frame, int start, bool isBacked)
    {
        foreach (var (name, takes, signature) in isBacked ? Backed : [Listed])
        {
            var qualified = frame.Qualify(name);
            var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[start].Line, _scan[start].Line, signature)
            {
                SubKind = "method",
                Scope = frame.Scope,
                Parent = frame.Parent,
                Modifiers = ["public", CodeModifiers.Static],
                Written = [],
                MinArity = takes,
                MaxArity = takes,
            });

            if (name == Listed.Name)
            {
                _extract.Ordered(key, CodeOrder.Listed);
            }

            (_listing.TryGetValue(frame.Parent!, out var held) ? held : _listing[frame.Parent!] = []).Add(key);
        }
    }

    private static readonly (string Name, int Takes, string Signature) Listed = ("cases", 0, "public static function cases(): array");

    private static readonly (string Name, int Takes, string Signature)[] Backed =
        [Listed, ("from", 1, "public static function from(int|string $value): static"), ("tryFrom", 1, "public static function tryFrom(int|string $value): ?static")];

    /// <summary>The methods PHP gives each enum (<see cref="OwnMethods"/>), by the enum's key.</summary>
    private readonly Dictionary<QualifiedName, List<QualifiedName>> _listing = [];

    /// <summary>The class every test class of PHPUnit's is built on, as the model names it.</summary>
    private const string PhpUnitCase = "PHPUnit.Framework.TestCase";

    /// <summary>
    /// Whether the class <paramref name="name"/> is the one PHPUnit runs of its file, by PHPUnit's own rule of the files a directory
    /// of tests holds: the file's name ends with <c>Test.php</c>, and the class's name with the file's up to its first dot.
    /// </summary>
    private bool IsRunByName(string name)
        => CodeGraphIds.FileName(_path) is var file && file.EndsWith("Test.php", StringComparison.Ordinal) && name.EndsWith(file[..file.IndexOf('.', StringComparison.Ordinal)], StringComparison.OrdinalIgnoreCase);

    /// <summary>The marks of the declaration at <paramref name="start"/>, whose attributes end at <paramref name="head"/>.</summary>
    private PhpMarks MarksOf(int start, int head) => new(_scan, start, head, AttributesOf(_scan, start, head).Attributes, ClassName, IsSaid);

    /// <summary>
    /// A type's clauses from <paramref name="at"/> to <paramref name="end"/>: a class's <c>extends</c> an <c>inherits</c>
    /// edge, an interface's an <c>inherits</c> edge each, <c>implements</c> an <c>implements</c> edge each; answers
    /// whether it extends anything, whether it implements anything, and whether what it extends is PHPUnit's test case.
    /// </summary>
    private (bool Extends, bool Implements, bool TestCase) Clauses(QualifiedName key, int at, int end, QualifiedName type)
    {
        string? kind = null;
        var (extends, implements, test) = (false, false, false);

        for (; at < end; at = _scan.Next(at))
        {
            if (IsWord(_scan, at, "extends"))
            {
                kind = CodeEdgeKinds.Inherits;
            }
            else if (IsWord(_scan, at, "implements"))
            {
                kind = CodeEdgeKinds.Implements;
            }
            else if (_scan.Is(at, ":"))
            {
                // An enum's backing type.
                kind = null;
            }
            else if (kind is not null && _scan.IsName(at) && ClassName(_scan.Text(at)) is { } named)
            {
                Mention(key, kind, named, _scan[at].Line);
                extends |= kind == CodeEdgeKinds.Inherits;
                implements |= kind == CodeEdgeKinds.Implements;
                test |= kind == CodeEdgeKinds.Inherits && NameCase.Comparer.Equals(named.Whole(), PhpUnitCase);

                if (kind == CodeEdgeKinds.Inherits)
                {
                    _extended.TryAdd(type, named);
                }
            }
        }

        return (extends, implements, test);
    }

    /// <summary>The index of the <c>{</c> that opens a type's body from <paramref name="at"/>, past its clauses; -1 where a <c>;</c> or a closer comes first.</summary>
    private int BodyOpen(int at, int end)
    {
        for (; at < end && at < _scan.Count; at++)
        {
            if (_scan.Is(at, "{"))
            {
                return at;
            }

            if (_scan.EndsStatement(at) || _scan.Is(at, "}") || _scan.Is(at, "(") || _scan.Is(at, "["))
            {
                return -1;
            }
        }

        return -1;
    }

    // ---- Members ----

    /// <summary>The members of the body <paramref name="open"/> opens, read in <paramref name="frame"/>, the type's own, whose type says <paramref name="holder"/>.</summary>
    private void Members(int open, int inner, ScanFrame frame, Holder holder)
    {
        _members[frame.Prefix!] = new TypeMembers();
        _walks.Walk(open + 1, inner, next => Member(next, inner, frame, holder), end: () => Adapted(frame, holder));
    }

    /// <summary>What a type under way holds, told once its last member is read.</summary>
    private sealed class TypeMembers
    {
        /// <summary>The methods it declares, by their names as PHP compares them.</summary>
        public HashSet<string> Declared { get; } = new(NameCase.Comparer);

        /// <summary>Each method it declares that may be one its bases or its traits declare too.</summary>
        public List<(QualifiedName Key, string Name, int Line)> Overriding { get; } = [];

        /// <summary>Whether it uses a trait.</summary>
        public bool Mixes { get; set; }

        /// <summary>Each method its use of its traits gives it by a rule of its own: by the name it is reached by, the trait it is of - none where the rule names none - its name there, and where the rule is written.</summary>
        public List<(string Name, QualifiedName? Trait, string Method, int From, int To)> Rules { get; } = [];
    }

    /// <summary>
    /// Once every member of the type of <paramref name="frame"/> is read: each method it declares asked for among its bases and its
    /// traits, since PHP overrides by the name alone; and each its rules for its traits give it - <c>A::m insteadof B</c>, whose
    /// <c>m</c> is A's and never B's, <c>B::m as n</c> - a method of its own, that calls the trait's: what calls it runs that one.
    /// None where the type declares a method of that name, which is the one PHP takes.
    /// </summary>
    private void Adapted(ScanFrame frame, Holder holder)
    {
        if (!_members.Remove(frame.Prefix!, out var members))
        {
            return;
        }

        foreach (var (name, trait, method, from, to) in members.Rules)
        {
            if (!members.Declared.Add(name))
            {
                continue;
            }

            var qualified = frame.Qualify(name);
            var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[from].Line, _scan[_scan.LastOf(to)].EndLine, _scan.Signature(from, to))
            {
                SubKind = "method",
                Scope = frame.Scope,
                Parent = frame.Parent,
                MinArity = 0,

                // Another name of the trait's method, whose parameters another file may hold: it may take any by reference.
                ByReferenceFrom = name == method ? null : 0,
            });

            _extract.Reference(key, CodeEdgeKinds.Calls, method, _scan[from].Line, qualifier: trait is null ? new ExtractQualifier(CodeQualifierKinds.Base) : new ExtractQualifier(CodeQualifierKinds.Type, trait));
            members.Overriding.Add((key, name, _scan[from].Line));
        }

        foreach (var (key, name, line) in holder.Built || members.Mixes ? members.Overriding : [])
        {
            _extract.Reference(key, CodeEdgeKinds.Overrides, name, line, qualifier: new ExtractQualifier(CodeQualifierKinds.Base), probe: true);
        }
    }

    /// <summary>A member at <paramref name="at"/>: a trait's use, an enum's case, constants, a method, or properties; answers where the next begins.</summary>
    private int Member(int at, int end, ScanFrame frame, Holder holder)
    {
        if (_scan.EndsStatement(at))
        {
            return at + 1;
        }

        if (IsWord(_scan, at, "use") && _scan.IsName(_scan.Next(at)))
        {
            return Traits(at, end, frame);
        }

        var start = at;
        var marks = new List<string>();
        at = Attributes(_scan, at, end, marks);

        if (IsWord(_scan, at, "case") && _scan.IsName(_scan.Next(at)))
        {
            return Case(start, at, end, frame, marks);
        }

        var head = at;
        var modifiers = new List<string>();

        while (Modifier(_scan, at, MemberModifiers, modifiers) is var past and >= 0)
        {
            at = past;
        }

        if (IsWord(_scan, at, "const"))
        {
            return Constants(start, head, _scan.Next(at), end, frame, [.. modifiers, .. marks]);
        }

        if (IsWord(_scan, at, "function") && FunctionName(at) is var nameAt and >= 0)
        {
            if (holder.SubKind == "interface" && !modifiers.Contains("abstract", StringComparer.Ordinal))
            {
                modifiers.Add("abstract");
            }

            return Callable(start, head, nameAt, end, frame, marks, modifiers, _scan.Text(nameAt).Equals("__construct", StringComparison.OrdinalIgnoreCase) ? "constructor" : "method", holder);
        }

        return modifiers.Count > 0 || _scan.IsName(at) ? Properties(start, head, at, end, frame, modifiers, marks) : _scan.StatementEnd(head, end);
    }

    /// <summary>
    /// Past the modifier at <paramref name="at"/> of <paramref name="scan"/>, one of <paramref name="allowed"/>, added to
    /// <paramref name="modifiers"/> - a visibility of setting PHP 8.4 writes beside a property's (<c>private(set)</c>) one with its
    /// <c>(set)</c>; -1 where none is there. The one reader of a member's modifiers, of a type's members and of a property a body
    /// declares alike.
    /// </summary>
    private static int Modifier(ScannedText scan, int at, HashSet<string> allowed, List<string> modifiers)
    {
        if (!scan.IsName(at) || !allowed.Contains(scan.Text(at)))
        {
            return -1;
        }

        var word = scan.Text(at).ToLowerInvariant();
        var next = scan.Next(at);

        if (!scan.Is(next, "("))
        {
            modifiers.Add(word);
            return next;
        }

        var set = scan.Next(next);

        if (word is "public" or "protected" or "private" && IsWord(scan, set, "set") && scan.Is(scan.Next(set), ")"))
        {
            modifiers.Add($"{word}(set)");
            return scan.Next(scan.Next(set));
        }

        return -1;
    }

    /// <summary>
    /// A trait's use in a type at <paramref name="at"/>: a <c>mixesIn</c> edge to each trait it names; and in its block, the rules
    /// that say whose a method is, or give it one more name (<see cref="TypeMembers.Rules"/>) - one that says a visibility alone none.
    /// </summary>
    private int Traits(int at, int end, ScanFrame frame)
    {
        var stop = TopLevelOf(at, end);
        var members = _members[frame.Prefix!];

        members.Mixes = true;

        for (var index = _scan.Next(at); index < stop; index = _scan.Next(index))
        {
            if (_scan.IsName(index) && ClassName(_scan.Text(index)) is { } trait)
            {
                Mention(frame.Parent!, CodeEdgeKinds.MixesIn, trait, _scan[index].Line);
            }
        }

        if (stop >= end || !_scan.Is(stop, "{"))
        {
            return _scan.StatementEnd(at, end);
        }

        var (inner, past) = _scan.Bounds(stop, end);

        for (var rule = stop + 1; rule < inner;)
        {
            var next = _scan.StatementEnd(rule, inner);
            var to = Ending(next);
            var named = _scan.Next(rule);
            var trait = _scan.Is(named, "::") ? ClassName(_scan.Text(rule)) : null;
            var method = trait is null ? rule : _scan.Next(named);
            var word = _scan.Next(method);

            if (method < to && _scan.IsName(method))
            {
                if (IsWord(_scan, word, "insteadof"))
                {
                    members.Rules.Add((_scan.Text(method), trait, _scan.Text(method), rule, to));
                }
                else if (IsWord(_scan, word, "as") && _scan.LastOf(to) is var alias && alias > word && _scan.IsName(alias) && !MemberModifiers.Contains(_scan.Text(alias)))
                {
                    members.Rules.Add((_scan.Text(alias), trait, _scan.Text(method), rule, to));
                }
            }

            rule = Math.Max(next, rule + 1);
        }

        return past;
    }

    /// <summary>Where a trait's use from <paramref name="at"/> ends its names: at its <c>;</c>, or at the brace of its adaptations.</summary>
    private int TopLevelOf(int at, int end)
    {
        for (var index = at; index < end && index < _scan.Count; index++)
        {
            if (_scan.Is(index, ";") || _scan.Is(index, "{") || _scan.Is(index, "}"))
            {
                return index;
            }
        }

        return end;
    }

    /// <summary>An enum's case at <paramref name="at"/>: a value of the enum's type, named as PHP writes it.</summary>
    private int Case(int start, int at, int end, ScanFrame frame, List<string> marks)
    {
        var stop = _scan.StatementEnd(at, end);
        var nameAt = _scan.Next(at);
        var name = _scan.Text(nameAt);
        var qualified = frame.Qualify(name);

        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[start].Line, _scan[_scan.LastOf(stop)].EndLine, _scan.Signature(at, Ending(stop)))
        {
            SubKind = "case",
            Scope = frame.Scope,
            Parent = frame.Parent,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = marks,
            ValueType = frame.Prefix?.Whole(),
        });

        var listings = frame.Parent is { } holder ? _listing.GetValueOrDefault(holder) ?? [] : [];

        // cases(), the first of them, answers them in the order they are written in, which no name says.
        foreach (var listing in listings.Take(1))
        {
            _extract.Ordered(listing, CodeOrder.Listed, key);
        }

        foreach (var listing in listings)
        {
            _extract.Reference(listing, CodeEdgeKinds.Uses, name, _scan[start].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.Type, frame.Prefix!));
        }

        // A backed case's value, and what its attributes say.
        AttributeArguments(_text, start, at, key, frame.Prefix);
        Valued(_scan.Next(nameAt), Ending(stop), key, frame.Prefix);
        return stop;
    }

    /// <summary>
    /// Marks each case the enum named at <paramref name="nameAt"/> declares at the top of its body - <c>case Hearts</c>,
    /// <c>case Spades = 's'</c> - a name the code declares (<see cref="CodeRun.Declared"/>): an enum a body declares is no
    /// node, so its cases are read as the code around them. Each group of the body is passed over whole, so a switch's cases
    /// in a method of the enum are none of them.
    /// </summary>
    private static void EnumCases(CodeRun run, ScannedText scan, int nameAt, int to)
    {
        var open = scan.Next(nameAt);

        while (open < to && open < scan.Count && !scan.Is(open, "{") && !scan.EndsStatement(open))
        {
            open = scan.Next(open);
        }

        if (open >= to || !scan.Is(open, "{") || scan.Match(open) is not (var close and > 0))
        {
            return;
        }

        for (var index = open + 1; index < Math.Min(close, to); index++)
        {
            if (scan.Opens(index))
            {
                index = Math.Min(scan.Past(index), close) - 1;
            }
            else if (IsWord(scan, index, "case") && scan.IsName(scan.Next(index)) && !IsVariable(scan, scan.Next(index)))
            {
                (run.Declared ??= []).Add(scan.Next(index));
            }
        }
    }

    /// <summary>
    /// The constants from <paramref name="at"/>, past <c>const</c> - its type where it writes one - to their <c>;</c>: each a
    /// value of the scope they are in, a type's or a namespace's.
    /// </summary>
    private int Constants(int start, int head, int at, int end, ScanFrame frame, List<string> modifiers)
    {
        var stop = _scan.StatementEnd(at, end);

        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, at, Ending(stop), null))
        {
            var assign = ScanCalls.TopLevel(_scan, pieceStart, pieceEnd, "=", null);
            var nameAt = _scan.Previous(Math.Min(assign, pieceEnd));

            if (nameAt < pieceStart || !_scan.IsName(nameAt) || _scan.Text(nameAt)[0] == '$')
            {
                continue;
            }

            var name = _scan.Text(nameAt);
            var qualified = frame.Qualify(name);

            var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[pieceStart == at ? start : pieceStart].Line, _scan[_scan.LastOf(pieceEnd)].EndLine, _scan.Signature(pieceStart == at ? head : pieceStart, pieceEnd))
            {
                SubKind = "constant",
                Scope = frame.Scope,
                Parent = frame.Parent,
                Summary = pieceStart == at ? ScanComments.Summary(_scan, start) : null,
                Modifiers = [.. modifiers, CodeModifiers.Constant],
            });

            // Its value, and the declaration's attributes - its first constant's.
            var owner = frame.Owner is null ? null : frame.Prefix;

            if (pieceStart == at)
            {
                AttributeArguments(_text, start, head, key, owner);
            }

            Valued(nameAt, pieceEnd, key, owner);
        }

        return stop;
    }

    /// <summary>
    /// The properties from <paramref name="at"/>, past their modifiers - their type where they write one - to their
    /// <c>;</c>, or a hook's block: each named by its variable, its value's type the one it is declared with; what its
    /// hooks call the calls of the property they are written on.
    /// </summary>
    private int Properties(int start, int head, int at, int end, ScanFrame frame, List<string> modifiers, List<string> marks)
    {
        var (stop, hooks) = PropertyEnd(at, end);
        var through = hooks >= 0 ? hooks : Ending(stop);
        var typeStart = at;
        var first = true;
        QualifiedName? last = null;

        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, at, through, null))
        {
            var variable = _scan.Code(pieceStart, pieceEnd).FirstOrDefault(index => IsVariable(_scan, index), -1);

            if (variable < 0)
            {
                continue;
            }

            var type = first ? TypeKey(typeStart, variable, frame) : null;
            var name = _scan.Text(variable);
            var qualified = frame.Qualify(name);
            var hooked = hooks >= 0 && pieceEnd == through;
            var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[first ? start : pieceStart].Line, _scan[_scan.LastOf(hooked ? stop : pieceEnd)].EndLine, _scan.Signature(first ? head : pieceStart, pieceEnd))
            {
                SubKind = "property",
                Scope = frame.Scope,
                Parent = frame.Parent,
                Summary = first ? ScanComments.Summary(_scan, start) : null,
                Modifiers = [.. modifiers, .. marks],
                ValueType = type?.Whole(),
            });

            // Its value, and the declaration's attributes - its first property's.
            if (first)
            {
                TypeReferences(_scan, key, typeStart, variable);
                AttributeArguments(_text, start, head, key, frame.Prefix);
                first = false;
            }

            Valued(variable, pieceEnd, key, frame.Prefix);

            last = hooked ? key : null;
        }

        if (last is { } hookedKey)
        {
            Hooks(hooks, stop, frame, hookedKey);
        }

        return stop;
    }

    /// <summary>
    /// Where properties from <paramref name="at"/> end: past their <c>;</c>, or past the hooks' block PHP 8.4 writes after
    /// one, whose <c>{</c> it answers too; -1 where they have none.
    /// </summary>
    private (int Stop, int Hooks) PropertyEnd(int at, int end)
    {
        for (var index = at; index < end && index < _scan.Count; index++)
        {
            if (_scan.EndsStatement(index))
            {
                return (index + 1, -1);
            }

            if (_scan.Is(index, "}"))
            {
                return (index, -1);
            }

            if (_scan.Is(index, "{"))
            {
                return (_scan.Bounds(index, end).Past, index);
            }

            if (_scan.Is(index, "(") || _scan.Is(index, "["))
            {
                index = _scan.Bounds(index, end).Past - 1;
            }
        }

        return (end, -1);
    }

    /// <summary>
    /// The hooks in the block <paramref name="open"/> opens, before <paramref name="past"/> - <c>get =&gt; ...;</c>,
    /// <c>set(string $value) { ... }</c> - each one's arrow or body read as the calls of the property of
    /// <paramref name="key"/>.
    /// </summary>
    private void Hooks(int open, int past, ScanFrame frame, QualifiedName key)
    {
        var inner = _scan.Bounds(open, past).Inner;
        _walks.Walk(open + 1, inner, at => Hook(at, inner, frame, key));
    }

    /// <summary>
    /// Where the hook that begins at <paramref name="at"/> of <paramref name="scan"/>, within <paramref name="end"/>, names itself: past its
    /// attributes, its <c>final</c> and its <c>&amp;</c>. The one rule of where a hook begins, read alike for the hooks of a type's
    /// property (<see cref="Hook"/>) and of a property a body declares (<see cref="PropertyHooks"/>).
    /// </summary>
    private static int HookHead(ScannedText scan, int at, int end)
    {
        at = Attributes(scan, at, end, null);

        while (at < end && ((scan.IsName(at) && MemberModifiers.Contains(scan.Text(at))) || scan.Is(at, "&")))
        {
            at = scan.Next(at);
        }

        return at;
    }

    /// <summary>The hook at <paramref name="at"/>, from where it names itself (<see cref="HookHead"/>): what its arrow or its body calls; answers where the next begins.</summary>
    private int Hook(int at, int end, ScanFrame frame, QualifiedName key)
    {
        at = HookHead(_scan, at, end);

        var next = _scan.Next(at);

        if (_scan.IsName(at) && _scan.Is(next, "(") && _scan.Match(next) is var close and > 0 && close < end)
        {
            next = _scan.Next(close);
        }

        if (_scan.IsName(at) && _scan.Is(next, "=>"))
        {
            var stop = _scan.StatementEnd(next, end);
            Calls(_text, next + 1, Ending(stop), key, frame.Prefix);
            return stop;
        }

        if (_scan.IsName(at) && _scan.Is(next, "{"))
        {
            var (inner, past) = _scan.Bounds(next, end);
            Calls(_text, next + 1, inner, key, frame.Prefix);
            return past;
        }

        return _scan.StatementEnd(at, end);
    }

    /// <summary>Whether the token at <paramref name="at"/> is a word a property's declaration may begin with: a visibility, <c>var</c> or <c>readonly</c>.</summary>
    private static bool IsVisibility(ScannedText scan, int at)
        => IsWord(scan, at, "public") || IsWord(scan, at, "protected") || IsWord(scan, at, "private") || IsWord(scan, at, "var") || IsWord(scan, at, "readonly");

    /// <summary>
    /// Where the type of the property whose modifiers begin at <paramref name="at"/> begins, and its variable: past every modifier
    /// (<see cref="Modifier"/> - a visibility of setting's <c>(set)</c> one with it) a type's names, <c>?</c>, <c>|</c>, <c>&amp;</c> and
    /// a disjunctive one's parentheses, to the variable; (-1, -1) where no variable follows them, or a declaration of another kind
    /// does - a method's, a constant's. What a property a body declares in code is read by, where no member is read
    /// (<see cref="Member"/>, <see cref="Properties"/>); the modifiers it read are the declaration's own, and no code.
    /// </summary>
    private static (int TypeStart, int Variable) PropertyType(ScannedText scan, int at, int to)
    {
        var index = at;
        var modifiers = new List<string>();

        while (index < to && index < scan.Count && Modifier(scan, index, MemberModifiers, modifiers) is var past and >= 0)
        {
            index = past;
        }

        // A modifier whose parenthesis is no visibility of setting's - which Modifier refuses - begins no type: no property's head is there.
        if (scan.IsName(index) && MemberModifiers.Contains(scan.Text(index)) && scan.Is(scan.Next(index), "("))
        {
            return (-1, -1);
        }

        if (IsWord(scan, index, "function") || IsWord(scan, index, "fn") || IsWord(scan, index, "const") || IsWord(scan, index, "class") || IsWord(scan, index, "enum")
            || IsWord(scan, index, "interface") || IsWord(scan, index, "trait") || IsWord(scan, index, "case") || IsWord(scan, index, "use"))
        {
            return (-1, -1);
        }

        for (var start = index; index < to && index < scan.Count; index = scan.Next(index))
        {
            if (IsVariable(scan, index))
            {
                return (start, index);
            }

            if (!(scan.IsName(index) || scan.Is(index, "?") || scan.Is(index, "|") || scan.Is(index, "&") || scan.Is(index, "(") || scan.Is(index, ")")))
            {
                break;
            }
        }

        return (-1, -1);
    }

    /// <summary>
    /// Marks the names of the hooks the property whose variable is at <paramref name="variable"/> is given in the block that follows it
    /// before its statement ends - <c>get =&gt; ...;</c>, <c>set(string $value) { ... }</c>, a short <c>get;</c> - each a name the code
    /// declares (<see cref="CodeRun.Declared"/>), read where the hook begins (<see cref="HookHead"/>), as a type's own hooks are; what its
    /// hooks call and read is read on as the code of the run, a property a body declares in code being no node. Each hook is passed over
    /// as the statement it is, so nothing its arrow's expression or its body writes is taken for a hook's name.
    /// </summary>
    private static void PropertyHooks(CodeRun run, ScannedText scan, int variable, int to)
    {
        var at = scan.Next(variable);

        while (at < to && at < scan.Count && !scan.EndsStatement(at) && !scan.Is(at, "}") && !scan.Is(at, "{"))
        {
            at = scan.Opens(at) ? Math.Min(scan.Past(at), to) : scan.Next(at);
        }

        if (at >= to || !scan.Is(at, "{") || scan.Match(at) is not (var close and > 0))
        {
            return;
        }

        var declared = run.Declared ??= [];

        for (var statement = at + 1; statement < Math.Min(close, to);)
        {
            var name = HookHead(scan, statement, close);

            if (scan.IsName(name))
            {
                declared.Add(name);
            }

            var past = scan.StatementEnd(statement, close);

            if (past <= statement)
            {
                break;
            }

            statement = past;
        }
    }

    /// <summary>
    /// A function, a method or a constructor named at <paramref name="nameAt"/>: a member node over its head and body - a
    /// prototype where it has none - its promoted parameters a constructor's properties, what its signature names, the
    /// member it overrides where it is marked so, the methods its marks name where it is a test, and what its body calls.
    /// </summary>
    /// <param name="start">Where the declaration begins, its attributes with it.</param>
    /// <param name="head">Where its own head begins, past them.</param>
    /// <param name="nameAt">The index of its name.</param>
    /// <param name="end">Where what it stands in ends.</param>
    /// <param name="frame">What it is declared in.</param>
    /// <param name="marks">Its attributes, each as <c>#[A]</c>.</param>
    /// <param name="modifiers">Its modifiers.</param>
    /// <param name="subKind">Its kind within its kind.</param>
    /// <param name="holder">What the type it is a method of says of it; none of a function.</param>
    private int Callable(int start, int head, int nameAt, int end, ScanFrame frame, List<string> marks, List<string> modifiers, string subKind, Holder? holder)
    {
        var open = _scan.Next(nameAt);
        var close = _scan.Match(open);

        if (close < 0 || close >= end)
        {
            return _scan.StatementEnd(head, end);
        }

        var name = _scan.Text(nameAt);
        var parameters = ParametersOf(open, close, frame);
        var at = _scan.Next(close);
        var (returnStart, returnEnd) = (-1, -1);

        if (_scan.Is(at, ":"))
        {
            returnStart = _scan.Next(at);
            returnEnd = returnStart;

            while (returnEnd < end && !_scan.Is(returnEnd, "{") && !_scan.EndsStatement(returnEnd) && !_scan.Is(returnEnd, "}"))
            {
                returnEnd = _scan.Opens(returnEnd) ? Math.Min(_scan.Past(returnEnd), end) : returnEnd + 1;
            }

            at = returnEnd;
        }

        int body;
        int last;

        if (_scan.Is(at, "{") && at < end)
        {
            body = at;
            last = Math.Min(_scan.Bounds(at, end).Inner, _scan.Count - 1);
        }
        else if (_scan.EndsStatement(at))
        {
            body = -1;
            last = at;
        }
        else
        {
            return _scan.StatementEnd(head, end);
        }

        var qualified = frame.Qualify(name);
        var said = MarksOf(start, head);

        // A test is run where its class is a test class, whichever declares it; a method with no body is run by none.
        var runs = holder is { Testing: not Testing.None } && subKind == "method" && body >= 0
            && (said.Test || (name.StartsWith("test", StringComparison.Ordinal) && !modifiers.Contains("private", StringComparer.Ordinal) && !modifiers.Contains("protected", StringComparer.Ordinal)));

        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[start].Line, _scan[last].EndLine, _scan.Signature(head, body >= 0 ? body : last))
        {
            SubKind = subKind,
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = body >= 0 ? _scan[body].Line : null,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = [.. modifiers.Distinct(StringComparer.Ordinal), .. marks],
            MinArity = parameters.Least,
            MaxArity = parameters.Most,
            Returns = returnStart >= 0 ? Returned(returnStart, returnEnd, frame) : null,
            ByReference = parameters.ByReference is { Count: > 0 } places ? places : null,
            ByReferenceFrom = parameters.ByReferenceFrom,
            Rebinds = body >= 0 ? Rebound(parameters, body, last) : null,
            Prototype = body < 0,
            Test = runs && (holder!.Testing == Testing.Case || (holder.Testing == Testing.Mixed && said.Test)),
            TestByType = runs && holder!.Testing == Testing.ByType,
            Listed = runs ? new ExtractTest([CodeTestFrameworks.PhpUnit]) { Name = name, Title = said.Title, Cases = said.Cases, ByType = true, Tags = holder!.Tags.With(said.Tags).Tags } : null,
            WithHolder = holder is not null && RunsWithType(name, holder, said),
        });

        // A data provider, a test it depends on, what writes its title: each a method PHPUnit calls for it, by the name its mark gives;
        // and a class whose every test it depends on.
        foreach (var (type, used, line) in runs ? said.Uses : [])
        {
            if (used is not null)
            {
                _extract.Reference(key, CodeEdgeKinds.Calls, used, line, qualifier: type is null ? new ExtractQualifier(CodeQualifierKinds.This) : new ExtractQualifier(CodeQualifierKinds.Type, type));
            }
            else if (type is not null)
            {
                Mention(key, CodeEdgeKinds.References, type, line);
            }
        }

        if (returnStart >= 0)
        {
            TypeReferences(_scan, key, returnStart, returnEnd);
        }

        foreach (var (spanStart, spanEnd) in parameters.TypeSpans)
        {
            TypeReferences(_scan, key, spanStart, spanEnd);
        }

        foreach (var promoted in parameters.Promoted)
        {
            Promoted(promoted, frame);
        }

        // What its attributes, and each parameter's attributes and default, hold.
        var owner = frame.Owner is null ? null : frame.Prefix;
        AttributeArguments(_text, start, head, key, owner);

        foreach (var (parameterStart, attributed, variable, parameterEnd) in parameters.Written)
        {
            AttributeArguments(_text, parameterStart, attributed, key, owner);
            Valued(variable, parameterEnd, key, owner);
        }

        if (holder is not null && _members.TryGetValue(frame.Prefix!, out var members))
        {
            members.Declared.Add(name);

            if (said.Overrides)
            {
                _extract.Reference(key, CodeEdgeKinds.Overrides, name, _scan[nameAt].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.Base));
            }
            else if (subKind == "method" && !modifiers.Contains("private", StringComparer.Ordinal))
            {
                members.Overriding.Add((key, name, _scan[nameAt].Line));
            }
        }

        if (body >= 0)
        {
            Calls(_text, body + 1, last, key, owner);
        }

        return last + 1;
    }

    /// <summary>
    /// Whether the method <paramref name="name"/> of <paramref name="holder"/>, marked as <paramref name="said"/> says, is run by
    /// what makes or uses a value of its type, or runs its tests, and not by a call of its name alone: one PHP calls itself - a
    /// constructor, a destructor and every other whose name begins with <c>__</c>, which PHP keeps for those it calls, and, where
    /// the type is built on anything, the methods of PHP's own interfaces; what PHPUnit runs around tests; and a trait's method
    /// named for the trait, which Laravel calls where a class uses it (<c>setUpDatabase</c> of <c>Database</c>,
    /// <c>bootHasSlug</c> of <c>HasSlug</c>), its ending compared by PHP's one rule of such names (<see cref="NameCase"/>).
    /// </summary>
    private static bool RunsWithType(string name, Holder holder, PhpMarks said)
        => name.StartsWith("__", StringComparison.Ordinal)
            || ((holder.Built || holder.Testing == Testing.Mixed) && CalledByPhp.Contains(name))
            || (holder.Testing != Testing.None && (said.Around || AroundTests.Contains(name)))
            || (holder.Testing == Testing.Mixed && name.Length > holder.Name.Length && NameCase.Same(name.AsSpan(name.Length - holder.Name.Length), holder.Name));

    /// <summary>Whether PHP itself calls <paramref name="node"/>, where code that has it do so writes no name of it: a method whose name begins with <c>__</c>, and one of PHP's own interfaces (<see cref="CalledByPhp"/>) of a type that may have one.</summary>
    internal static bool RunsUnnamed(ExtractNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.WithHolder && node.Parent is not null && (node.Name.StartsWith("__", StringComparison.Ordinal) || CalledByPhp.Contains(node.Name));
    }

    /// <summary>A constructor's promoted parameter: a property of the type, named by its variable, its value's type the parameter's.</summary>
    private void Promoted(PromotedParameter parameter, ScanFrame frame)
    {
        var name = _scan.Text(parameter.Name);
        var qualified = frame.Qualify(name);

        _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[parameter.Start].Line, _scan[_scan.LastOf(parameter.End)].EndLine, _scan.Signature(parameter.Start, parameter.End))
        {
            SubKind = "property",
            Scope = frame.Scope,
            Parent = frame.Parent,
            Modifiers = parameter.Modifiers,
            ValueType = parameter.Type?.Whole(),
        });
    }

    // ---- Parameters ----

    /// <summary>A constructor's parameter promoted to a property: its span, its variable, its modifiers and its type.</summary>
    private sealed record PromotedParameter(int Start, int End, int Name, IReadOnlyList<string> Modifiers, QualifiedName? Type);

    /// <summary>
    /// A callable's parameters: how many a call gives - those with no default and no spread the fewest, none the most where
    /// one spreads - the spans of their types, those promoted, and where each is written: its start,
    /// the end of its attributes, its variable and its end, what its attributes and its default hold read from there.
    /// </summary>
    private sealed record Parameters(int? Least, int? Most, IReadOnlyList<(int Start, int End)> TypeSpans, IReadOnlyList<PromotedParameter> Promoted, IReadOnlyList<(int Start, int Attributed, int Variable, int End)> Written)
    {
        /// <summary>The places of those taken by reference.</summary>
        public required IReadOnlyList<int> ByReference { get; init; }

        /// <summary>The place of one that takes all the rest by reference.</summary>
        public int? ByReferenceFrom { get; init; }
    }

    /// <summary>The parameters between the parentheses at <paramref name="open"/> and <paramref name="close"/>: each with its attributes, its modifiers, its type, a reference's <c>&amp;</c>, a spread's <c>...</c> and its default.</summary>
    private Parameters ParametersOf(int open, int close, ScanFrame frame)
    {
        var least = 0;
        var most = 0;
        var spread = false;
        var spans = new List<(int, int)>();
        var promoted = new List<PromotedParameter>();
        var written = new List<(int, int, int, int)>();
        var byReference = new List<int>();
        int? byReferenceFrom = null;

        foreach (var (start, end) in ScanCalls.Split(_scan, open + 1, close, null))
        {
            var at = Attributes(_scan, start, end, null);
            var attributed = at;
            var modifiers = new List<string>();

            while (at < end && Modifier(_scan, at, Visibilities, modifiers) is var past and >= 0)
            {
                at = past;
            }

            var variable = _scan.Code(at, end).FirstOrDefault(index => IsVariable(_scan, index), -1);

            if (variable < 0)
            {
                continue;
            }

            var typeEnd = variable;
            var spreads = false;
            var referred = false;

            while (_scan.Previous(typeEnd) is var before && before >= at && (_scan.Is(before, "...") || _scan.Is(before, "&")))
            {
                spreads |= _scan.Is(before, "...");
                referred |= _scan.Is(before, "&");
                typeEnd = before;
            }

            if (referred && spreads)
            {
                byReferenceFrom = most;
            }
            else if (referred)
            {
                byReference.Add(most);
            }

            var defaulted = ScanCalls.TopLevel(_scan, variable, end, "=", null) < end;
            most++;
            least += defaulted || spreads ? 0 : 1;
            spread |= spreads;

            var type = TypeKey(at, typeEnd, frame);
            spans.Add((at, typeEnd));
            written.Add((start, attributed, variable, end));

            if (modifiers.Count > 0)
            {
                promoted.Add(new PromotedParameter(start, end, variable, modifiers, type));
            }
        }

        return new Parameters(least, spread ? null : most, spans, promoted, written) { ByReference = byReference, ByReferenceFrom = byReferenceFrom };
    }

    /// <summary>The places of the <paramref name="parameters"/> the body from the token at <paramref name="from"/> to <paramref name="to"/> binds, as closures, to another <c>$this</c>; none where it binds none.</summary>
    private IReadOnlyList<int>? Rebound(Parameters parameters, int from, int to)
    {
        var rebound = _variables.ReboundIn(from, to).ToHashSet(StringComparer.Ordinal);
        var places = rebound.Count == 0 ? [] : parameters.Written.Select((parameter, at) => rebound.Contains(_variables.Kept(_scan.Text(parameter.Variable))) ? at : -1).Where(at => at >= 0).ToList();
        return places.Count > 0 ? places : null;
    }

    // ---- Types written in a signature ----

    /// <summary>
    /// The class the type from <paramref name="start"/> to <paramref name="end"/> is, as a type qualifier names it, where it
    /// is one class alone - nullable or with <c>null</c> - <c>self</c> and <c>static</c> the type it is written in;
    /// <see langword="null"/> where it is none, a union of classes, or one of PHP's own types.
    /// </summary>
    private QualifiedName? TypeKey(int start, int end, ScanFrame frame) => TypeIn(start, end, frame.Owner is null ? null : frame.Prefix);

    /// <inheritdoc cref="TypeKey"/>
    /// <param name="start">Where the type begins.</param>
    /// <param name="end">Where it ends.</param>
    /// <param name="owner">The type it is written in; none where it is written in none.</param>
    private QualifiedName? TypeIn(int start, int end, QualifiedName? owner)
    {
        QualifiedName? found = null;

        foreach (var index in _scan.Code(start, end))
        {
            if (_scan.Is(index, "?") || _scan.Is(index, "|") || _scan.Is(index, "(") || _scan.Is(index, ")"))
            {
                continue;
            }

            if (!_scan.IsName(index) || found is not null && !IsWord(_scan, index, "null"))
            {
                return null;
            }

            if (IsWord(_scan, index, "null"))
            {
                continue;
            }

            // self in a trait is whichever class uses it.
            found = IsWord(_scan, index, "self") || IsWord(_scan, index, "static") ? (owner is null || ReferenceEquals(owner, AnonymousClass) || _traits.Contains(owner) ? null : owner)
                : Builtins.Contains(_scan.Text(index)) ? null
                : ClassName(_scan.Text(index));

            if (found is null)
            {
                return null;
            }
        }

        return found;
    }

    /// <summary>
    /// What a function declared to return the type from <paramref name="start"/> to <paramref name="end"/> returns
    /// (<see cref="ExtractNode.Returns"/>): the one class it is, or <see cref="ExtractNode.ReturnsItsOwn"/> where that is
    /// <c>static</c> - or a trait's <c>self</c>, the class that uses it; <see langword="null"/> where it says no one class.
    /// </summary>
    private string? Returned(int start, int end, ScanFrame frame)
    {
        var named = _scan.Code(start, end).Where(index => !_scan.Is(index, "?") && !_scan.Is(index, "|") && !IsWord(_scan, index, "null")).Take(2).ToList();

        return named.Count == 1 && frame.Owner is not null && (IsWord(_scan, named[0], "static") || (IsWord(_scan, named[0], "self") && _traits.Contains(frame.Prefix!)))
            ? ExtractNode.ReturnsItsOwn
            : TypeKey(start, end, frame)?.Whole();
    }

    /// <summary>A <c>references</c> edge from the node of <paramref name="key"/> to each class the type of <paramref name="scan"/> from <paramref name="start"/> to <paramref name="end"/> names that is none of PHP's own.</summary>
    private void TypeReferences(ScannedText scan, QualifiedName key, int start, int end)
    {
        foreach (var index in scan.Code(start, end))
        {
            if (scan.IsName(index) && !IsVariable(scan, index) && !Builtins.Contains(scan.Text(index)) && ClassName(scan.Text(index)) is { } named)
            {
                Mention(key, CodeEdgeKinds.References, named, scan[index].Line);
            }
        }
    }

    // ---- What a body calls ----

    /// <summary>
    /// Each call the tokens of <paramref name="text"/> from <paramref name="from"/> to <paramref name="to"/> make, from the
    /// node of <paramref name="key"/> - the file's <c>(script)</c> node where none is given: a reference by its name and
    /// arity, written out to what it names and qualified by its receiver where the code says, and what it cannot bind marked
    /// dynamic. A string's interpolations are read as text of their own, Pest's test calls as nodes of their own.
    /// <paramref name="owner"/> is the type the body is written in, as the model names it.
    /// </summary>
    /// <remarks>
    /// The code a run holds that is read as code of its own - an interpolation's, an attribute's arguments, a test call's
    /// - is a run on a stack of the reading's own (<see cref="CodeRun"/>), read before the run it stands in goes on: in the
    /// order the text writes it, and never a call into the reading, so no nesting of them reaches past its stack.
    /// </remarks>
    private void Calls(InterpolatedText text, int from, int to, QualifiedName? key, QualifiedName? owner)
    {
        _owner = owner;
        var runs = new Stack<CodeRun>();
        runs.Push(new CodeRun(text, from, to, key, Itself));

        while (runs.TryPeek(out var run))
        {
            if (run.At >= run.To || run.At >= run.Text.Scan.Count)
            {
                runs.Pop();
                continue;
            }

            _extract.Here = run.Text.Scan[run.At].Start;
            run.At = CallAt(run, owner, runs) + 1;
        }
    }

    /// <summary>What <see cref="CodeRun.Within"/> is of the file's own text.</summary>
    private const int Itself = -1;

    /// <summary>
    /// One run of code <see cref="Calls"/> reads (<see cref="ScanRun{TKey, TLocals}"/>), with where the type of each
    /// parameter of a closure or a function it writes begins and ends.
    /// </summary>
    private sealed class CodeRun : ScanRun<QualifiedName?, int>
    {
        /// <summary>A run of <paramref name="text"/> from <paramref name="from"/> to <paramref name="to"/>.</summary>
        public CodeRun(InterpolatedText text, int from, int to, QualifiedName? key, int within)
            : base(text, from, to, key, within)
        {
        }

        /// <summary>A run of the whole of the text <paramref name="scanned"/> scans, once it is reached.</summary>
        public CodeRun(Func<InterpolatedText> scanned, QualifiedName? key, int within)
            : base(scanned, key, within)
        {
        }

        /// <summary>The token of the file's own text the run's code stands in, a string's; <see cref="Itself"/> where it is that text's.</summary>
        public int Within => Locals;

        /// <summary>
        /// Whether a string's code gives variables of its own - a closure's or an arrow function's in it, a value given in it - so
        /// none of its variables is told by the code around the string.
        /// </summary>
        public bool Binds => _binds ??= Within != Itself
            && Enumerable.Range(0, Text.Scan.Count).Any(at => IsWord(Text.Scan, at, "fn") || IsWord(Text.Scan, at, "function") || Text.Scan.Is(at, "=") || Text.Scan.Is(at, "??="));

        private bool? _binds;

        public Dictionary<int, int>? Typed { get; set; }

        /// <summary>
        /// The type the run's code is written in, where it is not the one <see cref="Calls"/> reads in: an anonymous class's body,
        /// whose code is the anonymous class's (<see cref="AnonymousClass"/>); <see langword="null"/> where it is the reading's own.
        /// </summary>
        public QualifiedName? Owner { get; init; }

        /// <summary>The tokens that name what the code declares - a constant, a hook, an enum's case - which no use reads.</summary>
        public HashSet<int>? Declared { get; set; }

        /// <summary>
        /// Whether its code says a test's description, in which a call makes no test: a test's name is its description, written
        /// whole, so no text is part of two names, however they nest.
        /// </summary>
        public bool Describes { get; init; }

        /// <summary>
        /// Where the reading goes on from a token it meets, what stands between having been read already as a declaration's own and no
        /// code - a promoted parameter's modifiers, read by <see cref="ClosureParameters"/> through <see cref="Modifier"/> - by the index of
        /// that token, the first of them.
        /// </summary>
        public Dictionary<int, int>? Passed { get; set; }
    }

    /// <summary>
    /// Reads the token where <paramref name="run"/> stands, as <see cref="Calls"/> reads each, stacking on
    /// <paramref name="runs"/> the code it holds that is read as code of its own; answers the index of the last token it
    /// read, the run going on past it.
    /// </summary>
    private int CallAt(CodeRun run, QualifiedName? owner, Stack<CodeRun> runs)
    {
        var text = run.Text;
        var scan = text.Scan;
        var at = run.At;
        var to = run.To;
        var key = run.Key;

        // The code of an anonymous class's body is the anonymous class's, not the type the reading stands in.
        owner = run.Owner ?? owner;

        // What the code before it gave and proved of its variables is read by the type that code stands in.
        if (!ReferenceEquals(_owner, owner))
        {
            _variables.Reach(run.Within == Itself ? at : run.Within);
        }

        _owner = owner;

        QualifiedName From() => key ?? ScriptKey();

        var token = scan[at];

        // A parameter's type - function (Foo|Bar $x, ?Baz &$y) - names classes, no value the code reads.
        if (run.Typed is { } typed && typed.Remove(at, out var typedEnd))
        {
            TypeReferences(scan, From(), at, Math.Min(typedEnd, to));
            return Math.Min(typedEnd, to) - 1;
        }

        // A name the code declares - a constant's, a hook's, an enum case's - is no use of it.
        if (run.Declared is { } declaredNames && declaredNames.Remove(at))
        {
            return at;
        }

        // A declaration's head read before the run reaches it - a promoted parameter's modifiers - is passed over to the parameter's type.
        if (run.Passed is { } passed && passed.Remove(at, out var goOn))
        {
            return Math.Min(goOn, to) - 1;
        }

        // The body of an anonymous class (<see cref="Instantiated"/>): read before the run goes on, past its closing brace, as
        // a run of its own whose type is the anonymous class.
        if (scan.Is(at, "{") && _classBodies.Contains((scan, at)))
        {
            var matched = scan.Match(at);
            var close = matched > at ? matched : to;

            runs.Push(new CodeRun(text, at + 1, close, key, run.Within) { Owner = AnonymousClass, Describes = run.Describes });
            return close;
        }

        if (token.Kind == ScanTokenKind.Text)
        {
            // The literal's constant parts - an interpolation's holes are code, read as code - are its data: each a part of
            // the path the code makes of it, where it makes one.
            var joined = _paths.Joins(scan, at, key, text.Interpolations);

            foreach (var (value, part) in scan.LiteralParts(token))
            {
                _extract.Literal(value, part, key, joined);
            }

            // Each run of code it holds read in turn, the first on top, before the run goes on; a ${name} is no code.
            if (text.Interpolations.TryGetValue(token.Start, out var spans))
            {
                for (var index = spans.Count - 1; index >= 0; index--)
                {
                    var (spanStart, spanEnd) = spans[index];

                    if (!PhpLexer.NamesVariable(scan.Source, spanStart, spanEnd))
                    {
                        runs.Push(new CodeRun(() => PhpLexer.Scan(scan.Source, spanStart, spanEnd, text.Lines, text.Closes), key, run.Within == Itself ? at : run.Within) { Owner = run.Owner, Describes = run.Describes });
                    }
                }
            }

            return at;
        }

        if (token.Kind != ScanTokenKind.Name)
        {
            // A closure's or an anonymous class's attributes: no call of the body's, but what their arguments hold is
            // the code it is written in.
            if (scan.Is(at, "#") && scan.Next(at) is var bracket && scan.Is(bracket, "[") && scan[bracket].Start == token.End)
            {
                var (attributes, past) = AttributesOf(scan, at, to);

                for (var index = attributes.Count - 1; index >= 0; index--)
                {
                    runs.Push(new CodeRun(text, attributes[index].From, attributes[index].To, key, run.Within) { Owner = run.Owner, Describes = run.Describes });
                }

                return Math.Min(past, to) - 1;
            }

            // What is called may be a text that names a function or a method, made anywhere: any of them.
            if (scan.Is(at, "(") && Computed(scan, at) is var (computed, named))
            {
                _extract.Dynamic(token.Line, computed, VariableCall);
            }

            // $o->{$n}: a property the code names in braces; a call of one is told at its parenthesis.
            if (scan.Is(at, "{") && IsAccessor(scan, previous: scan.Previous(at)) && scan.Match(at) is var braced and > 0 && !scan.Is(scan.Next(braced), "("))
            {
                _extract.Dynamic(token.Line, "a property the code names in braces", VariableCall);
            }

            if (scan.Is(at, "(") && scan.Match(at) is var close and > 0 && OpensSignature(scan, at) && !IsWord(scan, scan.Previous(at), "use"))
            {
                // A closure's, an arrow function's or a function's parameters: what it calls is the body's own, their
                // types the classes they name.
                foreach (var (head, typeStart, typeEnd) in ClosureParameters(scan, at, close))
                {
                    // Its modifiers are the declaration's own, read already: the run passes over them to its type.
                    if (head < typeStart)
                    {
                        (run.Passed ??= [])[head] = typeStart;
                    }

                    if (typeStart < typeEnd)
                    {
                        (run.Typed ??= [])[typeStart] = typeEnd;
                    }
                }
            }

            // A closure's or an arrow function's return type - function (): ?Foo {, fn ($x): A|B => - is its
            // signature's, the classes it names, and no value the code reads.
            if (scan.Is(at, ")") && scan.Is(scan.Next(at), ":") && scan.Match(at) is var opener and >= 0 && OpensSignature(scan, opener))
            {
                var returnStart = scan.Next(scan.Next(at));
                var returnEnd = Math.Min(ReturnTypeEnd(scan, returnStart, to), to);
                TypeReferences(scan, From(), returnStart, returnEnd);
                at = returnEnd - 1;
            }

            return at;
        }

        _paths.Begins(scan, at, key, text.Interpolations);

        var word = scan.Text(at);
        var line = token.Line;
        var next = scan.Next(at);
        var previous = scan.Previous(at);

        // $q->catch(...), Factory::new(), Blade::include(...): a member's name, no keyword; function new(), const include: a name declared.
        var member = scan.Is(previous, "->") || scan.Is(previous, "?->") || scan.Is(previous, "::");

        // function f, class C, interface I, trait T, enum E: a name the code declares - no use - but a member's after an arrow or colons, and new
        // class's: an anonymous class's keyword, whatever stands between it and its new, is followed by its clauses or its body, never a name.
        var keyword = scan.Is(previous, "&") ? scan.Previous(previous) : previous;
        var declares = IsWord(scan, keyword, "function")
            || (keyword == previous
                && (IsWord(scan, keyword, "interface") || IsWord(scan, keyword, "trait") || IsWord(scan, keyword, "enum")
                    || (IsWord(scan, keyword, "class") && !IsWord(scan, at, "extends") && !IsWord(scan, at, "implements"))));
        var declared = declares && scan.Previous(keyword) is var access && !(scan.Is(access, "->") || scan.Is(access, "?->") || scan.Is(access, "::"));

        if (declared)
        {
            // An enum's cases are names it declares.
            if (IsWord(scan, keyword, "enum"))
            {
                EnumCases(run, scan, at, to);
            }

            return at;
        }

        // new class(...) extends B implements I, J {, class C extends B { in a body: each class a head names, a reference of the code it is written in.
        if (!member && (IsWord(scan, at, "extends") || IsWord(scan, at, "implements")) && !scan.Is(next, ":") && !scan.Is(next, "("))
        {
            var index = next;

            for (; index < to && index < scan.Count && !scan.Is(index, "{") && !scan.EndsStatement(index) && !IsWord(scan, index, "implements"); index = scan.Next(index))
            {
                if (scan.IsName(index) && !IsVariable(scan, index) && ClassName(scan.Text(index)) is { } named)
                {
                    Mention(From(), CodeEdgeKinds.References, named, scan[index].Line);
                }
            }

            return index == next ? at : scan.Previous(index);
        }

        // use A, B; or use A, B { ... } where a statement begins in code - an anonymous class's body, a class's a body declares: each trait a
        // reference of the code it is written in, what its block adapts passed over. A closure's use (...) follows its parameters, and begins none.
        if (!member && IsWord(scan, at, "use") && StartsStatement(scan, at) && scan.IsName(next) && !IsVariable(scan, next))
        {
            var index = next;

            for (; index < to && index < scan.Count && !scan.Is(index, "{") && !scan.EndsStatement(index); index = scan.Next(index))
            {
                if (scan.IsName(index) && ClassName(scan.Text(index)) is { } trait)
                {
                    Mention(From(), CodeEdgeKinds.References, trait, scan[index].Line);
                }
            }

            return scan.Is(index, "{") && scan.Match(index) is var adapted and > 0 ? Math.Min(adapted, to - 1) : Math.Min(index, to - 1);
        }

        // const int N = 1, M = SIZE; in code - an anonymous class's: each name it declares none of its uses, its type's classes references,
        // its values the code they are.
        if (!member && IsWord(scan, at, "const"))
        {
            var first = true;

            foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(scan, next, Ending(scan, scan.StatementEnd(at, to)), null))
            {
                var assign = ScanCalls.TopLevel(scan, pieceStart, pieceEnd, "=", null);
                var nameAt = scan.Previous(Math.Min(assign, pieceEnd));

                if (nameAt >= pieceStart && scan.IsName(nameAt) && !IsVariable(scan, nameAt))
                {
                    (run.Declared ??= []).Add(nameAt);

                    if (first && pieceStart < nameAt)
                    {
                        (run.Typed ??= [])[pieceStart] = nameAt;
                    }
                }

                first = false;
            }

            return at;
        }

        // public Foo|Bar $p;, private readonly ?Baz $q = null;, #[A] public Foo $x;, private(set) Bar $y; where a statement begins in code: the type a property
        // writes names classes. The run goes on from the type: the modifiers are the declaration's own, which PropertyType read, and no code.
        if (!member && StartsStatement(scan, at) && IsVisibility(scan, at) && PropertyType(scan, at, to) is (var propertyType and >= 0, var variable) && propertyType < variable)
        {
            (run.Typed ??= [])[propertyType] = variable;

            PropertyHooks(run, scan, variable, to);
            return propertyType - 1;
        }

        // build(include: true): a named argument, no inclusion.
        if (!member && Includes.Contains(word) && !scan.Is(next, ":"))
        {
            return Included(scan, at, to) - 1;
        }

        if (!member && IsWord(scan, at, "new"))
        {
            return Instantiated(scan, at, From(), owner) - 1;
        }

        if (!member && IsWord(scan, at, "catch") && scan.Is(next, "(") && scan.Match(next) is var caught and > 0)
        {
            Caught(scan, next, caught, From());
            return caught;
        }

        if (IsWord(scan, at, "instanceof") && scan.IsName(next) && !IsVariable(scan, next) && !Builtins.Contains(scan.Text(next)) && ClassName(scan.Text(next)) is { } tested)
        {
            Mention(From(), CodeEdgeKinds.References, tested, line);
            return next;
        }

        if (!scan.Is(next, "("))
        {
            // A class's name before ::class or a constant: what the code names of it.
            if (scan.Is(next, "::") && scan.IsName(at) && !IsVariable(scan, at) && !NoCalls.Contains(word) && ClassName(word) is { } named && IsWord(scan, scan.Next(next), "class"))
            {
                Mention(From(), CodeEdgeKinds.References, named, line);
            }
            else
            {
                Used(run, at, previous, member, From, owner, line);
            }

            return at;
        }

        if (member)
        {
            MemberCall(run, at, previous, From(), owner, line);
            return at;
        }

        // A value PHP calls may be a text that names a function or a method, made anywhere: any of them.
        if (IsVariable(scan, at))
        {
            _extract.Dynamic(line, $"a call through the function value {word}", VariableCall);
            return at;
        }

        // What its text calls and makes is found by name as it runs. The text is the code's own, so a change of it is one of this code.
        if (IsWord(scan, at, "eval"))
        {
            _extract.Dynamic(line, "a call of eval", VariableCall);
            return at;
        }

        // A function of PHP's own is the global one, by whatever name the file's use declarations leave it: none where one gives that
        // name to another's, nor where a namespace is written before it.
        var global = WholeName(word, _functions)?.Whole() ?? word;

        // Of a value the code holds, it calls what it was handed, which may be a text made anywhere; of anything else, what
        // a text names - and, where texts alone do not name it, what the code computes: any function or method either way.
        if (global.Equals("call_user_func", StringComparison.OrdinalIgnoreCase) || global.Equals("call_user_func_array", StringComparison.OrdinalIgnoreCase))
        {
            var held = IsHeld(scan, scan.Next(next), scan.CloseOf(next));
            _extract.Dynamic(line, $"a call through {global.ToLowerInvariant()}", VariableCall);
            return at;
        }

        if (ScanCalls.At(scan, at, PhpCalls) is not { } call)
        {
            return at;
        }

        // A test call is a node of its own, what it is given, and what is chained on it, its own: the code that says its description,
        // where that is no text alone, and then the rest, each a run read next.
        if (_testFile && !run.Describes && (TestCalls.Contains(word) || word == "dataset") && (key is null || _extract.Node(key) is { Test: true } or { SubKind: "function" or "method" })
            && Test(scan, at, to, call, key) is { } test)
        {
            runs.Push(new CodeRun(text, test.From, test.To, test.Key, run.Within) { Owner = run.Owner });
            runs.Push(new CodeRun(text, test.Described, test.From, test.Key, run.Within) { Owner = run.Owner, Describes = true });
            return test.To - 1;
        }

        // define('NAME', value): a constant of the namespace its name writes, as a const declares one.
        if (global.Equals("define", StringComparison.OrdinalIgnoreCase) && Defined(text, call) is { } defined)
        {
            Define(scan, defined, at, call);
        }

        // class_alias(X::class, 'Y'): a type of the second name, that is the first.
        if (ReferenceEquals(scan, _scan) && global.Equals("class_alias", StringComparison.OrdinalIgnoreCase) && ScanCalls.Split(scan, call.Open + 1, call.Close, null).ToList() is [var aliased, var alias, ..])
        {
            if (Class(aliased.Start, aliased.End) is { } type && Class(alias.Start, alias.End) is { } named)
            {
                _aliases.Add((named, type, at, call));
            }
            else
            {
                _extract.Dynamic(line, "a class_alias of a class or a name the code computes", VariableCall);
            }

            QualifiedName? Class(int start, int end)
                => scan.IsName(start) && scan.Is(scan.Next(start), "::") && IsWord(scan, scan.Next(scan.Next(start)), "class") && scan.Next(scan.Next(scan.Next(start))) >= end
                    ? Bounded(start) : Written(text, start, end);

            QualifiedName? Bounded(int start)
                => IsWord(scan, start, "self") || IsWord(scan, start, "static") || IsWord(scan, start, "parent") || IsVariable(scan, start) ? null : ClassName(scan.Text(start));
        }

        if (Reflected(scan, global, call) is { } reflected)
        {
            _extract.Dynamic(line, reflected, Reflection);
        }

        if (run.Within == Itself)
        {
            _variables.Calls(at, WholeName(word, _functions)?.Whole() ?? _namespace?.Under(word).Whole() ?? word);
        }

        _made[(scan, at)] = NonClassName(From(), CodeEdgeKinds.Calls, word, line, call.Arity, _functions);

        return at;
    }

    /// <summary>
    /// A member read or written without a call of it - <c>$o-&gt;p</c>, <c>$o?-&gt;p</c>, <c>Color::Red</c> - a use of the member by its
    /// name, qualified by what its receiver is where the file says; or a bare name the code reads, a constant, written out as PHP
    /// resolves one (<see cref="NonClassName"/>): never a member of the class the code is in. A variable, a word or a type of the
    /// language written alone - a member's name is none of them, whatever word it spells: <c>$node-&gt;parent</c>, <c>FieldType::String</c> -
    /// a class's <c>::class</c>, a name a <c>use</c> or a <c>namespace</c> declares, a type a variable follows, a label a <c>goto</c>
    /// names, the <c>from</c> a <c>yield</c> writes, one the code writes before a colon - a named argument's, a label's - or before a
    /// <c>::</c> - a class a member is reached through - is none; one a <c>case</c> or a conditional writes before its colon is a value
    /// the code reads, and is.
    /// </summary>
    private void Used(CodeRun run, int at, int accessor, bool member, Func<QualifiedName> key, QualifiedName? owner, int line)
    {
        var scan = run.Text.Scan;
        var word = scan.Text(at);

        if ((!member && (NoUses.Contains(word) || IsVariable(scan, at) || ScanCalls.NamesLabel(scan, at, caseless: true)
                || (IsWord(scan, at, "from") && IsWord(scan, scan.Previous(at), "yield"))))
            || (scan.Is(accessor, "::") && IsWord(scan, at, "class")))
        {
            return;
        }

        if (member)
        {
            var name = MemberName(scan, accessor, word);

            if (IsVariable(scan, at) && !scan.Is(accessor, "::"))
            {
                _extract.Dynamic(line, $"a property the code names by the variable {word}", VariableCall);
                return;
            }

            _made[(scan, at)] = _extract.Reference(key(), CodeEdgeKinds.Uses, name, line, qualifier: On(run, scan, accessor, owner));
            return;
        }

        if ((scan.Is(scan.Next(at), ":") && !IsWord(scan, scan.Previous(at), "case") && !ScanCalls.IsConditionalColon(scan, scan.Next(at))) || scan.Is(scan.Next(at), "::")
            || scan.Is(scan.Previous(at), "\\") || IsWord(scan, scan.Previous(at), "use") || IsWord(scan, scan.Previous(at), "namespace"))
        {
            return;
        }

        // A type a parameter declares before the variable it types is a reference the type's own reading names, not a use.
        if (scan.IsName(scan.Next(at)) && IsVariable(scan, scan.Next(at)))
        {
            return;
        }

        NonClassName(key(), CodeEdgeKinds.Uses, word, line, null, _constants);
    }

    /// <summary>
    /// Why the parenthesis at <paramref name="open"/> calls a value the code computes - one an element holds
    /// (<c>$a['k']()</c>), a member it names in braces (<c>$o-&gt;{$n}()</c>), what a call or a parenthesis gives
    /// (<c>f()()</c>, <c>($f)()</c>) - and whether it finds what it calls by a name, as braces say one;
    /// <see langword="null"/> where it opens no such call: a condition's, a construct's, a cast's, or a closure's called
    /// where it is written, whose calls are read where they stand.
    /// </summary>
    private static (string Why, bool Named)? Computed(ScannedText scan, int open)
    {
        var before = scan.Previous(open);

        if (scan.Is(before, "]") && !IsAttributeEnd(scan, before))
        {
            return ("a call of a value an element holds", false);
        }

        if (scan.Is(before, "}") && scan.Match(before) is var brace and >= 0 && IsAccessor(scan, scan.Previous(brace)))
        {
            return ("a call of a member the code names in braces", true);
        }

        if (!scan.Is(before, ")") || scan.Match(before) is not (var group and >= 0))
        {
            return null;
        }

        var head = scan.Previous(group);
        var first = scan.Next(group);

        if (scan.IsName(head) && !IsVariable(scan, head) && Headed.Contains(scan.Text(head)))
        {
            return null;
        }

        // f()(), $f()(), $o->m()(): what a call gives; else a parenthesis's value, but a closure written in it, or a cast.
        var called = scan.Is(head, ")") || (scan.Is(head, "]") && !IsAttributeEnd(scan, head)) || IsVariable(scan, head) || (scan.IsName(head) && !NoCalls.Contains(scan.Text(head)));

        if (!called && (IsWord(scan, first, "function") || IsWord(scan, first, "fn") || IsWord(scan, first, "static") || (scan.Next(first) == before && Casts.Contains(scan.Text(first)))))
        {
            return null;
        }

        return ("a call of the value a call or a parenthesis gives", false);
    }

    /// <summary>Whether the token at <paramref name="previous"/> is one a member's name follows: <c>-&gt;</c>, <c>?-&gt;</c> or <c>::</c>.</summary>
    private static bool IsAccessor(ScannedText scan, int previous) => scan.Is(previous, "->") || scan.Is(previous, "?->") || scan.Is(previous, "::");

    /// <summary>
    /// Whether the first argument from <paramref name="start"/> to <paramref name="end"/> is a value the code holds - a
    /// variable, a property of one, an element of either - and nothing more, which names what it is no further.
    /// </summary>
    private static bool IsHeld(ScannedText scan, int start, int end)
    {
        if (start >= end || !IsVariable(scan, start))
        {
            return false;
        }

        for (var at = scan.Next(start); at < end && !scan.Is(at, ","); at = scan.Next(at))
        {
            if (scan.Is(at, "[") && scan.Match(at) is var close && close > at)
            {
                at = close;
            }
            else if (!IsAccessor(scan, at) && !scan.IsName(at))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Why the call <paramref name="call"/> of <paramref name="function"/>, its whole name where the file says one, finds
    /// declarations while it runs: it is a function of PHP's own that lists them, or that looks for one by a name the code
    /// computes; <see langword="null"/> where it is neither - a text or a <c>X::class</c> alone says which one it looks for.
    /// </summary>
    private static string? Reflected(ScannedText scan, string function, ScannedCall call)
    {
        if (Listing.Contains(function))
        {
            return $"a call of {function.ToLowerInvariant()}, which lists what is declared";
        }

        if (!Finding.TryGetValue(function, out var place) || ScanCalls.Split(scan, call.Open + 1, call.Close, null) is not { } pieces || pieces.Count <= place)
        {
            return null;
        }

        var (start, end) = pieces[place];
        var said = scan.Next(start) >= end ? scan.Value(start) is not null
            : scan.Is(scan.Next(start), "::") && scan.Is(scan.Next(scan.Next(start)), "class") && scan.IsName(start) && !IsVariable(scan, start);

        return said ? null : $"a call of {function.ToLowerInvariant()} of a name the code computes";
    }

    /// <summary>Whether the <c>]</c> at <paramref name="close"/> closes an attribute's <c>#[</c>: <c>#[Pure] (fn () =&gt; 1)()</c>.</summary>
    private static bool IsAttributeEnd(ScannedText scan, int close)
        => scan.Match(close) is var open and >= 0 && scan.Previous(open) is var hash && scan.Is(hash, "#") && scan[hash].End == scan[open].Start;

    /// <summary>Whether the token at <paramref name="at"/> begins a statement: the text's first, or one after a brace, a statement's end or an attribute.</summary>
    private static bool StartsStatement(ScannedText scan, int at)
        => scan.Previous(at) is var before && (before < 0 || scan.Is(before, "{") || scan.Is(before, "}") || scan.EndsStatement(before) || (scan.Is(before, "]") && IsAttributeEnd(scan, before)));

    /// <summary>
    /// A reference of <paramref name="kind"/> from the node of <paramref name="key"/> to the function or the constant
    /// <paramref name="written"/> names - PHP's names that are no class's - written out as PHP resolves one: after a leading
    /// <c>\</c> the name itself; one with a <c>\</c> past its first part as a class's is (<see cref="ClassName"/>); one written
    /// alone the one a <c>use function</c> or a <c>use const</c> gives it (<paramref name="imported"/>), else the file's
    /// namespace's and then the global one (<see cref="CodeQualifierKinds.Scope"/>) - never a member of the class the code is
    /// written in, which PHP reaches through <c>$this-&gt;</c>, <c>self::</c>, <c>static::</c> and <c>parent::</c> alone.
    /// </summary>
    private int NonClassName(QualifiedName key, string kind, string written, int line, int? arity, Dictionary<string, QualifiedName> imported)
    {
        if (WholeName(written, imported) is not { } named)
        {
            return _extract.Reference(key, kind, written, line, arity, new ExtractQualifier(CodeQualifierKinds.Scope, _namespace));
        }

        var text = named.Whole();
        var dot = text.LastIndexOf('.');
        return _extract.Reference(key, kind, text[(dot + 1)..], line, arity, dot > 0 ? new ExtractQualifier(CodeQualifierKinds.Type, text[..dot]) : new ExtractQualifier(CodeQualifierKinds.Scope));
    }

    /// <summary>
    /// The whole name of the function or the constant <paramref name="written"/> names, where PHP resolves it as it stands:
    /// <c>\f</c> and <c>\A\f</c> the name itself; <c>A\f</c> by its first part, as a class's is; <c>f</c> the one a <c>use</c>
    /// gives (<paramref name="imported"/>). <see langword="null"/> for any other written alone: the namespace's, else the
    /// global one.
    /// </summary>
    private QualifiedName? WholeName(string written, Dictionary<string, QualifiedName> imported)
        => written.StartsWith('\\') ? QualifiedName.Of(Dotted(written.TrimStart('\\')))
            : written.Contains('\\', StringComparison.Ordinal) ? ClassName(written)
            : imported.GetValueOrDefault(written);

    /// <summary>
    /// A call of the member named at <paramref name="at"/> on what stands before the <c>-&gt;</c>, <c>?-&gt;</c> or
    /// <c>::</c> at <paramref name="accessor"/>: a reference qualified by that receiver; one the code names by a variable, or
    /// of a class the code computes, marked dynamic.
    /// </summary>
    private void MemberCall(CodeRun run, int at, int accessor, QualifiedName key, QualifiedName? owner, int line)
    {
        var scan = run.Text.Scan;
        var word = scan.Text(at);
        var close = scan.CloseOf(scan.Next(at));
        var arity = ScanCalls.CallArity(scan, scan.Next(at), close, PhpMemberCalls);

        if (IsVariable(scan, at))
        {
            _extract.Dynamic(line, $"a call of a method the code names by the variable {word}", VariableCall);
            return;
        }

        var on = On(run, scan, accessor, owner);
        var before = scan.Previous(accessor);

        // Of whichever class the value names: no code says which.
        if (scan.Is(accessor, "::") && ReferenceEquals(on, Untold) && IsVariable(scan, before))
        {
            _extract.Dynamic(line, $"a static call on the class the code names by {scan.Text(before)}", VariableCall);
        }

        _made[(scan, at)] = _extract.Reference(key, CodeEdgeKinds.Calls, word, line, arity, on);
    }

    /// <summary>
    /// What <c>$this</c>, <c>self</c> and <c>static</c> qualify a member by where the code stands in the type
    /// <paramref name="owner"/>: that type's own; in the body of an anonymous class (<see cref="AnonymousClass"/>) a member of
    /// the anonymous class, which the extract holds no node of (<see cref="CodeQualifierKinds.Anonymous"/>); outside every type
    /// - a Pest test's closure, which <c>uses()</c> binds a test case to - a value of no type the file says (<see cref="Untold"/>).
    /// </summary>
    private static ExtractQualifier Own(QualifiedName? owner)
        => owner is null ? Untold
            : ReferenceEquals(owner, AnonymousClass) ? new ExtractQualifier(CodeQualifierKinds.Anonymous)
            : new ExtractQualifier(CodeQualifierKinds.This);

    /// <summary>
    /// What the word at <paramref name="at"/> - <c>$this</c>, <c>static</c>, <c>self</c> - is there: what the type around it says (<see cref="Own(QualifiedName?)"/>),
    /// but in a closure the code binds to another (<see cref="PhpVariables.BoundAt"/>).
    /// </summary>
    private ExtractQualifier Own(CodeRun? run, ScannedText scan, int at, QualifiedName? owner)
        => Bound(run, at) is not { } bound ? Own(owner)
            : (IsWord(scan, at, "self") ? bound.Class : bound.This) is { } said ? said
            : Own(owner) is var own && (bound.Unless is null || ReferenceEquals(own, Untold)) ? own
            : own with { Unless = bound.Unless };

    /// <summary>
    /// The class whose method is called by the word at <paramref name="at"/> of the file's own text, before an arrow or colons: the one a name names, and that of the type the
    /// code stands in of <c>$this</c>, <c>self</c> and <c>static</c>; <see langword="null"/> in a trait, whose class is whichever uses it, in an anonymous class, and of <c>parent</c>.
    /// </summary>
    private QualifiedName? CalledOn(int at)
        => IsVariable(_scan, at) || IsWord(_scan, at, "self") || IsWord(_scan, at, "static") ? _owner is { } owner && !ReferenceEquals(owner, AnonymousClass) && !_traits.Contains(owner) ? owner : null
            : NoCalls.Contains(_scan.Text(at)) || IsWord(_scan, at, "parent") ? null
            : ClassName(_scan.Text(at));

    private PhpVariables.Bound? Bound(CodeRun? run, int at) => _variables.BoundAt(run is null || run.Within == Itself ? at : run.Within);

    /// <summary>
    /// What a member reached through the arrow or the colons at <paramref name="accessor"/> is qualified by, where the code stands in
    /// the type <paramref name="owner"/>: before <c>::</c> the class a name names - <c>self</c> and <c>static</c> the type's own
    /// (<see cref="Own(QualifiedName?)"/>), <c>parent</c> the class it extends - and else what the value before it is (<see cref="ValueAt"/>);
    /// <see cref="Untold"/> where the code says neither.
    /// </summary>
    private ExtractQualifier On(CodeRun? run, ScannedText scan, int accessor, QualifiedName? owner)
    {
        var at = scan.Previous(accessor);

        if (!scan.Is(accessor, "::") || !scan.IsName(at) || IsVariable(scan, at) || IsAccessor(scan, scan.Previous(at)))
        {
            return ValueAt(run, scan, at, owner) ?? Untold;
        }

        return IsWord(scan, at, "self") || IsWord(scan, at, "static") ? Own(run, scan, at, owner)
            : IsWord(scan, at, "parent") ? (owner is not null && _extended.TryGetValue(owner, out var parent) && Bound(run, at) is null or { Class: null, Unless: null } ? new ExtractQualifier(CodeQualifierKinds.Type, parent!) { OfThis = true } : Untold)
            : !NoCalls.Contains(scan.Text(at)) && ClassName(scan.Text(at)) is { } type ? new ExtractQualifier(CodeQualifierKinds.Type, type)
            : Untold;
    }

    /// <summary>
    /// What the value whose expression the token at <paramref name="at"/> ends is, as a member of it is qualified: what a variable is
    /// there (<see cref="PhpVariables"/>), what a <c>new</c> makes, what a call or a member of declared type gives - a link to the
    /// reference made for it, whose declaration says (<see cref="ExtractQualifier.Link"/>) - or what a parenthesis holds;
    /// <see langword="null"/> where no code says: an element, what an operator gives, a closure called.
    /// </summary>
    private ExtractQualifier? ValueAt(CodeRun? run, ScannedText scan, int at, QualifiedName? owner)
    {
        if (scan.IsName(at))
        {
            if (IsAccessor(scan, scan.Previous(at)))
            {
                return _made.TryGetValue((scan, at), out var member) && member >= 0 ? new ExtractQualifier(CodeQualifierKinds.Value) { Link = member } : null;
            }

            return !IsVariable(scan, at) ? null
                : scan.Text(at) == "$this" ? (Own(run, scan, at, owner) is var self && ReferenceEquals(self, Untold) ? null : self)
                : run is { Binds: true } ? null
                : _variables.At(run is null || run.Within == Itself ? at : run.Within, scan.Text(at));
        }

        if (!scan.Is(at, ")") || scan.Match(at) is not (var open and >= 0))
        {
            return null;
        }

        var head = scan.Previous(open);

        if (scan.IsName(head) && (IsAccessor(scan, scan.Previous(head)) || !NoCalls.Contains(scan.Text(head))))
        {
            if (IsWord(scan, scan.Previous(head), "new"))
            {
                return Made(scan, scan.Previous(head), owner) is { } made ? new ExtractQualifier(CodeQualifierKinds.Type, made) : null;
            }

            // f(...) makes a closure of f, and calls it not.
            return !(scan.Is(scan.Next(open), "...") && scan.Next(scan.Next(open)) == at) && _made.TryGetValue((scan, head), out var called) && called >= 0
                ? new ExtractQualifier(CodeQualifierKinds.Value) { Link = called }
                : null;
        }

        // new self(), new static(): no call, though a keyword before a parenthesis.
        if (IsWord(scan, scan.Previous(head), "new"))
        {
            return Made(scan, scan.Previous(head), owner) is { } own ? new ExtractQualifier(CodeQualifierKinds.Type, own) : null;
        }

        return scan.Is(head, ")") || scan.Is(head, "]") || scan.Is(head, "}") && IsAccessor(scan, scan.Previous(scan.Match(head))) ? null : ValueOf(scan, scan.Next(open), at, run, owner);
    }

    /// <summary>
    /// What the expression from the token at <paramref name="from"/> up to <paramref name="to"/> gives, where it is one value and
    /// the members and calls reached through it, and nothing joined to it by an operator: what its last gives
    /// (<see cref="ValueAt"/>); the same of a <c>clone</c> of it, and in parentheses.
    /// </summary>
    private ExtractQualifier? ValueOf(ScannedText scan, int from, int to, CodeRun? run, QualifiedName? owner)
    {
        while (from < to && (IsWord(scan, from, "clone") || (scan.Is(from, "(") && scan.Match(from) is var held and > 0 && scan.Next(held) >= to)))
        {
            (from, to) = scan.Is(from, "(") ? (scan.Next(from), scan.Match(from)) : (scan.Next(from), to);
        }

        var at = from;

        if (scan.Is(at, "("))
        {
            at = scan.Past(at);
        }
        else if (IsWord(scan, at, "new") && scan.IsName(scan.Next(at)) && !IsWord(scan, scan.Next(at), "class") && !IsWord(scan, scan.Next(at), "readonly"))
        {
            at = scan.Next(scan.Next(at));

            // new X, with no parentheses, is a value of X as it stands.
            if (at >= to)
            {
                return Made(scan, from, owner) is { } made ? new ExtractQualifier(CodeQualifierKinds.Type, made) : null;
            }

            at = scan.Is(at, "(") ? scan.Past(at) : to + 1;
        }
        else if (scan.IsName(at) && (scan.Is(scan.Next(at), "::") || !NoCalls.Contains(scan.Text(at))))
        {
            at = scan.Next(at);
            at = scan.Is(at, "(") ? scan.Past(at) : at;
        }
        else
        {
            return null;
        }

        while (at < to)
        {
            if (IsAccessor(scan, at) && scan.IsName(scan.Next(at)))
            {
                at = scan.Next(scan.Next(at));
                at = at < to && scan.Is(at, "(") ? scan.Past(at) : at;
            }
            else if (scan.Is(at, "["))
            {
                at = scan.Past(at);
            }
            else
            {
                return null;
            }
        }

        return at == to || at == scan.Next(scan.Previous(to)) ? ValueAt(run, scan, scan.Previous(to), owner) : null;
    }

    /// <summary>
    /// A <c>new</c> at <paramref name="at"/>: an instantiation of the class it names - <c>self</c> and <c>static</c> the type it is
    /// written in - what its arguments call read after; one of a class the code computes, and one of PHP's reflection, marked
    /// dynamic. An anonymous class's is passed over to its clauses, read as the code around them, and to its body, which is read
    /// as a run of its own whose type is the anonymous class (<see cref="AnonymousClass"/>, <see cref="_classBodies"/>): in it
    /// <c>$this</c>, <c>self</c>, <c>static</c> and <c>parent</c> are the anonymous class's, not the code around's. Answers where
    /// reading goes on.
    /// </summary>
    private int Instantiated(ScannedText scan, int at, QualifiedName key, QualifiedName? owner)
    {
        var name = scan.Next(at);
        var line = scan[at].Line;

        // new readonly class: an anonymous class, its modifier before its keyword.
        if (IsWord(scan, name, "readonly") && IsWord(scan, scan.Next(name), "class"))
        {
            name = scan.Next(name);
        }

        if (IsWord(scan, name, "class"))
        {
            // Past the arguments and the clauses, each bracketed group skipped whole, to the brace that opens the body.
            int next;

            for (next = name + 1; next >= 0 && next < scan.Count && !scan.Is(next, "{"); next = scan.Opens(next) ? scan.Past(next) : scan.Next(next))
            {
            }

            if (next >= 0 && next < scan.Count)
            {
                _classBodies.Add((scan, next));
            }

            return name + 1;
        }

        if (IsVariable(scan, name) || scan.Is(name, "("))
        {
            _extract.Dynamic(line, "a new of a class the code computes", VariableCall);
            return name + 1;
        }

        if (!scan.IsName(name) || Made(scan, at, owner) is not { } made)
        {
            return name;
        }

        // ReflectionClass, ReflectionMethod and the rest: the global namespace's classes of that beginning.
        if (made.Whole() is var whole && whole.StartsWith("Reflection", StringComparison.OrdinalIgnoreCase) && !whole.Contains('.', StringComparison.Ordinal))
        {
            _extract.Dynamic(line, $"a new {whole}, which looks into what is declared", Reflection);
        }

        // new static is of whichever class built on it runs, whose constructor may be its own.
        if (ReferenceEquals(scan, _scan) && !IsWord(scan, name, "static"))
        {
            _variables.Calls(name, made.Whole());
        }

        Mention(key, CodeEdgeKinds.Instantiates, made, line);
        return name + 1;
    }

    /// <summary>The class a <c>new</c> at <paramref name="at"/> makes, as the model names it - <c>self</c> and <c>static</c> the type it is written in, none where that is an anonymous class, which the extract holds no node of (<see cref="AnonymousClass"/>), or a trait, whose is whichever class uses it; <see langword="null"/> where it names none the reader knows.</summary>
    private QualifiedName? Made(ScannedText scan, int at, QualifiedName? owner)
    {
        var name = scan.Next(at);

        if (!scan.IsName(name) || IsVariable(scan, name))
        {
            return null;
        }

        if (ReferenceEquals(scan, _scan) && (IsWord(scan, name, "self") || IsWord(scan, name, "static")) && _variables.BoundAt(at) is { } bound
            && (IsWord(scan, name, "self") ? bound.Class : bound.This) is { } said)
        {
            return said is { Kind: CodeQualifierKinds.Type, Or: null, IsOnCondition: false } ? said.Name : null;
        }

        return IsWord(scan, name, "self") || IsWord(scan, name, "static") ? ReferenceEquals(owner, AnonymousClass) || (owner is not null && _traits.Contains(owner)) ? null : owner
            : IsWord(scan, name, "parent") || IsWord(scan, name, "class") ? null
            : ClassName(scan.Text(name));
    }

    /// <summary>A <c>catch</c>'s parentheses at <paramref name="open"/> and <paramref name="close"/>: the classes it catches referenced from the node of <paramref name="key"/>.</summary>
    private void Caught(ScannedText scan, int open, int close, QualifiedName key)
    {
        foreach (var index in scan.Code(open + 1, close))
        {
            if (!IsVariable(scan, index) && scan.IsName(index) && ClassName(scan.Text(index)) is { } caught)
            {
                Mention(key, CodeEdgeKinds.References, caught, scan[index].Line);
            }
        }
    }

    /// <summary>
    /// The parameters of a closure, an arrow function or a function a body declares, whose parentheses are at
    /// <paramref name="open"/> and <paramref name="close"/>: where the type of each is written - from past its attributes (<see cref="Attributes"/>) and its modifiers
    /// (<see cref="Modifier"/>, a visibility of setting's <c>(set)</c> one with them) to its <c>&amp;</c>, its <c>...</c> or
    /// its variable, <c>Foo|Bar</c>, <c>?Baz</c> - an empty span where it writes none; and where its modifiers begin, which the run
    /// passes over (<see cref="CodeRun.Passed"/>), they being the declaration's own and no code.
    /// </summary>
    private static IEnumerable<(int Modifiers, int TypeStart, int TypeEnd)> ClosureParameters(ScannedText scan, int open, int close)
    {
        foreach (var (start, end) in ScanCalls.Split(scan, open + 1, close, null))
        {
            var variable = scan.Code(start, end).FirstOrDefault(index => IsVariable(scan, index), -1);

            if (variable < 0)
            {
                continue;
            }

            var head = Attributes(scan, start, end, null);
            var read = new List<string>();
            var typeStart = head;

            while (typeStart < variable && Modifier(scan, typeStart, Visibilities, read) is var past and >= 0)
            {
                typeStart = past;
            }

            var typeEnd = typeStart;

            // A by-reference parameter's & stands against its variable or its ...; an intersection's, Foo&Bar, between types.
            while (typeEnd < variable && !scan.Is(typeEnd, "...") && !(scan.Is(typeEnd, "&") && (scan.Next(typeEnd) == variable || scan.Is(scan.Next(typeEnd), "..."))))
            {
                typeEnd = scan.Next(typeEnd);
            }

            yield return (head, typeStart, typeEnd);
        }
    }

    /// <summary>
    /// Pest's call at <paramref name="at"/> as a node of its own, named by its description and held by the node of
    /// <paramref name="parent"/> - none at the file's top - with what its arguments and the calls chained on it do its own:
    /// a test and a group of them; and a <c>dataset</c> named by a text, a fixture of that name. Answers its node's key and
    /// its code, which <see cref="Calls"/> reads as the node's: that of its description from where it begins, at
    /// <c>From</c> itself where it is a text alone, and from there the rest. None where it gives no description, but for an
    /// <c>arch</c>, whose name Pest makes of what it expects.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">The index of the call's name.</param>
    /// <param name="to">Where the code it stands in ends.</param>
    /// <param name="call">The call.</param>
    /// <param name="parent">The key of the group it stands in, or of the function that makes it; none at the file's top.</param>
    private (int Described, int From, int To, QualifiedName Key)? Test(ScannedText scan, int at, int to, ScannedCall call, QualifiedName? parent)
    {
        // Made in a function, it is run in the groups its caller is in, which no text here says; so is one made in a closure
        // the file keeps - in a variable, an element, a property, or returned - nearer than the group it is written in, which
        // runs wherever the closure is called.
        var inFunction = parent is not null && !_extract.Node(parent).Test;
        var inClosure = !inFunction && ReferenceEquals(scan, _scan) && (_keptAround ??= KeptClosures())[at] > (parent is { } held && _calledAt.TryGetValue(held, out var heldAt) ? heldAt : -1);

        var word = scan.Text(at);
        var line = scan[at].Line;
        var pieces = ScanCalls.Split(scan, call.Open + 1, call.Close, null);

        // A dataset is Pest's where a file or a group declares it, never as a function runs.
        if (call.Close >= scan.Count || (pieces.Count == 0 && word != "arch") || ((inFunction || inClosure) && word == "dataset"))
        {
            return null;
        }

        // Given a closure first, it is given no description, and is a function of that name which Pest has nothing of.
        if (pieces.Count > 0 && (IsWord(scan, pieces[0].Start, "function") || IsWord(scan, pieces[0].Start, "fn") || IsWord(scan, pieces[0].Start, "static")))
        {
            return null;
        }

        // The text its description is, where it is one alone and holds no variable: by which a dataset is named, on one line.
        var (begins, from) = pieces.Count > 0 ? pieces[0] : (call.Open + 1, call.Open + 1);
        var said = WrittenStrings.Of(scan, begins, from);

        if (word == "dataset" && (string.IsNullOrWhiteSpace(said) || ExtractText.Flat(said) != said))
        {
            return null;
        }

        // Its description as it is written, which names any other.
        var written = scan.Signature(begins, from);
        var name = word == "dataset" && said is not null ? said : written.Length > 0 ? written : $"{word}()";
        var described = said is null ? begins : from;
        var (chained, last) = Chained(scan, call.Close, to);
        var qualified = parent is null ? QualifiedName.Of(_path).Under(name) : _extract.Node(parent).Qualified.Under(name);
        var node = new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, line, scan[last].EndLine, ExtractText.Signature($"{word}({written})"))
        {
            SubKind = word switch { "describe" => "testGroup", "dataset" => CodeSubKinds.Fixture, _ => "test" },
            Parent = parent,
            Summary = scan == _scan ? ScanComments.Summary(scan, at) : null,
            Test = word != "dataset",

            // Declared by a function, it runs where that function is called.
            WithHolder = inFunction && word != "dataset",
        };

        _extract.Registers(scan[at].Start, scan[call.Close].End, word == "describe");

        if (word == "dataset")
        {
            return (described, from, last + 1, _extract.Add(node));
        }

        // What is chained on it says it has cases, which groups it is in, and what it depends on.
        var (cases, only) = (false, false);
        var tags = new List<string>();
        var datasets = new List<(string Name, int Line)>();
        var depends = new List<(string Name, int Line)>();

        foreach (var (method, open, close) in chained)
        {
            var texts = () => ScanCalls.Split(scan, open + 1, close, null).Select(piece => WrittenStrings.Of(scan, piece.Start, piece.End)).OfType<string>().Select(text => (Name: text, scan[method].Line));

            switch (scan.Text(method))
            {
                case "with":
                    cases = true;
                    datasets.AddRange(texts());
                    break;

                case "repeat":
                    cases = true;
                    break;

                case "only":
                    only = true;
                    break;

                case "group":
                    tags.AddRange(texts().Select(text => text.Name));
                    break;

                case "depends":
                    depends.AddRange(texts());
                    break;
            }
        }

        var around = inFunction || inClosure ? TitledGroup.InCaller(null) : parent is null ? null : _groups.GetValueOrDefault(parent);
        var printed = word == "it" && said is not null ? $"it {said}" : said;
        node = node with { Only = only, Skips = ScanCalls.MaySkip(scan, at, last + 1, marks: word == "describe") };
        var key = _extract.Add(word == "describe" ? node : node with { Listed = TitledGroup.Test([CodeTestFrameworks.Pest], around, printed, cases, tags) });

        if (ReferenceEquals(scan, _scan))
        {
            _calledAt[key] = at;
        }

        // ->with('emails'): the dataset of that name, wherever it is declared.
        foreach (var (dataset, named) in datasets)
        {
            _extract.Reference(key, CodeEdgeKinds.References, dataset, named, qualifier: new ExtractQualifier(CodeQualifierKinds.Fixture, _prefix[..^1]));
        }

        if (inFunction)
        {
            // What declares it runs before it does, and gives it what it uses.
            _extract.Reference(key, CodeEdgeKinds.References, _extract.Node(parent!).Name, line, qualifier: new ExtractQualifier(CodeQualifierKinds.Own, parent));
        }

        if (word == "describe")
        {
            _groups[key] = new TitledGroup(around, said, cases, tags);
            return (described, from, last + 1, key);
        }

        if (printed is not null)
        {
            _printed.TryAdd(printed, key);
        }

        _depends.AddRange(depends.Select(depended => (key, depended.Name, depended.Line)));

        // What Pest loads before the tests below its folder, where the tree has it.
        _extract.Reference(key, CodeEdgeKinds.References, Script, line, qualifier: new ExtractQualifier(CodeQualifierKinds.Fixture), probe: true);

        if (word == "arch")
        {
            _extract.Dynamic(line, "an arch test, which looks into whatever is declared below the names it expects something of", Reflection);
        }

        return (described, from, last + 1, key);
    }

    /// <summary>Where the code of the closure or the arrow function written at <paramref name="at"/> ends, within <paramref name="to"/>.</summary>
    private static int ClosureEnd(ScannedText scan, int at, int to)
    {
        var body = scan.Next(at);

        while (body < to && !scan.Is(body, "{") && !scan.Is(body, "=>") && !scan.EndsStatement(body))
        {
            body = scan.Opens(body) ? scan.Past(body) : scan.Next(body);
        }

        return scan.Is(body, "{") ? scan.CloseOf(body) : Math.Min(scan.StatementEnd(body, to), to);
    }

    /// <summary>
    /// For each token of the file's own text, where the innermost closure or arrow function it stands in begins, of those the
    /// file keeps rather than calls where it writes them - given by <c>=</c> to a variable, an element or a property, or
    /// returned - by the bracket or the arrow its code begins after; -1 where it stands in none. One pass over the tokens,
    /// the closures open kept on a stack, so each is gone through once whatever holds what.
    /// </summary>
    private int[] KeptClosures()
    {
        var kept = new List<(int Open, int Close)>();

        for (var at = 0; at < _scan.Count; at = _scan.Next(at))
        {
            if (!IsWord(_scan, at, "function") && !IsWord(_scan, at, "fn"))
            {
                continue;
            }

            var before = IsWord(_scan, _scan.Previous(at), "static") ? _scan.Previous(_scan.Previous(at)) : _scan.Previous(at);
            var parameters = _scan.Is(_scan.Next(at), "&") ? _scan.Next(_scan.Next(at)) : _scan.Next(at);
            var closed = _scan.Match(parameters);

            // A named function is no closure, and one written where it is called or given runs there.
            if ((!_scan.Is(before, "=") && !IsWord(_scan, before, "return")) || !_scan.Is(parameters, "(") || closed <= 0)
            {
                continue;
            }

            // Past its parameters, a closure's use (...) and its return type: its body's brace, or an arrow function's arrow.
            var body = _scan.Next(closed);

            while (body < _scan.Count && !_scan.Is(body, "{") && !_scan.Is(body, "=>") && !_scan.EndsStatement(body))
            {
                body = _scan.Opens(body) ? _scan.Past(body) : _scan.Next(body);
            }

            if (_scan.Is(body, "{") && _scan.Match(body) is var close and > 0)
            {
                kept.Add((body, close));
            }
            else if (_scan.Is(body, "=>"))
            {
                kept.Add((body, _scan.StatementEnd(body, _scan.Count)));
            }
        }

        var innermost = new int[_scan.Count];
        var open = new Stack<(int Open, int Close)>();
        var next = 0;

        for (var at = 0; at < _scan.Count; at++)
        {
            while (open.TryPeek(out var top) && at >= top.Close)
            {
                open.Pop();
            }

            innermost[at] = open.TryPeek(out var inside) ? inside.Open : -1;

            while (next < kept.Count && kept[next].Open == at)
            {
                open.Push(kept[next++]);
            }
        }

        return innermost;
    }

    /// <summary>
    /// The calls chained on the one <paramref name="close"/> closes - <c>-&gt;with([...])-&gt;group('slow')</c> - before
    /// <paramref name="to"/>, each by its name and its parentheses, and the last token of them all: <paramref name="close"/>
    /// where nothing is chained on it.
    /// </summary>
    private static (List<(int Name, int Open, int Close)> Calls, int Last) Chained(ScannedText scan, int close, int to)
    {
        var calls = new List<(int, int, int)>();
        var last = close;

        while (IsAccessor(scan, scan.Next(last)) && scan.Next(scan.Next(last)) is var name && name < to && scan.IsName(name))
        {
            last = name;

            if (scan.Next(name) is var open && scan.Is(open, "(") && scan.Match(open) is var closed && closed > open && closed < to)
            {
                calls.Add((name, open, closed));
                last = closed;
            }
        }

        return (calls, last);
    }

    /// <summary>
    /// The constant a <c>define</c> call names, as the model names it: its first argument a text alone, no interpolation in it, whose
    /// value - past a leading <c>\</c> - is a name PHP writes; <see langword="null"/> where it names none, or gives fewer than two arguments
    /// or more than three.
    /// </summary>
    private static QualifiedName? Defined(InterpolatedText text, ScannedCall call)
    {
        var scan = text.Scan;
        var pieces = ScanCalls.Split(scan, call.Open + 1, call.Close, null);

        if (pieces.Count is not (2 or 3))
        {
            return null;
        }

        return Written(text, pieces[0].Start, pieces[0].End);
    }

    /// <summary>The name the argument from <paramref name="start"/> to <paramref name="end"/> writes as one text with no hole in it; none for any other.</summary>
    private static QualifiedName? Written(InterpolatedText text, int start, int end)
    {
        var scan = text.Scan;

        if (scan.Next(start) < end || scan[start].Kind != ScanTokenKind.Text || text.Interpolations.ContainsKey(scan[start].Start) || WrittenStrings.Of(scan, start, end) is not { } value)
        {
            return null;
        }

        var name = value.StartsWith('\\') ? value[1..] : value;

        return PhpLexer.IsName(name) ? QualifiedName.Of(Dotted(name)) : null;
    }

    /// <summary>
    /// A constant a <c>define</c> at <paramref name="at"/> declares, of the qualified name <paramref name="qualified"/>: a node of the
    /// namespace its name writes - PHP's current one applies not to it - held by that namespace's node, the file's own where it declares
    /// the namespace, else a namespace node of its own over the define's lines, an open scope, so a name written whole finds the namespace.
    /// The call itself is written as any call is, and its arguments are the code of the node it is written in.
    /// </summary>
    private void Define(ScannedText scan, QualifiedName qualified, int at, ScannedCall call)
    {
        var whole = qualified.Whole();
        var dot = whole.LastIndexOf('.');
        var scope = dot > 0 ? QualifiedName.Of(whole[..dot]) : null;
        var line = scan[at].Line;
        var end = scan[scan.LastOf(call.Close)].EndLine;

        _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, whole[(dot + 1)..], qualified, line, end, scan.Signature(at, call.Close + 1))
        {
            SubKind = "constant",
            Scope = scope,
            Parent = NamespaceOf(scope, line, end),
            Summary = scan == _scan ? ScanComments.Summary(scan, at) : null,
        });
    }

    /// <summary>
    /// The namespace <paramref name="scope"/> a name written as a text is of, a part of the file's node of it - the file's own namespace node
    /// where it is that one - so a name written whole finds what is declared in it (<see cref="FileExtract.WrittenWhole"/>), whichever file declares the
    /// namespace, or none does.
    /// </summary>
    private QualifiedName? NamespaceOf(QualifiedName? scope, int line, int end)
    {
        if (scope is null)
        {
            return null;
        }

        var holder = _extract.Part(new ExtractNode(Id(scope), CodeNodeKinds.Namespace, Simple(scope.Whole()), scope, line, end, $"namespace {scope.Whole().Replace('.', '\\')}") { SubKind = "namespace" });
        _extract.Scope(scope, open: true, parent: null);
        return holder;
    }

    /// <summary>The key of the node what the file's top does outside its declarations is the calls of: made the first time it is needed.</summary>
    private QualifiedName ScriptKey()
    {
        if (_scriptKey is not null)
        {
            return _scriptKey;
        }

        var qualified = QualifiedName.Of(_path).Under(Script);

        _scriptKey = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, Script, qualified, 1, Math.Max(1, _text.Lines.Starts.Count), Script)
        {
            SubKind = _loaded is null ? "script" : CodeSubKinds.Fixture,
            Scope = _loaded,
        });

        // Given to every test of Pest's below the file's directory, with that of the other files Pest loads from there.
        if (_loaded is not null)
        {
            _extract.Scope(_loaded, open: true, parent: null);
            _extract.Import(new ExtractImport(CodeImportForms.Directory, _loaded.Whole(), 1) { Serves = CodeQualifierKinds.Fixture });
        }

        _extract.Top(_scriptKey);
        return _scriptKey;
    }

    // ---- Names ----

    /// <summary>
    /// The class <paramref name="written"/> names, as PHP resolves it and the model names it: after a leading <c>\</c> the
    /// name itself; <c>namespace\X</c> the namespace's; else its first part a <c>use</c>'s, or the name in the file's
    /// namespace. <see langword="null"/> for <c>self</c>, <c>static</c> and <c>parent</c>, which name the type a call is in.
    /// </summary>
    private QualifiedName? ClassName(string written)
    {
        if (written.Length == 0 || written[0] == '$' || IsSelf(written))
        {
            return null;
        }

        if (written[0] == '\\')
        {
            return written.Length > 1 ? QualifiedName.Of(Dotted(written[1..])) : null;
        }

        if (written.StartsWith("namespace\\", StringComparison.OrdinalIgnoreCase))
        {
            return ExtractText.Qualify(_namespace, Dotted(written["namespace\\".Length..]));
        }

        var separator = written.IndexOf('\\', StringComparison.Ordinal);
        var head = separator < 0 ? written : written[..separator];

        if (_classes.TryGetValue(head, out var used))
        {
            return separator < 0 ? used : used.Under(Dotted(written[(separator + 1)..]));
        }

        return ExtractText.Qualify(_namespace, Dotted(written));
    }

    /// <summary>Whether the file itself says which class <paramref name="written"/> names: it writes out where that is, or a <c>use</c> gives it. Any other is one of its namespace's, where its imports are all there.</summary>
    private bool IsSaid(string written) => written.Contains('\\', StringComparison.Ordinal) || _classes.ContainsKey(written);

    /// <summary>Whether <paramref name="written"/> is <c>self</c>, <c>static</c> or <c>parent</c>.</summary>
    private static bool IsSelf(string written)
        => written.Equals("self", StringComparison.OrdinalIgnoreCase) || written.Equals("static", StringComparison.OrdinalIgnoreCase) || written.Equals("parent", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A reference of <paramref name="kind"/> from the node of <paramref name="key"/> to the class <paramref name="named"/>
    /// names, as the model names it: looked for in its namespace alone, or among the declarations in no scope where it is
    /// the global namespace's.
    /// </summary>
    private void Mention(QualifiedName key, string kind, QualifiedName named, int line)
    {
        var text = named.Whole();
        var dot = text.LastIndexOf('.');
        _extract.Reference(key, kind, text[(dot + 1)..], line, qualifier: dot > 0 ? new ExtractQualifier(CodeQualifierKinds.Type, text[..dot]) : new ExtractQualifier(CodeQualifierKinds.Scope));
    }

    /// <summary><paramref name="written"/>, a name PHP writes with its separator of namespaces, as the model writes it: each <c>\</c> a dot.</summary>
    private static string Dotted(string written) => written.Replace('\\', '.');

    /// <summary>The last part of the model's name <paramref name="qualified"/>.</summary>
    private static string Simple(string qualified) => qualified[(qualified.LastIndexOf('.') + 1)..];

    /// <summary>Whether the token at <paramref name="at"/> is a variable: a name PHP writes after a <c>$</c>.</summary>
    private static bool IsVariable(ScannedText scan, int at) => scan.IsName(at) && scan.Source[scan[at].Start] == '$';

    /// <summary>
    /// Whether the parenthesis at <paramref name="open"/> opens a callable's own list - a closure's or an arrow function's
    /// parameters, a closure's <c>use</c>, a function's - after which a colon writes its return type.
    /// </summary>
    private static bool OpensSignature(ScannedText scan, int open)
    {
        var before = scan.Previous(open);
        before = scan.Is(before, "&") ? scan.Previous(before) : before;

        if (IsWord(scan, before, "function") || IsWord(scan, before, "fn") || IsWord(scan, before, "use"))
        {
            return true;
        }

        var keyword = scan.Previous(before);
        keyword = scan.Is(keyword, "&") ? scan.Previous(keyword) : keyword;
        return scan.IsName(before) && !IsVariable(scan, before) && IsWord(scan, keyword, "function");
    }

    /// <summary>
    /// Past the return type that begins at <paramref name="at"/>, within <paramref name="to"/>: its names, a nullable
    /// one's <c>?</c>, a union's <c>|</c>, an intersection's <c>&amp;</c>, a namespace's <c>\</c> and a disjunctive one's
    /// parentheses.
    /// </summary>
    private static int ReturnTypeEnd(ScannedText scan, int at, int to)
    {
        while (at < to && at < scan.Count)
        {
            if (scan.Is(at, "("))
            {
                at = scan.Past(at);
            }
            else if (scan.Is(at, "?") || scan.Is(at, "|") || scan.Is(at, "&") || scan.Is(at, "\\") || (scan.IsName(at) && !IsVariable(scan, at)))
            {
                at++;
            }
            else
            {
                break;
            }
        }

        return at;
    }

    /// <summary>
    /// The name the member written <paramref name="word"/> after the accessor at <paramref name="accessor"/> is declared
    /// by: an instance's property - after <c>-&gt;</c> or <c>?-&gt;</c> - with its <c>$</c>; a class's constant or enum
    /// case, after <c>::</c>, as written. The one rule a use and a receiver's chain name a property by.
    /// </summary>
    private static string MemberName(ScannedText scan, int accessor, string word)
        => (scan.Is(accessor, "->") || scan.Is(accessor, "?->")) && word.Length > 0 && word[0] != '$' ? "$" + word : word;

    /// <summary>Whether the token at <paramref name="at"/> is the word <paramref name="word"/>, whatever its case, as PHP's keywords are.</summary>
    private static bool IsWord(ScannedText scan, int at, string word)
        => scan.IsName(at) && scan[at].Length == word.Length && scan.Source.At(scan[at].Start, word, StringComparison.OrdinalIgnoreCase);

    /// <summary>The index of the <c>;</c> or <c>?&gt;</c> a statement ending before <paramref name="stop"/> ends with, or <paramref name="stop"/> where it ends with neither.</summary>
    private int Ending(int stop) => Ending(_scan, stop);

    /// <summary>The index of the <c>;</c> or <c>?&gt;</c> a statement ending before <paramref name="stop"/> in <paramref name="scan"/> ends with, or <paramref name="stop"/> where it ends with neither.</summary>
    private static int Ending(ScannedText scan, int stop) => scan.EndsStatement(scan.LastOf(stop)) ? scan.LastOf(stop) : stop;

    /// <summary>The id of a declaration of the qualified name <paramref name="qualified"/>.</summary>
    private QualifiedName Id(QualifiedName qualified) => qualified.Prepend(_prefix);

}
