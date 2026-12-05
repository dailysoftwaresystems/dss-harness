using System.Runtime.CompilerServices;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// One Dart file's reading over the structural scanner: its directives - <c>library</c>, <c>import</c>, <c>export</c>,
/// <c>part</c> and <c>part of</c> - as imports; what stands at its top and in its types - each class, mixin, extension,
/// extension type, enum, typedef, function, getter, setter, operator, field, constructor and enum value with its lines,
/// signature and summary; and each call a body makes by its name and arity, with what its receiver is where the file says.
/// </summary>
/// <remarks>
/// <para>
/// A library is an open scope named by its file's path, its parts' declarations put in it too - a part names its library
/// by a URI, which is found beside it, or by the library's name, which the library then declares a scope of beside its
/// own, each the other's parent - so the library's file and its parts see each other's names, private ones (a leading
/// <c>_</c>) included, and an import of the library's file makes them visible. A private name is kept to its library
/// (<see cref="ExtractNode.SeenIn"/>): no importer sees it. A part that names its library by a URI shares its imports
/// (<see cref="ExtractImport.Shares"/>); one that names it by its name does not. An augmentation (<c>augment</c>) is
/// passed over, its body with it. A declaration's id is its language and its qualified name - the library's
/// scope, the type's name, its own: an unnamed constructor <c>new</c>, a setter its name and <c>=</c>, an operator
/// <c>operator</c> and its symbol - since Dart has no overloads.
/// </para>
/// <para>
/// What it cannot bind is marked dynamic: a call through a function value - a parameter, a local or a field of a function
/// type, a value's <c>call</c>, <c>Function.apply</c> - and a call on a value declared <c>dynamic</c>; and so is what finds
/// declarations while it runs (<c>dart:mirrors</c>, <c>Isolate.spawnUri</c>), and what is not read: an augmentation, a
/// declaration written in no way this reads, and what follows a bracket or a string that never closes. The paths the code
/// makes are read beside its strings (<see cref="ScanPaths"/>), by Dart's rules (<see cref="DartPaths"/>).
/// </para>
/// <para>
/// In a test file - under <c>test/</c>, ending <c>_test.dart</c>, or one that imports a test framework - each <c>test</c>,
/// <c>testWidgets</c> and <c>group</c> call is a node of its own, named by its description, the calls it makes its tests,
/// and so is each <c>blocTest</c> and <c>testGoldens</c> call where the file imports that; but a call in a description,
/// whose code is its test's, makes none, and one given a closure first has no description. A test <c>main</c> declares is
/// listed by its title and those of the groups around it. One another function declares, or a function inside
/// <c>main</c>, is run where that function is called, which may be in other groups: it is listed by no name, and refers to
/// what declares it, whose code runs before it does. A statement of <c>main</c>'s own code or a group's that calls a
/// function with a text and a closure, as a test is given them, is a test a helper makes, by a name of the helper's.
/// </para>
/// <para>
/// What runs around tests - <c>setUp</c>, <c>tearDownAll</c> and the rest - has no node of its own. In a group it is the
/// group's code, and so is done to what the group holds. Outside one it is <c>main</c>'s, which is itself a test, the
/// whole file's: what its own code does is done to every test of the file, those helpers declare for it among them.
/// </para>
/// <para>
/// Nothing it reads nests it past its stack, however deep the text nests: a type's members are walks on a stack of their
/// own (<see cref="ScanStack"/>), and the code a body runs - a string's interpolations, a test call's own - runs of code on
/// another, each read in the order the text writes it.
/// </para>
/// </remarks>
internal sealed class DartReading
{
    /// <summary>
    /// The kinds of the marks the reading makes, each the sign of a limit of Dart's help (<see cref="CodeGraphLimit.Signs"/>): a call
    /// through a function value, a call on a value declared dynamic, what finds declarations while it runs, what is
    /// passed over unread, and what follows a bracket or a string that never closes.
    /// </summary>
    internal const string
        FunctionValue = "function-value",
        DynamicValue = "dynamic-value",
        Reflection = "reflection",
        PassedOver = "passed-over",
        Unclosed = "unclosed";

    /// <summary>
    /// The file Flutter runs around each test file below its folder, the nearest where there are several, and the
    /// function of it that Flutter hands each one's <c>main</c>.
    /// </summary>
    private const string
        Configuration = "flutter_test_config.dart",
        Executable = "testExecutable";

    /// <summary>The name of a type's unnamed constructor, the function a program begins at, and the mark of an override.</summary>
    private const string
        Unnamed = "new",
        Main = "main",
        Override = "@override";

    /// <summary>Dart's reserved words.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "assert", "break", "case", "catch", "class", "const", "continue", "default", "do", "else", "enum", "extends", "false",
        "final", "finally", "for", "if", "in", "is", "new", "null", "rethrow", "return", "super", "switch", "this", "throw",
        "true", "try", "var", "void", "while", "with",
    };

    /// <summary>The names no call is made by: the reserved words, and those a parenthesis follows that call nothing.</summary>
    private static readonly HashSet<string> NoCalls = new(Reserved, StringComparer.Ordinal) { "await", "yield", "Function", "as", "when", "late", "required", "covariant" };

    /// <summary>The words before a name that say how it is declared or what an expression does, and no type of it.</summary>
    private static readonly HashSet<string> NoTypes = new(NoCalls, StringComparer.Ordinal)
    {
        "on", "show", "hide", "async", "sync", "static", "external", "abstract", "factory", "get", "set", "operator", "typedef",
        "deferred", "export", "import", "library", "part", "of", "extension", "mixin", "base", "interface", "sealed", "augment",
    };

    /// <summary>The types <c>dart:core</c> declares, which every library sees and the repository does not: no type a reference names.</summary>
    private static readonly HashSet<string> Builtins = new(StringComparer.Ordinal)
    {
        "int", "double", "num", "bool", "String", "dynamic", "void", "Object", "Never", "Null", "Function", "Record", "List", "Map",
        "Set", "Iterable", "Iterator", "Future", "FutureOr", "Stream", "Type", "Symbol", "DateTime", "Duration", "Uri", "BigInt",
        "Comparable", "Pattern", "RegExp", "Match", "RegExpMatch", "StringBuffer", "StringSink", "Error", "Exception", "StackTrace",
        "Enum", "Sink", "MapEntry", "Runes", "Invocation", "Expando", "WeakReference", "Finalizer", "Comparator", "Stopwatch",
    };

    /// <summary>
    /// The function types Flutter's foundation names, which a field or a parameter is most often declared with: a call of
    /// one is a call through a function value, as one of a type <c>Function</c> names is.
    /// </summary>
    private static readonly HashSet<string> CallbackTypes = new(StringComparer.Ordinal)
    {
        "VoidCallback", "ValueChanged", "ValueSetter", "ValueGetter", "AsyncCallback", "AsyncValueSetter", "AsyncValueGetter",
    };

    /// <summary>The words that may begin a class's or a mixin's declaration, before <c>class</c> or <c>mixin</c>.</summary>
    private static readonly HashSet<string> TypeModifiers = new(StringComparer.Ordinal) { "abstract", "base", "interface", "final", "sealed" };

    /// <summary>The words that may begin a member's declaration, before its type or its name.</summary>
    private static readonly HashSet<string> MemberModifiers = new(StringComparer.Ordinal)
    {
        "external", "static", "abstract", "late", "final", "const", "var", "covariant", "factory",
    };

    /// <summary>The member modifiers a node names among its modifiers.</summary>
    private static readonly HashSet<string> Modifying = new(StringComparer.Ordinal) { "external", "static", "abstract", "late", "final", "const", "covariant", "factory" };

    /// <summary>The words that may begin a parameter's declaration, before its type or its name.</summary>
    private static readonly HashSet<string> ParameterModifiers = new(StringComparer.Ordinal) { "required", "covariant", "final", "var", "const", "late" };

    /// <summary>What a statement may begin after: another's end, what opens a block or ends one, a loop's head or an arrow.</summary>
    private static readonly HashSet<string> Beginnings = new(StringComparer.Ordinal) { ";", "{", "}", ")", "=>", "else", "do" };

    /// <summary>The functions of <c>dart:mirrors</c> everything it finds is found from.</summary>
    private static readonly HashSet<string> Mirrors = new(StringComparer.Ordinal) { "currentMirrorSystem", "reflect", "reflectClass", "reflectType" };

    /// <summary>
    /// The annotations that only describe what they mark, to the compiler, the analyzer or a reader - <c>dart:core</c>'s
    /// and <c>package:meta</c>'s - and those of <c>package:test</c>, which say how its file's tests are run. Any other is
    /// one a generator or a framework finds what it marks by, and so is another library's of one of these names
    /// (<see cref="Marking"/>).
    /// </summary>
    private static readonly HashSet<string> Descriptive = new(StringComparer.Ordinal)
    {
        "Deprecated", "deprecated", "override",
        "Immutable", "RecordUse", "Required", "Target", "UseResult", "alwaysThrows", "awaitNotRequired", "checked", "doNotStore", "doNotSubmit",
        "experimental", "factory", "immutable", "internal", "isTest", "isTestGroup", "literal", "mustBeConst", "mustBeOverridden", "mustCallSuper",
        "nonVirtual", "optionalTypeArgs", "protected", "redeclare", "reopen", "required", "sealed", "useResult", "virtual", "visibleForOverriding",
        "visibleForTesting", "visibleOutsideTemplate",
        "OnPlatform", "Retry", "Skip", "Tags", "TestOn", "Timeout",
    };

    /// <summary>The members Dart itself, or its libraries, call on whatever value they are given, with no name of them written, besides its operators.</summary>
    private static readonly HashSet<string> CalledByDart = new(StringComparer.Ordinal) { "call", "hashCode", "noSuchMethod", "toJson", "toString" };

    /// <summary>The endings of the files Dart's generators write: <c>build_runner</c>'s, <c>freezed</c>'s, <c>mockito</c>'s, <c>protoc</c>'s.</summary>
    private static readonly string[] GeneratedEndings = [".g.dart", ".freezed.dart", ".mocks.dart", ".pb.dart", ".pbenum.dart", ".pbjson.dart", ".pbgrpc.dart", ".pbserver.dart"];

    /// <summary>
    /// How Dart writes a type's arguments: types, a nullable one's <c>?</c>, a prefix's dot - groups and nested lists
    /// passed over - followed, where a call or a constructor is written with them, by its parenthesis or a dot.
    /// </summary>
    private static readonly ScanTypeArguments DartTypes = new(
        new HashSet<string>(StringComparer.Ordinal) { ",", "?", "." },
        new HashSet<string>(StringComparer.Ordinal) { "(", "." },
        Introducers: new HashSet<string>(StringComparer.Ordinal) { "const" });

    /// <summary>How Dart writes its calls: a comma may end the arguments, with none after it.</summary>
    private static readonly ScanCallRules DartCalls = new(NoCalls, DartTypes, TrailingComma: true);

    /// <summary>How Dart writes a member's call, whose name after its receiver's dot no keyword is: <c>x.when(...)</c>, <c>Foo.new(...)</c>.</summary>
    private static readonly ScanCallRules DartMemberCalls = DartCalls with { Keywords = new HashSet<string>(StringComparer.Ordinal) };

    /// <summary>The punctuators a member's name follows its receiver after: a dot, a null-aware one, a cascade's.</summary>
    private static readonly HashSet<string> Accessors = new(StringComparer.Ordinal) { ".", "?.", "..", "?.." };

    private readonly InterpolatedText _text;
    private readonly ScannedText _scan;
    private readonly string _prefix;
    private readonly string _path;
    private readonly ScanExtract _extract = new();

    /// <summary>The paths the file's code makes.</summary>
    private readonly ScanPaths _paths;

    /// <summary>The libraries from outside the repository that give code names the reading knows, each told by what the file imports.</summary>
    private readonly DartImportedLibrary
        _pathLibrary = new(["package:path/"], ["p", "path"]),
        _globLibrary = new(["package:glob/"], []),
        _mirrorsLibrary = new(["dart:mirrors"], ["mirrors"]),
        _testLibrary = new(["package:test/", "package:test_api/", "package:flutter_test/"], []),
        _blocLibrary = new(["package:bloc_test/"], []),
        _goldenLibrary = new(["package:golden_toolkit/"], []);

    /// <summary>The libraries whose annotations the reading knows (<see cref="Marking"/>), and those that give them too: Flutter's, <c>package:meta</c>'s and <c>package:test</c>'s.</summary>
    private readonly DartImportedLibrary _marking = new(["dart:core", "package:meta/", "package:flutter/", "package:flutter_test/", "package:test/", "package:test_api/"], []);

    /// <summary>The names the file's imports of other libraries than those (<see cref="_marking"/>), with no prefix, show.</summary>
    private readonly HashSet<string> _others = new(StringComparer.Ordinal);

    /// <summary>The calls that declare a test or a group of them, each with the library that gives it.</summary>
    private readonly Dictionary<string, DartImportedLibrary> _testCalls;

    /// <summary>Whether the file's name is one a runner looks for tests by.</summary>
    private readonly bool _suite;

    /// <summary>Where each group of tests stands, and its own part of that, by its key: what the tests in it stand in.</summary>
    private readonly Dictionary<QualifiedName, TestPlace> _groups = [];

    /// <summary>The lines something is marked as passed over on.</summary>
    private readonly HashSet<int> _passedOver = [];

    /// <summary>Whether the file's calls of a test framework declare tests.</summary>
    private bool _testFile;

    /// <summary>What every test of the file is in, where the file gives each its tags; none where it gives none.</summary>
    private TitledGroup? _file;

    /// <summary>The walks of the file's declarations and its types' members.</summary>
    private readonly ScanStack _walks = new();

    /// <summary>
    /// The use of each member read after a receiver's dot, by its text and its token, with the local declared
    /// <c>dynamic</c> its chain begins at, where one does: what the chain of the member after it is linked to.
    /// </summary>
    private readonly Dictionary<(ScannedText Scan, int At), (int Reference, string? Dynamic)> _chained = [];

    /// <summary>The prefixes the file imports by (<c>as p</c>).</summary>
    private readonly HashSet<string> _prefixes = new(StringComparer.Ordinal);

    /// <summary>The bracket each comma passed stands in, by the comma's index, for each text read: <see cref="Enclosing"/>'s.</summary>
    private readonly ConditionalWeakTable<ScannedText, Dictionary<int, int>> _enclosing = new();

    /// <summary>The names of the type parameters in force: no type the repository declares.</summary>
    private readonly HashSet<string> _typeParameters = new(StringComparer.Ordinal);

    /// <summary>The function types the file's typedefs name.</summary>
    private readonly HashSet<string> _functionTypes = new(StringComparer.Ordinal);

    /// <summary>The variables at the file's top of a function type: a call of one is through its value.</summary>
    private readonly HashSet<string> _functionValues = new(StringComparer.Ordinal);

    /// <summary>The fields of a function type each type the file declares holds, by the type's name.</summary>
    private readonly Dictionary<string, HashSet<string>> _functionFields = new(StringComparer.Ordinal);

    /// <summary>The bodies of the members a type declares, read once its every member is: a body sees the members after it.</summary>
    private List<Action>? _bodies;

    /// <summary>The type the extension being read extends, as its members are declared to; <see langword="null"/> outside one.</summary>
    private string? _extending;

    /// <summary>Whether the extension being read is private, so its members are its library's alone.</summary>
    private bool _privateExtension;

    /// <summary>The scope the file's declarations are put in: its library's, by the library's path or, for a part that names it so, its name.</summary>
    private QualifiedName _library;

    /// <summary>The library's name, where it has one and parts that may name it by it; <see langword="null"/> otherwise.</summary>
    private QualifiedName? _named;

    /// <summary>Whether the file is a part of another's library.</summary>
    private bool _part;

    /// <summary>Reads <paramref name="text"/>, the file <paramref name="path"/>.</summary>
    /// <param name="language">The implementation's name, which prefixes every id.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="text">Its text.</param>
    public DartReading(string language, string path, CodeText text)
    {
        _text = DartLexer.Scan(text);
        _scan = _text.Scan;
        _prefix = $"{language}:";
        _path = path;
        _library = QualifiedName.Of(path);
        _paths = new ScanPaths(_extract, path, DartPaths.Of(_pathLibrary, _globLibrary));
        _suite = path.EndsWith("_test.dart", StringComparison.Ordinal);
        _testFile = _suite || path.StartsWith("test/", StringComparison.Ordinal) || path.Contains("/test/", StringComparison.Ordinal);
        _testCalls = new(StringComparer.Ordinal) { ["test"] = _testLibrary, ["testWidgets"] = _testLibrary, ["group"] = _testLibrary, ["blocTest"] = _blocLibrary, ["testGoldens"] = _goldenLibrary };
    }

    /// <summary>The file's extract.</summary>
    public FileExtract Read()
    {
        Directives();

        if (!_part)
        {
            _extract.Scope(_library, open: true, parent: _named);

            if (_named is not null)
            {
                _extract.Scope(_named, open: true, parent: _library);
            }
        }

        var top = new ScanFrame(_library, _library, null, null);
        _walks.Walk(0, _scan.Count, at => Declaration(at, _scan.Count, top));
        UnclosedMarks.Add(_extract, _scan, Unclosed);
        _extract.Generated = Generated();
        return _extract.Build();
    }

    /// <summary>Why the file is generated: its name a generator's, or what its first lines say; <see langword="null"/> where it is not.</summary>
    private string? Generated()
        => GeneratedEndings.FirstOrDefault(ending => _path.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) is { } ending
            ? $"its name ends {ending}, as a generator names what it writes"
            : ScanComments.Generated(_scan);

    // ---- Directives: the library, its imports, exports and parts ----

    /// <summary>
    /// Each directive at the file's top: a <c>library</c>'s name; an <c>import</c> or an <c>export</c> of a file, its
    /// configurations' URIs as imports that stand in for it; a <c>part</c> as an import of the part; a <c>part of</c> as
    /// the library the file's declarations are put in, an import of its file that shares its imports - and the names of
    /// the function types its typedefs declare.
    /// </summary>
    private void Directives()
    {
        string? name = null;
        var parts = false;

        for (var at = 0; at < _scan.Count; at = _scan.Opens(at) ? _scan.Past(at) : at + 1)
        {
            var next = _scan.Next(at);

            if (_scan.Is(at, "library") && (_scan.IsName(next) || _scan.Is(next, ";")))
            {
                name = Chain(_scan, next, _scan.Count).Chain;
            }
            else if ((_scan.Is(at, "import") || _scan.Is(at, "export")) && IsText(next))
            {
                Import(at, export: _scan.Is(at, "export"));
            }
            else if (_scan.Is(at, "part") && IsText(next))
            {
                if (Uri(next) is { } uri)
                {
                    _extract.Import(File(uri, _scan[at].Line));
                    parts = true;
                }
            }
            else if (_scan.Is(at, "part") && _scan.Is(next, "of"))
            {
                PartOf(at, _scan.Next(next));
            }
            else if (_scan.Is(at, "typedef") && TypedefHead(at, _scan.Count) is (>= 0 and var nameAt, var aliased, var stop)
                && (aliased < 0 || IsFunctionType(aliased + 1, _scan.LastOf(stop))))
            {
                // A typedef of a function type, wherever the file writes it: a value of it is a function value.
                _functionTypes.Add(_scan.Text(nameAt));
            }
        }

        _named = parts && !_part && name is not null ? QualifiedName.Of(name) : null;
    }

    /// <summary>
    /// An <c>import</c> or <c>export</c> at <paramref name="at"/>: its URI, its configurations' URIs, its prefix and its
    /// combinators - and, of an import, how the file names by it what the libraries the reading knows give.
    /// </summary>
    private void Import(int at, bool export)
    {
        var line = _scan[at].Line;
        var uriAt = _scan.Next(at);
        var conditions = new List<string>();
        var next = _scan.Next(uriAt);

        // import 'a.dart' if (dart.library.io) 'b.dart' - each configuration's URI stands in for the one before it.
        while (_scan.Is(next, "if") && _scan.Is(_scan.Next(next), "("))
        {
            var past = _scan.Past(_scan.Next(next));

            if (!IsText(past))
            {
                break;
            }

            if (Uri(past) is { } other)
            {
                conditions.Add(other);
            }

            next = _scan.Next(past);
        }

        string? prefix = null;
        List<string>? show = null;
        List<string>? hide = null;

        while (next < _scan.Count && !_scan.Is(next, ";"))
        {
            if (_scan.Is(next, "deferred"))
            {
                next = _scan.Next(next);
            }
            else if (_scan.Is(next, "as") && _scan.IsName(_scan.Next(next)))
            {
                prefix = _scan.Text(_scan.Next(next));
                next = _scan.Next(_scan.Next(next));
            }
            else if (_scan.Is(next, "show") || _scan.Is(next, "hide"))
            {
                var names = _scan.Is(next, "show") ? show ??= [] : hide ??= [];
                next = _scan.Next(next);

                while (_scan.IsName(next))
                {
                    names.Add(_scan.Text(next));
                    next = _scan.Next(next);

                    if (!_scan.Is(next, ","))
                    {
                        break;
                    }

                    next = _scan.Next(next);
                }
            }
            else
            {
                break;
            }
        }

        if (Uri(uriAt) is not { } uri)
        {
            return;
        }

        if (prefix is not null && !export)
        {
            _prefixes.Add(prefix);
        }

        if (!export)
        {
            string[] from = [uri, .. conditions];

            foreach (var library in Libraries)
            {
                library.Import(from, prefix, show, hide);
            }

            if (!_marking.Import(from, prefix, show, hide) && prefix is null)
            {
                _others.UnionWith((show ?? []).Except(hide ?? [], StringComparer.Ordinal));
            }

            _testFile |= _testLibrary.Imported || _blocLibrary.Imported || _goldenLibrary.Imported;
        }

        foreach (var (target, fallback) in conditions.Select(condition => (condition, true)).Prepend((uri, false)))
        {
            _extract.Import(File(target, line) with
            {
                Prefix = export ? null : prefix,
                Show = show,
                Hide = hide,
                Export = export,
                Fallback = fallback,
            });
        }
    }

    /// <summary>
    /// A <c>part of</c> at <paramref name="at"/>, its library named at <paramref name="named"/>: by a URI, the library's
    /// file - whose path is the scope the file's declarations are put in, and whose imports it shares - or by the
    /// library's name, which is that scope.
    /// </summary>
    private void PartOf(int at, int named)
    {
        _part = true;

        foreach (var library in Libraries)
        {
            library.Part();
        }

        if (IsText(named))
        {
            if (Uri(named) is { } uri)
            {
                _library = LibraryAt(uri);
                _extract.Import(File(uri, _scan[at].Line) with { Shares = true });
            }

            return;
        }

        if (Chain(_scan, named, _scan.Count).Chain is { } name)
        {
            _library = name;
        }
    }

    /// <summary>
    /// The path of the library a part names by <paramref name="uri"/>: beside the part, or - by a <c>package:</c> URI -
    /// under the <c>lib/</c> directory the part's own path is under, the package's; the URI itself where neither is.
    /// </summary>
    private string LibraryAt(string uri)
    {
        if (!HasScheme(uri))
        {
            return CodeGraphIds.Beside(_path, uri) ?? uri;
        }

        if (!uri.StartsWith("package:", StringComparison.Ordinal) || uri.IndexOf('/', StringComparison.Ordinal) is not (var slash and > 0))
        {
            return uri;
        }

        var lib = _path.StartsWith("lib/", StringComparison.Ordinal) ? 0 : _path.IndexOf("/lib/", StringComparison.Ordinal) is var inner and >= 0 ? inner + 1 : -1;

        return lib >= 0 && CodeGraphIds.Normalize($"{_path[..(lib + 4)]}{uri[(slash + 1)..]}") is { } path ? path : uri;
    }

    /// <summary>Every library from outside the repository that gives code names the reading knows: those that give annotations are told together (<see cref="_marking"/>).</summary>
    private IEnumerable<DartImportedLibrary> Libraries => [_pathLibrary, _globLibrary, _mirrorsLibrary, _testLibrary, _blocLibrary, _goldenLibrary];

    /// <summary>An import of the file <paramref name="uri"/> names: by its address where it has a scheme (<c>package:</c>, <c>dart:</c>), else by a path relative to this file.</summary>
    private static ExtractImport File(string uri, int line) => new(HasScheme(uri) ? CodeImportForms.Address : CodeImportForms.Relative, uri, line);

    /// <summary>Whether <paramref name="uri"/> begins with a scheme: letters, then a colon, before any slash.</summary>
    private static bool HasScheme(string uri) => uri.IndexOf(':', StringComparison.Ordinal) is var colon and > 1 && uri[..colon].All(char.IsAsciiLetter);

    /// <summary>The URI the string at <paramref name="at"/> holds, its value as Dart reads it; <see langword="null"/> where it is none - blank, interpolated, or left open.</summary>
    private string? Uri(int at) => WrittenStrings.Of(_scan, at, at + 1) is { } uri && !string.IsNullOrWhiteSpace(uri) ? uri : null;

    private bool IsText(int at) => at < _scan.Count && _scan[at].Kind == ScanTokenKind.Text;

    // ---- Declarations ----

    /// <summary>The declaration that begins at <paramref name="at"/>, read in <paramref name="frame"/>; answers where the next begins.</summary>
    private int Declaration(int at, int end, ScanFrame frame)
    {
        var start = at;
        var marks = new List<string>();
        at = Annotations(_scan, at, end, marks);

        if (at >= end)
        {
            return end;
        }

        if (_scan.Is(at, ";"))
        {
            return at + 1;
        }

        // A directive is read before the declarations, but for what is written above the first: the whole file's.
        if (IsDirective(at))
        {
            if (start == 0)
            {
                _file = TitledGroup.OfFile([.. Annotated(_scan, start, at).Where(annotation => annotation.Arguments >= 0 && Marking(annotation.Written) == "Tags")
                    .SelectMany(annotation => Arguments(_scan, annotation.Arguments).Take(1)).SelectMany(piece => Texts(_scan, piece.Start, piece.End))]);
            }

            return _scan.StatementEnd(at, end);
        }

        if (_scan.Is(at, "augment"))
        {
            return PassOver(at, _scan.StatementEnd(at, end), "an augmentation, passed over with its body");
        }

        var word = at;
        var modifiers = new List<string>();

        while (_scan.IsName(word) && TypeModifiers.Contains(_scan.Text(word)))
        {
            modifiers.Add(_scan.Text(word));
            word = _scan.Next(word);
        }

        if (_scan.Is(word, "class"))
        {
            return Type(start, at, _scan.Next(word), end, frame, "class", modifiers, marks);
        }

        if (_scan.Is(word, "mixin") && _scan.Is(_scan.Next(word), "class"))
        {
            return Type(start, at, _scan.Next(_scan.Next(word)), end, frame, "class", [.. modifiers, "mixin"], marks);
        }

        if (_scan.Is(word, "mixin") && _scan.IsName(_scan.Next(word)))
        {
            return Type(start, at, _scan.Next(word), end, frame, "mixin", modifiers, marks);
        }

        if (_scan.Is(at, "enum") && _scan.IsName(_scan.Next(at)))
        {
            return Type(start, at, _scan.Next(at), end, frame, "enum", [], marks);
        }

        if (_scan.Is(at, "extension"))
        {
            var next = _scan.Next(at);

            if (_scan.Is(next, "type") && _scan.IsName(_scan.Next(next)))
            {
                return ExtensionType(start, at, _scan.Next(next), end, frame, marks);
            }

            if (_scan.IsName(next) || _scan.Is(next, "<"))
            {
                return Extension(start, at, next, end, frame, marks);
            }
        }

        if (_scan.Is(at, "typedef"))
        {
            return Typedef(start, at, end, frame, marks);
        }

        return Member(start, at, end, frame, marks);
    }

    /// <summary>Whether a directive begins at <paramref name="at"/>, which <see cref="Directives"/> read.</summary>
    private bool IsDirective(int at)
    {
        var next = _scan.Next(at);

        return (_scan.Is(at, "library") && (_scan.IsName(next) || _scan.Is(next, ";")))
            || ((_scan.Is(at, "import") || _scan.Is(at, "export")) && IsText(next))
            || (_scan.Is(at, "part") && (IsText(next) || _scan.Is(next, "of")));
    }

    /// <summary>
    /// Marks the line of the declaration at <paramref name="head"/>, which is not read, as holding what is passed over -
    /// once, however much of it is - and says <paramref name="why"/>; answers <paramref name="past"/>, where the next begins.
    /// </summary>
    private int PassOver(int head, int past, string why = "a declaration written in no way this reads, passed over with its body")
    {
        if (_passedOver.Add(_scan[head].Line))
        {
            _extract.Dynamic(_scan[head].Line, why, PassedOver, unread: true);
        }

        return past;
    }

    /// <summary>
    /// Past the annotations at <paramref name="at"/> - <c>@name</c>, <c>@p.name</c>, each with its type's arguments and its
    /// own - each named among <paramref name="marks"/> where it is given.
    /// </summary>
    private static int Annotations(ScannedText scan, int at, int end, List<string>? marks)
    {
        foreach (var (written, _, past) in Annotated(scan, at, end))
        {
            marks?.Add("@" + written);
            at = past;
        }

        return at;
    }

    /// <summary>
    /// The annotations written at <paramref name="at"/> one after another - <c>@name</c>, <c>@p.name</c>, each with its
    /// type's arguments and its own - each by its name as written, the parenthesis of its arguments (-1 where it has none)
    /// and where the text goes on past it.
    /// </summary>
    private static List<(string? Written, int Arguments, int Past)> Annotated(ScannedText scan, int at, int end)
    {
        var annotations = new List<(string?, int, int)>();

        while (at < end && scan.Is(at, "@") && scan.IsName(scan.Next(at)))
        {
            var (written, past) = Chain(scan, scan.Next(at), end);
            var arguments = -1;

            if (scan.Is(past, "<"))
            {
                past = scan.AngleEnd(past, end);
            }

            if (scan.Is(past, "("))
            {
                arguments = past;
                past = scan.Past(past);
            }

            annotations.Add((written, arguments, past));
            at = past;
        }

        return annotations;
    }

    /// <summary>
    /// Whether an annotation from <paramref name="at"/> to <paramref name="end"/> hands what they mark to code that does not
    /// name it: any but those that only describe it (<see cref="Descriptive"/>), and of the compiler's the one that keeps
    /// what a program's platform calls - <c>@pragma('vm:entry-point')</c>.
    /// </summary>
    private bool IsFound(int at, int end)
        => Annotated(_scan, at, end).Exists(annotation => Marking(annotation.Written) switch
        {
            null => true,
            "pragma" => annotation.Arguments >= 0 && Arguments(_scan, annotation.Arguments) is [var kind, ..] && WrittenStrings.Of(_scan, kind.Start, kind.End) == "vm:entry-point",
            var name => !Descriptive.Contains(name),
        });

    /// <summary>
    /// The name of what the annotation <paramref name="written"/> is of, where that may be one of the libraries' the reading
    /// knows the annotations of (<see cref="_marking"/>): past its import's prefix - <c>Tags</c> of <c>t.Tags</c> - and with
    /// no constructor or constant of it - <c>Timeout</c> of <c>Timeout.factor</c>. <see langword="null"/> where there is none,
    /// and where the file says it is another library's: none of those is imported by its prefix, or, where it has none, an
    /// import of another shows it.
    /// </summary>
    private string? Marking(string? written)
    {
        if (written?.Split('.') is not { } names)
        {
            return null;
        }

        // What a type's name does not begin is begun by a prefix - in a part, one its library imports by.
        var imported = names.Length > 1 && _prefixes.Contains(names[0]);
        var name = names[imported || (names.Length > 1 && !IsTypeName(names[0])) ? 1 : 0];

        return (imported ? _marking.IsPrefix(names[0]) : !_others.Contains(name)) ? name : null;
    }

    /// <summary>The spans of the arguments the parenthesis at <paramref name="open"/> opens.</summary>
    private static List<(int Start, int End)> Arguments(ScannedText scan, int open) => ScanCalls.Split(scan, open + 1, scan.CloseOf(open), DartTypes);

    /// <summary>
    /// The texts the value from <paramref name="start"/> to <paramref name="end"/> gives - itself, or each one the list or
    /// the set that it is holds - but those code makes.
    /// </summary>
    private static IEnumerable<string> Texts(ScannedText scan, int start, int end)
    {
        if (scan.Is(start, "const"))
        {
            start = scan.Next(start);
        }

        if (ScanCalls.TypeArgumentsAt(scan, start, DartTypes) is var typed and >= 0)
        {
            start = typed;
        }

        List<(int Start, int End)> pieces = scan.Is(start, "[") || scan.Is(start, "{") ? Arguments(scan, start) : [(start, end)];
        return pieces.Select(piece => WrittenStrings.Of(scan, piece.Start, piece.End)).OfType<string>();
    }

    /// <summary>
    /// What the arguments of the annotations from <paramref name="at"/> to <paramref name="end"/> read and hold -
    /// <c>@JsonKey(name: 'user_id')</c> - as code of the node of <paramref name="key"/> they mark.
    /// </summary>
    private void AnnotationArguments(int at, int end, QualifiedName key, string? owner)
    {
        foreach (var (_, arguments, _) in Annotated(_scan, at, end))
        {
            if (arguments >= 0)
            {
                Calls(_text, arguments + 1, Math.Min(_scan.CloseOf(arguments), end), key, new Locals(), owner);
            }
        }
    }

    // ---- Types ----

    /// <summary>
    /// A class, a mixin or an enum named at <paramref name="nameAt"/>: a type node over its head and body, its clauses'
    /// edges, and its members read in its own scope - a class alias (<c>class C = S with M;</c>) over its statement.
    /// </summary>
    private int Type(int start, int head, int nameAt, int end, ScanFrame frame, string subKind, List<string> modifiers, List<string> marks)
    {
        if (!_scan.IsName(nameAt) || NoTypes.Contains(_scan.Text(nameAt)))
        {
            return _scan.Next(head);
        }

        var name = _scan.Text(nameAt);
        var at = _scan.Next(nameAt);
        var typeParameters = _scan.Is(at, "<") ? TypeParameters(at, end) : [];

        if (_scan.Is(at, "<"))
        {
            at = _scan.AngleEnd(at, end);
        }

        if (subKind == "class" && _scan.Is(at, "="))
        {
            var stop = _scan.StatementEnd(at, end);
            var alias = DeclareType(start, head, _scan.LastOf(stop), frame, name, subKind, modifiers, marks, signatureEnd: _scan.Is(_scan.LastOf(stop), ";") ? _scan.LastOf(stop) : stop);
            Clauses(alias, _scan.Next(at), stop, CodeEdgeKinds.Inherits);
            return stop;
        }

        var open = BodyOpen(at, end);

        if (open < 0)
        {
            return PassOver(head, _scan.StatementEnd(at, end));
        }

        var (inner, close) = _scan.Bounds(open, end);
        var key = DeclareType(start, head, Math.Min(inner, _scan.Count - 1), frame, name, subKind, modifiers, marks, signatureEnd: open);

        // Its type parameters are in force for its members, read later on the stack, as for its clauses now.
        var added = typeParameters.Where(_typeParameters.Add).ToList();

        using (_walks.Holding(() => _typeParameters.UnionWith(added), () => _typeParameters.ExceptWith(added)))
        {
            Clauses(key, at, open, kind: null);
            Members(open, inner, frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name), subKind == "enum" ? key : null);
        }

        return close;
    }

    /// <summary>
    /// An extension named or not after <paramref name="head"/>, from <paramref name="at"/>: a type node - <c>extension</c>,
    /// where it has no name - whose members are declared to extend the type its <c>on</c> names; one that has no name, or a
    /// private one, its library's alone, its members with it.
    /// </summary>
    private int Extension(int start, int head, int at, int end, ScanFrame frame, List<string> marks)
    {
        string? name = null;

        if (_scan.IsName(at) && !_scan.Is(at, "on"))
        {
            name = _scan.Text(at);
            at = _scan.Next(at);
        }

        var typeParameters = _scan.Is(at, "<") ? TypeParameters(at, end) : [];

        if (_scan.Is(at, "<"))
        {
            at = _scan.AngleEnd(at, end);
        }

        if (!_scan.Is(at, "on"))
        {
            return _scan.Next(head);
        }

        var on = _scan.Next(at);
        var open = BodyOpen(on, end);

        if (open < 0)
        {
            return PassOver(head, _scan.StatementEnd(at, end));
        }

        var (inner, close) = _scan.Bounds(open, end);
        var named = name ?? "extension";
        var hidden = name is null || IsPrivate(name);
        var key = DeclareType(start, head, Math.Min(inner, _scan.Count - 1), frame, named, "extension", [], marks, signatureEnd: open, seenIn: hidden ? _library : null);
        var added = typeParameters.Where(_typeParameters.Add).ToList();
        var extended = ExtendedType(on, open);

        // What it extends and whether it is private are its members', read later on the stack, as its type parameters are.
        using (_walks.Holding(() => _typeParameters.UnionWith(added), () => _typeParameters.ExceptWith(added)))
        {
            TypeReferences(_scan, key, on, open);

            using (_walks.Holding(
                () => (_extending, _privateExtension) = (extended, hidden),
                () => (_extending, _privateExtension) = (null, false)))
            {
                Members(open, inner, frame.Inside(frame.Qualify(named), frame.Qualify(named), key, named), enumKey: null);
            }
        }

        return close;
    }

    /// <summary>
    /// An extension type named at <paramref name="at"/> (past <c>const</c>, where it is): a type node, its
    /// representation a field and its primary constructor a constructor of it, its <c>implements</c> its edges.
    /// </summary>
    private int ExtensionType(int start, int head, int at, int end, ScanFrame frame, List<string> marks)
    {
        var modifiers = new List<string>();

        if (_scan.Is(at, "const"))
        {
            modifiers.Add("const");
            at = _scan.Next(at);
        }

        if (!_scan.IsName(at))
        {
            return _scan.Next(head);
        }

        var name = _scan.Text(at);
        var nameLine = _scan[at].Line;
        var next = _scan.Next(at);
        var typeParameters = _scan.Is(next, "<") ? TypeParameters(next, end) : [];

        if (_scan.Is(next, "<"))
        {
            next = _scan.AngleEnd(next, end);
        }

        var constructor = Unnamed;

        if (_scan.Is(next, ".") && _scan.IsName(_scan.Next(next)))
        {
            constructor = _scan.Text(_scan.Next(next));
            next = _scan.Next(_scan.Next(next));
        }

        if (!_scan.Is(next, "(") || _scan.Match(next) is not (var close and >= 0))
        {
            return PassOver(head, _scan.StatementEnd(at, end));
        }

        var open = BodyOpen(_scan.Next(close), end);

        if (open < 0)
        {
            return PassOver(head, _scan.StatementEnd(at, end));
        }

        var (inner, past) = _scan.Bounds(open, end);
        var key = DeclareType(start, head, Math.Min(inner, _scan.Count - 1), frame, name, "extensionType", modifiers, marks, signatureEnd: open);
        var inside = frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name);
        var added = typeParameters.Where(_typeParameters.Add).ToList();

        using (_walks.Holding(() => _typeParameters.UnionWith(added), () => _typeParameters.ExceptWith(added)))
        {
            Clauses(key, _scan.Next(close), open, kind: null);

            // The representation: a field of its type, and the constructor that takes it.
            var representation = ParametersOf(_scan, next, close);

            foreach (var (field, type) in representation.Locals)
            {
                var fieldKey = _extract.Add(new ExtractNode(Id(inside.Qualify(field)), CodeNodeKinds.Member, field, inside.Qualify(field), nameLine, _scan[close].EndLine, _scan.Signature(next + 1, close))
                {
                    SubKind = "field",
                    Scope = inside.Scope,
                    Parent = key,
                    Modifiers = ["final"],
                    ValueType = type is "dynamic" ? null : type,
                    SeenIn = IsPrivate(field) ? _library : null,
                });

                foreach (var (typeStart, typeEnd) in representation.TypeSpans)
                {
                    TypeReferences(_scan, fieldKey, typeStart, typeEnd);
                }
            }

            _extract.Add(new ExtractNode(Id(inside.Qualify(constructor)), CodeNodeKinds.Member, constructor, inside.Qualify(constructor), nameLine, _scan[close].EndLine, _scan.Signature(at, close + 1))
            {
                SubKind = "constructor",
                Scope = inside.Scope,
                Parent = key,
                Modifiers = modifiers,
                MinArity = representation.Least,
                MaxArity = representation.Most,
                SeenIn = IsPrivate(constructor) ? _library : null,
                WithHolder = constructor == Unnamed,
            });

            Members(open, inner, inside, enumKey: null);
        }

        return past;
    }

    /// <summary>
    /// A <c>typedef</c> at <paramref name="head"/>: a type node over its statement - <c>typedef F = T;</c>, or the older
    /// <c>typedef R F(P);</c> - referencing what it names; one of a function type a function type the file names.
    /// </summary>
    private int Typedef(int start, int head, int end, ScanFrame frame, List<string> marks)
    {
        var (nameAt, aliased, stop) = TypedefHead(head, end);

        if (nameAt < 0)
        {
            return PassOver(head, stop);
        }

        var last = _scan.LastOf(stop);
        var aliasEnd = _scan.Is(last, ";") ? last : stop;
        var name = _scan.Text(nameAt);
        var typeParameters = _scan.Is(_scan.Next(nameAt), "<") ? TypeParameters(_scan.Next(nameAt), stop) : [];
        var key = DeclareType(start, head, last, frame, name, "typedef", [], marks, signatureEnd: aliasEnd);
        var added = typeParameters.Where(_typeParameters.Add).ToList();

        try
        {
            if (aliased >= 0)
            {
                TypeReferences(_scan, key, aliased + 1, aliasEnd);
            }
            else
            {
                TypeReferences(_scan, key, _scan.Next(head), nameAt);

                var parameters = ScanCalls.TopLevel(_scan, nameAt, stop, "(", DartTypes);

                if (parameters < stop && _scan.Match(parameters) is var close and > 0)
                {
                    foreach (var (typeStart, typeEnd) in ParametersOf(_scan, parameters, close).TypeSpans)
                    {
                        TypeReferences(_scan, key, typeStart, typeEnd);
                    }
                }
            }
        }
        finally
        {
            _typeParameters.ExceptWith(added);
        }

        return stop;
    }

    /// <summary>
    /// What a <c>typedef</c> at <paramref name="head"/> names: the index of its name - -1 where it names none - the index
    /// of the <c>=</c> of the newer form (<c>typedef F = T;</c>), -1 in the older (<c>typedef R F(P);</c>), and the index
    /// past its statement.
    /// </summary>
    private (int NameAt, int Aliased, int Stop) TypedefHead(int head, int end)
    {
        var stop = _scan.StatementEnd(head, end);
        var at = _scan.Next(head);

        if (_scan.IsName(at) && (_scan.Is(_scan.Next(at), "=") || (_scan.Is(_scan.Next(at), "<") && _scan.Is(_scan.AngleEnd(_scan.Next(at), stop), "="))))
        {
            return (at, _scan.Is(_scan.Next(at), "=") ? _scan.Next(at) : _scan.AngleEnd(_scan.Next(at), stop), stop);
        }

        // typedef R F<T>(P): the name before its parameters.
        var nameAt = _scan.Previous(ScanCalls.TopLevel(_scan, at, stop, "(", DartTypes));

        if (_scan.Is(nameAt, ">") && ScanCalls.TypeArgumentsStart(_scan, nameAt, DartTypes) is var less and >= 0)
        {
            nameAt = _scan.Previous(less);
        }

        return (_scan.IsName(nameAt) && nameAt >= at ? nameAt : -1, -1, stop);
    }

    /// <summary>
    /// A type node over the tokens from <paramref name="start"/> to <paramref name="last"/>, its signature the tokens from
    /// <paramref name="head"/> before <paramref name="signatureEnd"/>, what its annotations' arguments hold its own; answers
    /// its key.
    /// </summary>
    private QualifiedName DeclareType(int start, int head, int last, ScanFrame frame, string name, string subKind, List<string> modifiers, List<string> marks, int signatureEnd, QualifiedName? seenIn = null)
    {
        var key = _extract.Add(new ExtractNode(Id(frame.Qualify(name)), CodeNodeKinds.Type, name, frame.Qualify(name), _scan[start].Line, _scan[Math.Clamp(last, start, _scan.Count - 1)].EndLine, _scan.Signature(head, signatureEnd))
        {
            SubKind = subKind,
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = _scan.Is(signatureEnd, "{") ? _scan[signatureEnd].Line : null,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = [.. modifiers, .. marks],
            SeenIn = seenIn ?? (IsPrivate(name) ? _library : null),
            Unmade = subKind is "mixin" or "extension" || modifiers.Contains("abstract", StringComparer.Ordinal) || modifiers.Contains("sealed", StringComparer.Ordinal),
            Found = IsFound(start, head),
        });

        AnnotationArguments(start, head, key, frame.Owner);
        return key;
    }

    /// <summary>
    /// A type's clauses from <paramref name="at"/> to <paramref name="end"/>: <c>extends</c> an <c>inherits</c> edge,
    /// <c>with</c> a <c>mixesIn</c> edge each, <c>implements</c> an <c>implements</c> edge each and a mixin's <c>on</c> an
    /// <c>inherits</c> edge each - its body sees their members, and its <c>super</c> reaches them - each type's arguments
    /// referenced. <paramref name="kind"/> is what a type before any clause is: a class alias's base.
    /// </summary>
    private void Clauses(QualifiedName key, int at, int end, string? kind)
    {
        while (at < end)
        {
            if (_scan.Is(at, "extends") || _scan.Is(at, "on"))
            {
                kind = CodeEdgeKinds.Inherits;
            }
            else if (_scan.Is(at, "with"))
            {
                kind = CodeEdgeKinds.MixesIn;
            }
            else if (_scan.Is(at, "implements"))
            {
                kind = CodeEdgeKinds.Implements;
            }
            else if (kind is not null && _scan.IsName(at))
            {
                var (chain, past) = Chain(_scan, at, end);

                // Object, num, double and the rest of dart:core: no type the repository declares.
                if (!Builtins.Contains(chain!))
                {
                    Mention(key, kind, QualifiedName.Of(chain!), _scan[at].Line);
                }

                if (_scan.Is(past, "<"))
                {
                    var arguments = _scan.AngleEnd(past, end);
                    TypeReferences(_scan, key, past + 1, arguments - 1);
                    past = arguments;
                }

                at = past;
                continue;
            }

            at = _scan.Next(at);
        }
    }

    /// <summary>
    /// The members of the body <paramref name="open"/> opens, read in <paramref name="frame"/>, the type's own - an enum's
    /// values first, now - their walk on the stack, their bodies read once every member is declared.
    /// </summary>
    private void Members(int open, int inner, ScanFrame frame, QualifiedName? enumKey)
    {
        var at = enumKey is not null ? Values(open + 1, inner, frame, enumKey) : open + 1;
        List<Action>? outer = null;

        void Begin() => (outer, _bodies) = (_bodies, []);

        void End()
        {
            foreach (var body in _bodies!)
            {
                body();
            }

            _bodies = outer;
        }

        _walks.Walk(at, inner, next => Declaration(next, inner, frame), Begin, End);
    }

    /// <summary>
    /// An enum's values from <paramref name="at"/>, to the <c>;</c> that ends them or the body's end: each a constant of
    /// the enum's type, a call of the constructor it names with what its arguments call; answers where its members begin.
    /// </summary>
    private int Values(int at, int inner, ScanFrame frame, QualifiedName enumKey)
    {
        var stop = ScanCalls.TopLevel(_scan, at, inner, ";", DartTypes);

        foreach (var (pieceStart, pieceEnd) in ScanCalls.Split(_scan, at, stop, DartTypes))
        {
            var marks = new List<string>();
            var name = Annotations(_scan, pieceStart, pieceEnd, marks);

            if (!_scan.IsName(name))
            {
                continue;
            }

            var key = _extract.Add(new ExtractNode(Id(frame.Qualify(_scan.Text(name))), CodeNodeKinds.Member, _scan.Text(name), frame.Qualify(_scan.Text(name)), _scan[pieceStart].Line, _scan[_scan.LastOf(pieceEnd)].EndLine, ExtractText.Signature(_scan.Text(name)))
            {
                SubKind = "constant",
                Scope = frame.Scope,
                Parent = enumKey,
                Summary = ScanComments.Summary(_scan, pieceStart),
                Modifiers = marks,
                ValueType = frame.Owner,
                SeenIn = IsPrivate(_scan.Text(name)) ? _library : null,
            });

            AnnotationArguments(pieceStart, name, key, frame.Owner);
            var next = _scan.Next(name);

            if (_scan.Is(next, "<"))
            {
                next = _scan.AngleEnd(next, pieceEnd);
            }

            var constructor = Unnamed;

            if (_scan.Is(next, ".") && _scan.IsName(_scan.Next(next)))
            {
                constructor = _scan.Text(_scan.Next(next));
                next = _scan.Next(_scan.Next(next));
            }

            if (_scan.Is(next, "(") && next < pieceEnd)
            {
                var close = Math.Min(_scan.Bounds(next, pieceEnd).Inner, pieceEnd);
                _extract.Reference(key, CodeEdgeKinds.Calls, constructor, _scan[next].Line, ScanCalls.CallArity(_scan, next, close, DartCalls), new ExtractQualifier(CodeQualifierKinds.This));
                Calls(_text, next + 1, close, key, new Locals(), frame.Owner);
            }
        }

        return stop < inner ? stop + 1 : inner;
    }

    // ---- Members ----

    /// <summary>
    /// A member at <paramref name="at"/>, past its annotations: a constructor, a getter, a setter, an operator, a function
    /// or a method, or variables and fields.
    /// </summary>
    private int Member(int start, int at, int end, ScanFrame frame, List<string> marks)
    {
        var head = at;
        var modifiers = new List<string>();

        while (_scan.IsName(at) && MemberModifiers.Contains(_scan.Text(at)) && !IsDeclaredName(at))
        {
            modifiers.Add(_scan.Text(at));
            at = _scan.Next(at);
        }

        if (frame.Owner is { } owner && _scan.Is(at, owner) && _extending is null)
        {
            var next = _scan.Next(at);

            if (_scan.Is(next, "(") || (_scan.Is(next, ".") && _scan.IsName(_scan.Next(next)) && _scan.Is(_scan.Next(_scan.Next(next)), "(")))
            {
                return Constructor(start, head, at, end, frame, marks, modifiers);
            }
        }

        for (var index = at; index < end;)
        {
            var next = _scan.Next(index);

            if (_scan.Is(index, "get") && _scan.IsName(next) && !IsDeclaredName(index))
            {
                return Callable(start, head, at, next, end, frame, marks, modifiers, "getter");
            }

            if (_scan.Is(index, "set") && _scan.IsName(next) && _scan.Is(_scan.Next(next), "("))
            {
                return Callable(start, head, at, next, end, frame, marks, modifiers, "setter");
            }

            if (_scan.Is(index, "operator") && IsOperatorSymbol(next, end))
            {
                return Callable(start, head, at, index, end, frame, marks, modifiers, "operator");
            }

            if (_scan.Is(index, "Function") && _scan.Is(next, "("))
            {
                index = _scan.Past(next);
                continue;
            }

            // Any name but a reserved word's may be a function's or a method's: of, show, get, on among them.
            if (_scan.IsName(index) && !Reserved.Contains(_scan.Text(index)) && !_scan.Is(index, "Function")
                && (_scan.Is(next, "(") || (_scan.Is(next, "<") && _scan.Is(_scan.AngleEnd(next, end), "("))))
            {
                return Callable(start, head, at, index, end, frame, marks, modifiers, frame.Owner is null ? "function" : "method");
            }

            if (_scan.Is(index, "<"))
            {
                index = _scan.AngleEnd(index, end);
                continue;
            }

            if (_scan.Is(index, "("))
            {
                // A record type.
                index = _scan.Past(index);
                continue;
            }

            if (_scan.Is(index, "=") || _scan.Is(index, ";") || _scan.Is(index, ","))
            {
                return Variables(start, head, at, end, frame, marks, modifiers);
            }

            if (_scan.Is(index, "{") || _scan.Is(index, "}") || _scan.Is(index, "=>") || !(_scan.IsName(index) || _scan.Is(index, "?") || _scan.Is(index, ".")))
            {
                // No declaration: what stands here is passed over to the statement's end.
                return PassOver(head, Math.Max(_scan.StatementEnd(head, end), index));
            }

            index = next;
        }

        return PassOver(head, end);
    }

    /// <summary>Whether an operator's symbol begins at <paramref name="at"/>: one to three punctuators - a bracket's pair among them - and its parameters after.</summary>
    private bool IsOperatorSymbol(int at, int end)
    {
        var parameters = ScanCalls.TopLevel(_scan, at, end, "(", null);
        var symbol = _scan.Code(at, parameters).ToList();

        return parameters < end && symbol.Count is > 0 and <= 3 && symbol.All(index => _scan[index].Kind == ScanTokenKind.Punctuation);
    }

    /// <summary>Whether the word at <paramref name="at"/> is the name a declaration declares, not one of its modifiers: what follows it ends a name.</summary>
    private bool IsDeclaredName(int at)
        => _scan.Next(at) is var next && (_scan.Is(next, "(") || _scan.Is(next, "=") || _scan.Is(next, ";") || _scan.Is(next, ",") || _scan.Is(next, "=>") || _scan.Is(next, "{") || _scan.Is(next, "<"));

    /// <summary>
    /// A function, a method, a getter, a setter or an operator, its name at <paramref name="nameAt"/> - an operator's
    /// <c>operator</c> - its type from <paramref name="typeStart"/>: a member node over its head and body, what its
    /// signature names, the member it overrides, and what its body calls.
    /// </summary>
    private int Callable(int start, int head, int typeStart, int nameAt, int end, ScanFrame frame, List<string> marks, List<string> modifiers, string subKind)
    {
        var name = _scan.Text(nameAt);
        var at = _scan.Next(nameAt);

        // Where its type ends: before get, set or operator, else before its name.
        var typeEnd = subKind is "getter" or "setter" ? _scan.Previous(nameAt) : nameAt;

        if (subKind == "operator")
        {
            var symbol = ScanCalls.TopLevel(_scan, at, end, "(", null);
            name = "operator" + string.Concat(_scan.Code(at, symbol).Select(index => _scan.Text(index)));
            at = symbol;
        }
        else if (subKind == "setter")
        {
            name += "=";
        }

        var typeParameters = _scan.Is(at, "<") ? TypeParameters(at, end) : [];

        if (_scan.Is(at, "<"))
        {
            at = _scan.AngleEnd(at, end);
        }

        Parameters parameters;
        int signatureEnd;

        if (subKind == "getter")
        {
            parameters = new Parameters(null, null, [], new Dictionary<string, string?>(), new HashSet<string>(), []);
            signatureEnd = at;
        }
        else if (_scan.Is(at, "(") && _scan.Match(at) is var close and > 0)
        {
            parameters = ParametersOf(_scan, at, close);
            signatureEnd = close + 1;
        }
        else
        {
            return PassOver(head, _scan.StatementEnd(head, end));
        }

        var (body, last) = Body(_scan, signatureEnd, end);

        if (last < 0)
        {
            return PassOver(head, Math.Max(_scan.StatementEnd(head, end), signatureEnd));
        }

        var qualified = frame.Qualify(name);
        var instance = !modifiers.Contains("static", StringComparer.Ordinal);
        var prototype = body < 0;
        var named = modifiers.Where(Modifying.Contains).Distinct(StringComparer.Ordinal).ToList();

        if (prototype && frame.Owner is not null && !named.Contains("external", StringComparer.Ordinal) && !named.Contains("abstract", StringComparer.Ordinal))
        {
            named.Add("abstract");
        }

        if (body >= 0 && _scan.Next(signatureEnd - 1) is var after && (_scan.Is(after, "async") || _scan.Is(after, "sync")))
        {
            named.Add(_scan.Is(_scan.Next(after), "*") ? $"{_scan.Text(after)}*" : _scan.Text(after));
        }

        var top = frame.Owner is null && subKind == "function";
        var executable = top && name == Executable && !_part && CodeGraphIds.FileName(_path) == Configuration;

        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[start].Line, _scan[last].EndLine, _scan.Signature(head, body >= 0 ? body : last))
        {
            SubKind = executable ? CodeSubKinds.Fixture : subKind,
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = body >= 0 ? _scan[body].Line : null,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = [.. named, .. marks],
            MinArity = parameters.Least,
            MaxArity = parameters.Most,
            Prototype = prototype,
            ValueType = subKind == "getter" && TypeKey(_scan, typeStart, typeEnd) is { } type and not "dynamic" ? type : null,
            Extends = instance ? _extending : null,
            SeenIn = IsPrivate(name) || (_extending is not null && _privateExtension) ? _library : null,

            // What overrides a member of a library's - a widget's build, a state's initState and dispose - is called by that
            // library on whatever is made, as Dart calls an operator and some members of its own.
            WithHolder = frame.Owner is not null && instance && (subKind == "operator" || CalledByDart.Contains(name) || marks.Contains(Override, StringComparer.Ordinal)),

            // What marks main is read for what it names: main is the program's own.
            Found = !(top && name == Main) && IsFound(start, head),
        });

        if (executable)
        {
            // Given to each of the tests Flutter runs it around, and nothing else of the file is.
            _extract.Import(new ExtractImport(CodeImportForms.Directory, _library.Whole(), _scan[start].Line) { Serves = CodeQualifierKinds.Fixture });
        }

        if (_suite && IsMain(key))
        {
            Suite(key);
        }

        var added = typeParameters.Where(_typeParameters.Add).ToList();

        try
        {
            // What its signature names: its return type, and its parameters' types.
            TypeReferences(_scan, key, typeStart, typeEnd);

            foreach (var (spanStart, spanEnd) in parameters.TypeSpans)
            {
                TypeReferences(_scan, key, spanStart, spanEnd);
            }
        }
        finally
        {
            _typeParameters.ExceptWith(added);
        }

        Overriding(key, name, nameAt, marks);
        AnnotationArguments(start, head, key, frame.Owner);
        Signed(parameters, key, frame.Owner);

        if (body >= 0)
        {
            ReadBody(body, last, key, parameters, frame, typeParameters);
        }

        return last + 1;
    }

    /// <summary>
    /// A constructor named at <paramref name="at"/> - its type's name, and <c>.name</c> where it has one: a member node
    /// named <c>new</c> or that name, what its initializers and body call, and the constructor a redirecting one names.
    /// </summary>
    private int Constructor(int start, int head, int at, int end, ScanFrame frame, List<string> marks, List<string> modifiers)
    {
        var name = Unnamed;
        var next = _scan.Next(at);

        if (_scan.Is(next, "."))
        {
            name = _scan.Text(_scan.Next(next));
            next = _scan.Next(_scan.Next(next));
        }

        if (!_scan.Is(next, "(") || _scan.Match(next) is not (var close and > 0))
        {
            return PassOver(head, _scan.StatementEnd(head, end));
        }

        var parameters = ParametersOf(_scan, next, close);
        var after = _scan.Next(close);
        var initializers = -1;
        var redirect = -1;

        if (_scan.Is(after, ":"))
        {
            initializers = after;
            after = ScanCalls.TopLevel(_scan, after, end, "{", DartTypes, index => !_scan.Is(index, "{") || IsCollection(index));
            after = Math.Min(after, ScanCalls.TopLevel(_scan, initializers, end, ";", DartTypes));
            after = Math.Min(after, ScanCalls.TopLevel(_scan, initializers, end, "=>", DartTypes));
        }
        else if (_scan.Is(after, "="))
        {
            redirect = after;
        }

        int body;
        int last;

        if (redirect >= 0)
        {
            body = -1;
            last = _scan.LastOf(_scan.StatementEnd(redirect, end));
        }
        else if (_scan.Is(after, "{"))
        {
            body = after;
            last = Math.Min(_scan.Bounds(after, end).Inner, _scan.Count - 1);
        }
        else if (_scan.Is(after, "=>"))
        {
            body = after;
            last = _scan.LastOf(ArrowEnd(_scan, after, end));
        }
        else
        {
            body = -1;
            last = _scan.Is(after, ";") ? after : _scan.LastOf(_scan.StatementEnd(close, end));
        }

        var qualified = frame.Qualify(name);
        var named = modifiers.Where(Modifying.Contains).Distinct(StringComparer.Ordinal).ToList();

        if (redirect >= 0 || (initializers >= 0 && _scan.Is(_scan.Next(initializers), "this")))
        {
            named.Add("redirecting");
        }

        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[start].Line, _scan[last].EndLine, _scan.Signature(head, initializers >= 0 ? initializers : body >= 0 ? body : redirect >= 0 ? redirect : last))
        {
            SubKind = "constructor",
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = body >= 0 ? _scan[body].Line : null,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = [.. named, .. marks],
            MinArity = parameters.Least,
            MaxArity = parameters.Most,
            Prototype = named.Contains("external", StringComparer.Ordinal),
            SeenIn = IsPrivate(name) ? _library : null,

            // A named one is called by its name alone, and the unnamed one by what makes its type, a type built on it too.
            WithHolder = name == Unnamed,
            Found = IsFound(start, head),
        });

        foreach (var (spanStart, spanEnd) in parameters.TypeSpans)
        {
            TypeReferences(_scan, key, spanStart, spanEnd);
        }

        AnnotationArguments(start, head, key, frame.Owner);
        Signed(parameters, key, frame.Owner);

        if (redirect >= 0)
        {
            Redirect(key, _scan.Next(redirect), last);
            return last + 1;
        }

        var initialized = initializers;
        var typeParameters = _typeParameters.ToList();

        void Read()
        {
            var locals = new Locals(parameters);
            var added = typeParameters.Where(_typeParameters.Add).ToList();

            try
            {
                if (initialized >= 0)
                {
                    Calls(_text, initialized + 1, body >= 0 ? body : last + 1, key, locals, frame.Owner);
                }

                if (body >= 0)
                {
                    Calls(_text, body + 1, last, key, locals, frame.Owner);
                }
            }
            finally
            {
                _typeParameters.ExceptWith(added);
            }
        }

        Defer(Read);
        return last + 1;
    }

    /// <summary>What each of <paramref name="parameters"/>' annotations and default holds, as code of the node of <paramref name="key"/>: <c>{String name = 'x'}</c>, <c>@Default(1) int n</c>.</summary>
    private void Signed(Parameters parameters, QualifiedName key, string? owner)
    {
        foreach (var (start, annotated, written, end) in parameters.Written)
        {
            AnnotationArguments(start, annotated, key, owner);

            if (written >= 0)
            {
                Calls(_text, written + 1, end, key, new Locals(), owner);
            }
        }
    }

    /// <summary>The constructor a redirecting factory names from <paramref name="at"/>: <c>= Other;</c> instantiates it, <c>= Other.named;</c> calls that one.</summary>
    private void Redirect(QualifiedName key, int at, int last)
    {
        var (names, _) = ChainAt(_scan, at, last + 1);

        if (names.Count == 0)
        {
            return;
        }

        var written = names.Select(index => _scan.Text(index)).ToList();
        var line = _scan[names[0]].Line;

        if (written.Count > 1 && !IsTypeName(written[^1]))
        {
            _extract.Reference(key, CodeEdgeKinds.Calls, written[^1], line, qualifier: Qualifier(string.Join('.', written[..^1])));
        }
        else
        {
            Mention(key, CodeEdgeKinds.Instantiates, QualifiedName.Of(string.Join('.', written)), line);
        }
    }

    /// <summary>
    /// The variables or fields a declaration from <paramref name="typeStart"/> declares: each a member node of the type
    /// written before the first - or, where none is, the type its initializer makes - what its initializer calls.
    /// </summary>
    private int Variables(int start, int head, int typeStart, int end, ScanFrame frame, List<string> marks, List<string> modifiers)
    {
        var stop = _scan.StatementEnd(head, end);
        var last = _scan.LastOf(stop);
        var pieces = ScanCalls.Split(_scan, typeStart, _scan.Is(last, ";") ? last : stop, DartTypes);

        if (pieces.Count == 0)
        {
            return PassOver(head, stop);
        }

        var (firstStart, firstEnd) = pieces[0];
        var firstAssign = ScanCalls.TopLevel(_scan, firstStart, firstEnd, "=", DartTypes);
        var firstName = _scan.Previous(firstAssign);

        if (!_scan.IsName(firstName) || firstName < typeStart)
        {
            return PassOver(head, stop);
        }

        var typeEnd = firstName;
        var declaredType = TypeKey(_scan, typeStart, typeEnd);
        var function = IsFunctionType(typeStart, typeEnd);
        var named = modifiers.Where(Modifying.Contains).Distinct(StringComparer.Ordinal).ToList();
        var constant = modifiers.Contains("const", StringComparer.Ordinal);
        var subKind = constant ? "constant" : frame.Owner is not null ? "field" : "variable";

        foreach (var (pieceStart, pieceEnd) in pieces)
        {
            var assign = ScanCalls.TopLevel(_scan, pieceStart, pieceEnd, "=", DartTypes);
            var nameAt = pieceStart == firstStart ? firstName : _scan.Previous(assign);

            if (!_scan.IsName(nameAt) || nameAt < pieceStart)
            {
                continue;
            }

            var name = _scan.Text(nameAt);
            var qualified = frame.Qualify(name);
            var valueType = declaredType is "dynamic" ? null : declaredType ?? (assign < pieceEnd ? InitializerType(_scan, _scan.Next(assign), pieceEnd) : null);

            var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[start].Line, _scan[last].EndLine, ExtractText.Signature(ExtractText.Flat($"{_scan.Spelled(head, typeEnd)} {name}")))
            {
                SubKind = subKind,
                Scope = frame.Scope,
                Parent = frame.Parent,
                Summary = ScanComments.Summary(_scan, start),
                Modifiers = [.. named, .. marks],
                ValueType = valueType,
                WithHolder = frame.Owner is not null && assign < pieceEnd && !modifiers.Contains("static", StringComparer.Ordinal) && !modifiers.Contains("late", StringComparer.Ordinal),
                Extends = frame.Owner is not null && _extending is not null && !modifiers.Contains("static", StringComparer.Ordinal) ? _extending : null,
                SeenIn = IsPrivate(name) || (_extending is not null && _privateExtension) ? _library : null,
            });

            if (function)
            {
                if (frame.Owner is { } owner)
                {
                    (_functionFields.TryGetValue(owner, out var fields) ? fields : _functionFields[owner] = new(StringComparer.Ordinal)).Add(name);
                }
                else
                {
                    _functionValues.Add(name);
                }
            }

            TypeReferences(_scan, key, typeStart, typeEnd);
            Overriding(key, name, nameAt, marks);

            // The declaration's annotations are its first variable's.
            if (pieceStart == firstStart)
            {
                AnnotationArguments(start, head, key, frame.Owner);
            }

            if (assign < pieceEnd)
            {
                Calls(_text, assign + 1, pieceEnd, key, new Locals(), frame.Owner);
            }
        }

        return stop;
    }

    /// <summary>
    /// An <c>overrides</c> edge from the member of <paramref name="key"/>, named at <paramref name="nameAt"/>, to the one
    /// of its name its bases declare, where it is marked <c>@override</c>: a method's, an operator's, a getter's and a
    /// setter's, and a field's, which overrides a getter of its name as well.
    /// </summary>
    private void Overriding(QualifiedName key, string name, int nameAt, List<string> marks)
    {
        if (marks.Contains(Override, StringComparer.Ordinal))
        {
            _extract.Reference(key, CodeEdgeKinds.Overrides, name, _scan[nameAt].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.Base));
        }
    }

    /// <summary>
    /// The body of a callable at <paramref name="body"/> - a block or an arrow - to <paramref name="last"/>: what it calls,
    /// its parameters its locals; read once its type's every member is declared.
    /// </summary>
    private void ReadBody(int body, int last, QualifiedName key, Parameters parameters, ScanFrame frame, IReadOnlyList<string> own)
    {
        var typeParameters = _typeParameters.Concat(own).ToList();

        void Read()
        {
            var added = typeParameters.Where(_typeParameters.Add).ToList();

            try
            {
                Calls(_text, body + 1, last, key, new Locals(parameters), frame.Owner);
            }
            finally
            {
                _typeParameters.ExceptWith(added);
            }
        }

        Defer(Read);
    }

    /// <summary>Reads <paramref name="read"/> once the type being read has every member declared; now, outside one.</summary>
    private void Defer(Action read)
    {
        if (_bodies is not null)
        {
            _bodies.Add(read);
        }
        else
        {
            read();
        }
    }

    /// <summary>
    /// A callable's body after its signature, which ends before <paramref name="signatureEnd"/>: past <c>async</c>,
    /// <c>async*</c> or <c>sync*</c>, a block, an arrow to its <c>;</c>, or a <c>;</c> alone - the body's first index, or
    /// -1 where there is none, and its last; -1 twice where none of these follows.
    /// </summary>
    private static (int Body, int Last) Body(ScannedText scan, int signatureEnd, int end)
    {
        var at = signatureEnd < scan.Count && scan[signatureEnd].Kind != ScanTokenKind.Directive ? signatureEnd : scan.Next(signatureEnd - 1);

        if (scan.Is(at, "async"))
        {
            at = scan.Next(at);

            if (scan.Is(at, "*"))
            {
                at = scan.Next(at);
            }
        }
        else if (scan.Is(at, "sync") && scan.Is(scan.Next(at), "*"))
        {
            at = scan.Next(scan.Next(at));
        }

        if (scan.Is(at, "{"))
        {
            return (at, Math.Min(scan.Bounds(at, end).Inner, scan.Count - 1));
        }

        if (scan.Is(at, "=>"))
        {
            return (at, scan.LastOf(ArrowEnd(scan, at, end)));
        }

        return scan.Is(at, ";") ? (-1, at) : (-1, -1);
    }

    /// <summary>The index past an arrow's expression at <paramref name="arrow"/>: past its <c>;</c>, or at the bracket that closes what holds it.</summary>
    private static int ArrowEnd(ScannedText scan, int arrow, int end)
    {
        for (var at = arrow + 1; at < end && at < scan.Count; at++)
        {
            if (scan.Opens(at))
            {
                at = Math.Min(scan.Past(at), end) - 1;
            }
            else if (scan.Is(at, ";"))
            {
                return at + 1;
            }
            else if (scan.Is(at, ")") || scan.Is(at, "]") || scan.Is(at, "}"))
            {
                return at;
            }
        }

        return Math.Min(end, scan.Count);
    }

    /// <summary>The index of the <c>{</c> that opens a type's body from <paramref name="at"/>, past its clauses; -1 where a <c>;</c> comes first.</summary>
    private int BodyOpen(int at, int end)
    {
        for (; at < end && at < _scan.Count; at++)
        {
            if (_scan.Is(at, "{"))
            {
                return at;
            }

            if (_scan.Is(at, ";") || _scan.Is(at, "}"))
            {
                return -1;
            }

            if (_scan.Is(at, "(") || _scan.Is(at, "["))
            {
                at = _scan.Bounds(at, end).Past - 1;
            }
            else if (_scan.Is(at, "<"))
            {
                at = _scan.AngleEnd(at, end) - 1;
            }
        }

        return -1;
    }

    /// <summary>Whether the brace at <paramref name="at"/> in an initializer list is a collection's - a map's or a set's - and no body: what comes before it is no part of a list's end.</summary>
    private bool IsCollection(int at) => IsCollection(_scan, at);

    /// <summary>
    /// Whether the brace at <paramref name="at"/> is a collection's - a map's or a set's - and no body nor block: what comes
    /// before it begins a value.
    /// </summary>
    private static bool IsCollection(ScannedText scan, int at)
        => scan.Previous(at) is var before && (scan.Is(before, "=") || scan.Is(before, "(") || scan.Is(before, ",") || scan.Is(before, ":") || scan.Is(before, ">") || scan.Is(before, "const")
            || scan.Is(before, "=>") || scan.Is(before, "[") || scan.Is(before, "?") || scan.Is(before, "??") || scan.Is(before, "return") || scan.Is(before, "yield") || scan.Is(before, "await")
            || scan.Is(before, "...") || scan.Is(before, "...?") || scan.Is(before, "in"));

    /// <summary>The names of the type parameters the list at <paramref name="less"/> declares.</summary>
    private List<string> TypeParameters(int less, int end)
    {
        var past = _scan.AngleEnd(less, end);

        return [.. ScanCalls.Split(_scan, less + 1, past - 1, DartTypes)
            .Select(piece => _scan.Code(piece.Start, piece.End).FirstOrDefault(index => _scan.IsName(index) && !_scan.Is(index, "covariant"), -1))
            .Where(index => index >= 0)
            .Select(index => _scan.Text(index))];
    }

    // ---- Parameters ----

    /// <summary>
    /// A callable's parameters: how many a call gives - its required positional and named ones the fewest - the spans of
    /// their types, the names each binds, and where each is written: its start, the end of its annotations, its default's
    /// <c>=</c> or <c>:</c> (-1 where it has none) and its end, what its annotations and its default hold read from there.
    /// </summary>
    private sealed record Parameters(int? Least, int? Most, IReadOnlyList<(int Start, int End)> TypeSpans, IReadOnlyDictionary<string, string?> Locals, IReadOnlySet<string> Functions, IReadOnlyList<(int Start, int Annotated, int Default, int End)> Written);

    /// <summary>
    /// The parameters between the parentheses at <paramref name="open"/> and <paramref name="close"/>: positional ones, then
    /// <c>[...]</c> optional ones or <c>{...}</c> named ones, each with its type, its default and its modifiers; an
    /// initializing one (<c>this.x</c>, <c>super.x</c>) binds no name of its own, the field's being the one it names.
    /// </summary>
    private static Parameters ParametersOf(ScannedText scan, int open, int close)
    {
        var least = 0;
        var most = 0;
        var spans = new List<(int, int)>();
        var locals = new Dictionary<string, string?>(StringComparer.Ordinal);
        var functions = new HashSet<string>(StringComparer.Ordinal);
        var written = new List<(int, int, int, int)>();

        void One(int start, int end, bool optional, bool named)
        {
            var at = Annotations(scan, start, end, null);

            if (at >= end)
            {
                return;
            }

            var annotated = at;

            var required = false;

            while (scan.IsName(at) && ParameterModifiers.Contains(scan.Text(at)) && scan.Next(at) < end && scan.IsName(scan.Next(at)))
            {
                required |= scan.Is(at, "required");
                at = scan.Next(at);
            }

            most++;
            least += (named && required) || (!optional && !named) ? 1 : 0;

            var stop = Math.Min(ScanCalls.TopLevel(scan, at, end, "=", DartTypes), ScanCalls.TopLevel(scan, at, end, ":", DartTypes));
            written.Add((start, annotated, stop < end ? stop : -1, end));

            if ((scan.Is(at, "this") || scan.Is(at, "super")) && scan.Is(scan.Next(at), "."))
            {
                return;
            }

            var name = -1;
            var function = false;

            for (var index = at; index < stop; index++)
            {
                if (scan.Is(index, "<"))
                {
                    index = scan.AngleEnd(index, stop) - 1;
                }
                else if (scan.Opens(index))
                {
                    // A parameter written as a function - int compare(int a, int b) - is a function value.
                    function |= name >= 0 && scan.Is(index, "(") && scan.Previous(index) == name;
                    index = Math.Min(scan.Past(index), stop) - 1;
                }
                else if (scan.IsName(index) && !scan.Is(index, "Function"))
                {
                    name = index;
                }
            }

            if (name < 0)
            {
                return;
            }

            spans.Add((at, name));
            var text = scan.Text(name);
            locals[text] = function ? null : TypeKey(scan, at, name);

            if (function || IsFunctionType(scan, at, name))
            {
                functions.Add(text);
            }
        }

        foreach (var (start, end) in ScanCalls.Split(scan, open + 1, close, DartTypes))
        {
            if (scan.Is(start, "[") || scan.Is(start, "{"))
            {
                var inner = Math.Min(scan.Bounds(start, end).Inner, end);

                foreach (var (subStart, subEnd) in ScanCalls.Split(scan, start + 1, inner, DartTypes))
                {
                    One(subStart, subEnd, optional: true, named: scan.Is(start, "{"));
                }
            }
            else
            {
                One(start, end, optional: false, named: false);
            }
        }

        return new Parameters(least, most, spans, locals, functions, written);
    }

    // ---- What a body calls ----

    /// <summary>The names a body binds: each local's and parameter's type where the code says one, those that are function values, and its local functions.</summary>
    private sealed class Locals
    {
        public Locals()
        {
        }

        public Locals(Parameters parameters) => Add(parameters);

        public Dictionary<string, string?> Types { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Functions { get; } = new(StringComparer.Ordinal);

        public HashSet<string> LocalFunctions { get; } = new(StringComparer.Ordinal);

        public void Add(Parameters parameters)
        {
            foreach (var (name, type) in parameters.Locals)
            {
                Types[name] = type;
            }

            Functions.UnionWith(parameters.Functions);
        }
    }

    /// <summary>
    /// Each call the tokens of <paramref name="text"/> from <paramref name="from"/> to <paramref name="to"/> make, from the
    /// node of <paramref name="key"/>: a reference by its name and arity, qualified by its receiver where the code says -
    /// a member's, a cascade's target, a constructor's type - and what it cannot bind marked dynamic. A string's
    /// interpolations are read as text of their own, a test framework's test calls as nodes of their own, and a pattern's
    /// types as what it references. <paramref name="owner"/> is the type whose members the body sees.
    /// </summary>
    /// <remarks>
    /// The code a run holds that is read as code of its own - an interpolation's, a test call's - is a run on a stack of
    /// the reading's own (<see cref="CodeRun"/>), read before the run it stands in goes on: in the order the text writes it,
    /// and never a call into the reading, so no nesting of them reaches past its stack.
    /// </remarks>
    private void Calls(InterpolatedText text, int from, int to, QualifiedName key, Locals locals, string? owner)
    {
        var runs = new Stack<CodeRun>();
        runs.Push(new CodeRun(text, from, to, key, locals));

        while (runs.TryPeek(out var run))
        {
            if (run.At >= run.To || run.At >= run.Text.Scan.Count)
            {
                runs.Pop();
                continue;
            }

            run.At = CallAt(run, owner, runs) + 1;
        }
    }

    /// <summary>
    /// One run of code <see cref="Calls"/> reads (<see cref="ScanRun{TKey, TLocals}"/>), with what it reads in a way of
    /// its own where it reaches it, each by where it begins and with where it ends: the types a closure's or a local
    /// function's parameters are written with, and the patterns a switch expression's arms match by.
    /// </summary>
    private sealed class CodeRun : ScanRun<QualifiedName, Locals>
    {
        /// <summary>A run of <paramref name="text"/> from <paramref name="from"/> to <paramref name="to"/>.</summary>
        public CodeRun(InterpolatedText text, int from, int to, QualifiedName key, Locals locals)
            : base(text, from, to, key, locals)
        {
        }

        /// <summary>A run of the whole of the text <paramref name="scanned"/> scans, once it is reached.</summary>
        public CodeRun(Func<InterpolatedText> scanned, QualifiedName key, Locals locals)
            : base(scanned, key, locals)
        {
        }

        public Dictionary<int, int> Typed { get; } = [];

        public Dictionary<int, int> Arms { get; } = [];

        /// <summary>
        /// Whether its code says a test's description, in which a call makes no test: a test's name is its description, written
        /// whole, so no text is part of two names, however they nest.
        /// </summary>
        public bool Describes { get; init; }

        /// <summary>Where the loop it stands in, or last stood in, ends: what it makes before that it may make many times.</summary>
        public int LoopEnd { get; set; }

        /// <summary>Where the local function it stands in, or last stood in, ends: what it makes before that is made where that is called.</summary>
        public int LocalEnd { get; set; }
    }

    /// <summary>
    /// Reads the token where <paramref name="run"/> stands, as <see cref="Calls"/> reads each, stacking on
    /// <paramref name="runs"/> the code it holds that is read as code of its own; answers the index of the last token it
    /// read, the run going on past it.
    /// </summary>
    private int CallAt(CodeRun run, string? owner, Stack<CodeRun> runs)
    {
        var text = run.Text;
        var scan = text.Scan;
        var at = run.At;
        var to = run.To;
        var key = run.Key;
        var locals = run.Locals;
        var typed = run.Typed;
        var arms = run.Arms;

        if (arms.Remove(at, out var armEnd))
        {
            Pattern(text, at, armEnd, key, locals, matching: true);
            return Math.Max(at, armEnd - 1);
        }

        if (typed.Remove(at, out var typeEnd))
        {
            TypeReferences(scan, key, at, typeEnd);
            return Math.Max(at, typeEnd - 1);
        }

        var token = scan[at];

        if (token.Kind == ScanTokenKind.Text)
        {
            // The literal's constant parts - an interpolation's holes are code, read as code - are its data.
            Literal(text, at, key);

            // Each run of code it holds read in turn, the first on top, before the run goes on.
            if (text.Interpolations.TryGetValue(token.Start, out var spans))
            {
                for (var index = spans.Count - 1; index >= 0; index--)
                {
                    var (spanStart, spanEnd) = spans[index];
                    runs.Push(new CodeRun(() => DartLexer.Scan(scan.Source, spanStart, spanEnd, text.Lines, text.Closes), key, locals) { Describes = run.Describes });
                }
            }

            return at;
        }

        if (token.Kind != ScanTokenKind.Name)
        {
            if (scan.Is(at, "(") && scan.Match(at) is var close and > 0 && OpensClosure(scan, at, close))
            {
                Parameterized(scan, at, close, locals, typed);

                // A closure kept - in a variable, or handed back - runs where it is called, as a local function does: what it
                // makes is made there. One in another ends before that does.
                var before = scan.Previous(at);

                if (_testFile && at >= run.LocalEnd && before >= 0 && (scan.Is(before, "=") || (scan.IsName(before) && scan.Text(before) == "return")))
                {
                    run.LocalEnd = Body(scan, close + 1, to).Last;
                }
            }
            else if (scan.Is(at, "{") && IsSwitchExpression(scan, at))
            {
                foreach (var (armStart, armStop) in ScanCalls.Split(scan, at + 1, scan.CloseOf(at), DartTypes))
                {
                    arms[armStart] = PatternEnd(scan, armStart, armStop);
                }
            }
            else if (scan.Is(at, "<") && ScanCalls.TypeArgumentsAt(scan, at, DartTypes) is var listed and >= 0)
            {
                // A call's or a literal's type arguments name types: generic<Model>(x), <Item>[], const <String, int>{}.
                TypeReferences(scan, key, at + 1, listed - 1);
                at = listed - 1;
            }

            return at;
        }

        var word = scan.Text(at);
        var line = token.Line;

        if (_testFile && word is "for" or "while" or "do")
        {
            Loop(run, word);
        }

        if (word is "catch" && scan.Is(scan.Next(at), "(") && scan.Match(scan.Next(at)) is var caught and > 0)
        {
            Caught(scan, at, caught, locals);
            return caught;
        }

        if (word is "case")
        {
            var stop = PatternEnd(scan, scan.Next(at), to);
            Pattern(text, scan.Next(at), stop, key, locals, matching: true);
            return stop - 1;
        }

        if (word is "var" or "final" && scan.Next(at) is var bracket && scan.Opens(bracket))
        {
            var past = scan.Past(bracket);

            // A record's type a local is declared with - final (int, String) pair - or a declaration's pattern:
            // var (a, b) = pair, final [first, ...] = items, for (final (key, value) in pairs).
            if (scan.Is(bracket, "(") && scan.IsName(past) && !Reserved.Contains(scan.Text(past)) && past < to)
            {
                TypeReferences(scan, key, bracket, past);
                locals.Types[scan.Text(past)] = null;
                at = past;
            }
            else
            {
                Pattern(text, bracket, past, key, locals, matching: false);
                at = past - 1;
            }

            return at;
        }

        // What a cast or a test names after as, is or is! is a type: o as Model, o is! Model.
        if (word is "as" or "is" && !IsMember(scan, scan.Previous(at)) && (scan.Is(scan.Next(at), "!") ? scan.Next(scan.Next(at)) : scan.Next(at)) is var cast
            && TypeAfter(scan, cast) is var castEnd && castEnd > cast)
        {
            TypeReferences(scan, key, cast, castEnd);
            return castEnd - 1;
        }

        if (word is "new" or "const" && Instantiated(scan, at, key) is var made and > 0)
        {
            return made - 1;
        }

        if (word is "super" or "this" && scan.Is(scan.Next(at), "(") && !IsMember(scan, scan.Previous(at)))
        {
            var open = scan.Next(at);
            _extract.Reference(key, CodeEdgeKinds.Calls, Unnamed, line, ScanCalls.CallArity(scan, open, scan.CloseOf(open), DartCalls),
                new ExtractQualifier(word == "super" ? CodeQualifierKinds.Base : CodeQualifierKinds.This));
            return at;
        }

        // A declaration's type - Shape s = make(), (Item item) =>, Widget helper() {} - names types, no value the code
        // reads: its references, and the reading goes on at the name it declares.
        if (DeclaredType(scan, at) is var declarator and >= 0 && declarator < to)
        {
            TypeReferences(scan, key, at, declarator);
            return declarator - 1;
        }

        Local(scan, at, locals);

        if (ScanCalls.At(scan, at, IsMember(scan, scan.Previous(at)) ? DartMemberCalls : DartCalls) is not { } call)
        {
            Used(scan, at, key, locals, word, line);
            return at;
        }

        var previous = scan.Previous(at);
        var member = IsMember(scan, previous);

        if (!member && (scan.Is(previous, "var") || scan.Is(previous, "final")))
        {
            // A declaration's object pattern: var Point(:x, :y) = p.
            Pattern(text, at, call.Close + 1, key, locals, matching: false);
            return call.Close;
        }

        if (!member && IsLocalFunction(scan, previous, call))
        {
            // Its parameters are read as a closure's are: their types references, their defaults the body's code.
            locals.LocalFunctions.Add(word);
            Parameterized(scan, call.Open, call.Close, locals, typed);

            // One in another ends before that does, so a stretch of code is passed over once, however they nest.
            if (_testFile && at >= run.LocalEnd)
            {
                run.LocalEnd = Body(scan, call.Close + 1, to).Last;
            }

            return call.Open;
        }

        // Where the reading goes on from, past what is read as a run of its own.
        var read = at;

        // A test call is a node of its own, what its arguments call its own - those before its description, the code that
        // says that, and those after it, each a run read next; and where it calls a helper, that call is the test's own too.
        if (_testFile && !run.Describes && Test(scan, at, call, run) is { } test)
        {
            runs.Push(new CodeRun(text, test.Described.End, call.Close, test.Key, locals));
            runs.Push(new CodeRun(text, test.Described.Start, test.Described.End, test.Key, locals) { Describes = true });
            runs.Push(new CodeRun(text, call.Open + 1, test.Described.Start, test.Key, locals));

            if (!test.Helper)
            {
                return call.Close;
            }

            (key, read) = (test.Key, call.Close);
        }

        if (Finds(scan, at, word) is { } finds)
        {
            _extract.Dynamic(line, finds, Reflection, reflects: true);
        }

        if (member)
        {
            // for (final name in names) and names.forEach((name) {}) alike.
            if (word is "forEach" or "map")
            {
                run.LoopEnd = Math.Max(run.LoopEnd, call.Close);
            }

            MemberCall(scan, previous, call, key, locals, word, line);
            return read;
        }

        if (locals.LocalFunctions.Contains(word))
        {
            return read;
        }

        if (locals.Types.ContainsKey(word) || locals.Functions.Contains(word)
            || (owner is not null && _functionFields.TryGetValue(owner, out var fields) && fields.Contains(word))
            || _functionValues.Contains(word))
        {
            _extract.Dynamic(line, $"a call through the function value {word}", FunctionValue);
            return read;
        }

        _extract.Reference(key, CodeEdgeKinds.Calls, word, line, call.Arity);
        return read;
    }

    /// <summary>
    /// The constant parts of the string at <paramref name="at"/>, each a literal of the node of <paramref name="key"/>, all
    /// of them part of a path where its code makes one of the string (<see cref="ScanPaths"/>).
    /// </summary>
    private void Literal(InterpolatedText text, int at, QualifiedName key)
    {
        var joined = _paths.Joins(text.Scan, at, key, text.Interpolations);

        foreach (var (value, line) in text.Scan.LiteralParts(text.Scan[at]))
        {
            _extract.Literal(value, line, key, joined);
        }
    }

    /// <summary>
    /// Keeps where the loop ends whose word, <paramref name="word"/>, stands where <paramref name="run"/> does. One in
    /// another ends before that does, so a stretch of code is passed over once, however they nest.
    /// </summary>
    private static void Loop(CodeRun run, string word)
    {
        var scan = run.Text.Scan;
        var body = scan.Next(run.At);

        if (run.At < run.LoopEnd)
        {
            return;
        }

        if (word != "do" && scan.Is(body, "("))
        {
            body = scan.Past(body);
        }

        run.LoopEnd = scan.Is(body, "{") ? scan.CloseOf(body) : scan.StatementEnd(body, run.To);
    }

    /// <summary>
    /// How the call of <paramref name="word"/> at <paramref name="at"/> finds what it uses while it runs, where it does: one
    /// of <c>dart:mirrors</c>, which looks into what is declared, or <c>Isolate.spawnUri</c>, which runs the program an
    /// address names; <see langword="null"/> for any other.
    /// </summary>
    private string? Finds(ScannedText scan, int at, string word)
        => word == "spawnUri" && scan.Is(scan.Previous(at), ".") && scan.Is(scan.Previous(scan.Previous(at)), "Isolate") ? "Isolate.spawnUri, which runs the program an address names"
            : Mirrors.Contains(word) && Written(scan, at) is { } written && _mirrorsLibrary.Named(written) is [_] ? $"{word} of dart:mirrors, which looks into what is declared"
            : null;

    /// <summary>
    /// What the name at <paramref name="at"/> is written as - alone, or after one name and a dot, as a prefix's is - where
    /// nothing more stands before it; <see langword="null"/> for any other member.
    /// </summary>
    private static IReadOnlyList<string>? Written(ScannedText scan, int at)
    {
        var dot = scan.Previous(at);

        if (!IsMember(scan, dot))
        {
            return [scan.Text(at)];
        }

        var prefix = scan.Previous(dot);

        return scan.Is(dot, ".") && scan.IsName(prefix) && !IsMember(scan, scan.Previous(prefix)) ? [scan.Text(prefix), scan.Text(at)] : null;
    }

    /// <summary>
    /// A member read or written without a call of it - <c>x.y</c>, <c>x?.y</c>, a cascade - or a bare name the code
    /// reads, the first of a receiver's chain among them (<see cref="Bare"/>): a use of the member by its name, qualified
    /// by what its receiver is where the file says. A name a named argument, a record or a label writes before a colon is
    /// a name, not a read, where one a map's key, a case or a conditional writes there is.
    /// </summary>
    private void Used(ScannedText scan, int at, QualifiedName key, Locals locals, string word, int line)
    {
        var previous = scan.Previous(at);

        if (IsMember(scan, previous))
        {
            MemberUse(scan, at, key, locals, word, line);
            return;
        }

        if (scan.Is(scan.Next(at), ":") && !scan.Is(previous, "case") && !ScanCalls.IsConditionalColon(scan, scan.Next(at)) && !IsMapKey(scan, at))
        {
            return;
        }

        Bare(scan, at, key, locals, word, line);
    }

    /// <summary>
    /// A bare name the code reads, the first of a receiver's chain among them: a use of it. A local, a parameter, a
    /// function value, a word of the language and a label a <c>break</c> or a <c>continue</c> names are its own or none,
    /// and no use, and so is a name a member is reached through that is no value - an import's prefix, a type's.
    /// </summary>
    private void Bare(ScannedText scan, int at, QualifiedName key, Locals locals, string word, int line)
    {
        if ((IsMember(scan, scan.Next(at)) && (_prefixes.Contains(word) || IsTypeName(word)))
            || word == "_" || NoTypes.Contains(word) || Builtins.Contains(word) || ScanCalls.NamesLabel(scan, at)
            || locals.Types.ContainsKey(word) || locals.Functions.Contains(word) || locals.LocalFunctions.Contains(word) || NoCalls.Contains(word))
        {
            return;
        }

        _extract.Reference(key, CodeEdgeKinds.Uses, word, line);

        if (IsWritten(scan, at))
        {
            _extract.Reference(key, CodeEdgeKinds.Uses, Setter(word), line);
        }
    }

    /// <summary>The name a setter of <paramref name="word"/> is declared by (<c>count=</c>), which a write of it uses besides the name itself, as a getter of it may be read.</summary>
    private static string Setter(string word) => word + "=";

    /// <summary>
    /// Whether the name at <paramref name="at"/> - alone, or the last of a chain of members, a cascade's section's among
    /// them - is written: an assignment or a compound one after it, an increment or a decrement after it or before the
    /// chain. The chain is read back only from its last name, so each is read once. A comparison is no write: the
    /// operator is read as Dart reads it, the longest one written (<see cref="OperatorAt"/>), so <c>==</c> is not <c>=</c>.
    /// </summary>
    private static bool IsWritten(ScannedText scan, int at)
    {
        var next = scan.Next(at);

        if (Writes.Contains(OperatorAt(scan, next)))
        {
            return true;
        }

        if (IsMember(scan, next))
        {
            return false;
        }

        var first = at;

        while (IsMember(scan, scan.Previous(first)) && scan.Previous(scan.Previous(first)) is var name && name >= 0 && scan.IsName(name))
        {
            first = name;
        }

        return IsIncrementBefore(scan, scan.Previous(first));
    }

    /// <summary>
    /// The operator that begins at the token <paramref name="at"/>, as Dart reads it - the longest one of the punctuation
    /// written there without a space (<c>+=</c>, <c>==</c>, <c>~/=</c>, <c>&gt;&gt;&gt;=</c>), which the lexer gives a
    /// character at a time, as a <c>&gt;</c> may close type arguments; empty where no punctuation begins there. At most
    /// <see cref="LongestOperator"/> characters are read.
    /// </summary>
    private static string OperatorAt(ScannedText scan, int at)
    {
        if (at < 0 || at >= scan.Count || scan[at].Kind != ScanTokenKind.Punctuation)
        {
            return string.Empty;
        }

        var first = scan.Text(at);
        var written = first;

        for (var next = scan.Next(at); written.Length < LongestOperator && next < scan.Count && scan[next].Kind == ScanTokenKind.Punctuation
            && scan[next].Start == scan[scan.Previous(next)].End; next = scan.Next(next))
        {
            written += scan.Text(next);
        }

        for (var length = Math.Min(written.Length, LongestOperator); length > first.Length; length--)
        {
            if (Operators.Contains(written[..length]))
            {
                return written[..length];
            }
        }

        return first;
    }

    /// <summary>
    /// Whether the token at <paramref name="before"/> ends an increment or a decrement written before what follows it:
    /// a <c>+</c> or a <c>-</c> that is the second of a pair, as Dart pairs a run of them written without a space from
    /// its first (<c>a+++b</c> is <c>a++ + b</c>).
    /// </summary>
    private static bool IsIncrementBefore(ScannedText scan, int before)
    {
        if (before < 0 || !(scan.Is(before, "+") || scan.Is(before, "-")))
        {
            return false;
        }

        var sign = scan.Text(before);
        var run = 1;

        for (var index = before; scan.Previous(index) is var previous and >= 0 && scan.Is(previous, sign) && scan[previous].End == scan[index].Start; index = previous)
        {
            run++;
        }

        return run % 2 == 0;
    }

    /// <summary>Whether the name at <paramref name="at"/>, a colon after it, is a map's key - <c>{kRed: 1}</c> - an entry's first, of a brace that is a collection's.</summary>
    private bool IsMapKey(ScannedText scan, int at)
        => scan.Previous(at) is var before && (scan.Is(before, "{") || scan.Is(before, ","))
            && Enclosing(scan, at) is var open and >= 0 && scan.Is(open, "{") && IsCollection(scan, open);

    /// <summary>
    /// The bracket the token at <paramref name="at"/> stands in: back over the groups before it to their opener; each comma
    /// passed is kept with it, so the entries of one long list find it once, in a time of the list's length.
    /// </summary>
    private int Enclosing(ScannedText scan, int at)
    {
        var known = _enclosing.GetValue(scan, _ => []);
        var passed = new List<int>();
        var found = -1;

        for (var index = scan.Previous(at); index >= 0; index = scan.Previous(index))
        {
            if (scan.Is(index, ")") || scan.Is(index, "]") || scan.Is(index, "}"))
            {
                if (scan.Match(index) is not (var open and >= 0))
                {
                    break;
                }

                index = open;
            }
            else if (scan.Opens(index))
            {
                found = index;
                break;
            }
            else if (scan.Is(index, ","))
            {
                if (known.TryGetValue(index, out var opener))
                {
                    found = opener;
                    break;
                }

                passed.Add(index);
            }
        }

        foreach (var comma in passed)
        {
            known[comma] = found;
        }

        return found;
    }

    /// <summary>
    /// A call of <paramref name="word"/> on what stands before the <c>.</c>, <c>?.</c>, <c>..</c> or <c>?..</c> at
    /// <paramref name="dot"/>: a reference qualified by that receiver, a cascade's its target; one through a function
    /// value's <c>call</c>, <c>Function.apply</c> or a field of a function type marked dynamic, and not linked.
    /// </summary>
    private void MemberCall(ScannedText scan, int dot, ScannedCall call, QualifiedName key, Locals locals, string word, int line)
    {
        var target = scan.Is(dot, "..") || scan.Is(dot, "?..") ? CascadeHead(scan, dot) : dot;

        if (word == "call" || (word == "apply" && scan.Is(scan.Previous(target), "Function")))
        {
            _extract.Dynamic(line, word == "call" ? "a call through a function value's call" : "a call through Function.apply", FunctionValue);
            return;
        }

        var receiver = Receiver(scan, target, locals, out var dynamic);

        if (dynamic is not null)
        {
            _extract.Dynamic(line, $"a call on the dynamic value {dynamic}", DynamicValue);
        }

        if (receiver.Kind == CodeQualifierKinds.This && IsFunctionField(_extract.Node(key), word))
        {
            _extract.Dynamic(line, $"a call through the function value {word}", FunctionValue);
            return;
        }

        _extract.Reference(key, CodeEdgeKinds.Calls, word, line, call.Arity, receiver);
    }

    /// <summary>Whether <paramref name="name"/> is a field of a function type of the type the node <paramref name="from"/> is a member of.</summary>
    private bool IsFunctionField(ExtractNode from, string name)
    {
        var qualified = from.Qualified.Whole();

        return qualified.LastIndexOf('.') is var dot and > 0 && qualified[..dot] is var holder
            && _functionFields.TryGetValue(holder[(holder.LastIndexOf('.') + 1)..], out var fields) && fields.Contains(name);
    }

    /// <summary>Whether the token at <paramref name="at"/> makes what follows it a member of what precedes it: <c>.</c>, <c>?.</c>, <c>..</c>, <c>?..</c>.</summary>
    private static bool IsMember(ScannedText scan, int at) => at >= 0 && at < scan.Count && Accessors.Contains(scan.Text(at));

    /// <summary>The operators that write the name before them, as a setter of it is run: an assignment, a compound one, an increment and a decrement.</summary>
    private static readonly HashSet<string> Writes = new(StringComparer.Ordinal) { "=", "+=", "-=", "*=", "/=", "~/=", "%=", "<<=", ">>=", ">>>=", "&=", "^=", "|=", "??=", "++", "--" };

    /// <summary>Dart's operators of more than one character - the writes and the rest - by which <see cref="OperatorAt"/> reads the longest one written.</summary>
    private static readonly HashSet<string> Operators = new([.. Writes, "==", "!=", "<=", ">=", "&&", "||", "~/", "<<", ">>", ">>>", "??", "=>", "?.", "..", "?..", "...", "...?"], StringComparer.Ordinal);

    /// <summary>The length of Dart's longest operator, <c>&gt;&gt;&gt;=</c>.</summary>
    private const int LongestOperator = 4;

    /// <summary>
    /// The first <c>..</c> or <c>?..</c> of the cascade the one at <paramref name="cascade"/> is a section of: back over
    /// the sections before it at its own depth - each a member's name, its arguments and what it assigns - to what
    /// begins the cascade.
    /// </summary>
    private static int CascadeHead(ScannedText scan, int cascade)
    {
        var head = cascade;

        for (var at = scan.Previous(cascade); at >= 0; at = scan.Previous(at))
        {
            if (scan.Is(at, ")") || scan.Is(at, "]") || scan.Is(at, "}"))
            {
                if (scan.Match(at) is not (var open and >= 0))
                {
                    break;
                }

                at = open;
            }
            else if (scan.Is(at, "..") || scan.Is(at, "?.."))
            {
                head = at;
            }
            else if (scan.Opens(at) || scan.Is(at, ";") || scan.Is(at, ",") || scan.Is(at, "=>"))
            {
                break;
            }
        }

        return head;
    }

    /// <summary>
    /// A use of the member <paramref name="word"/> at <paramref name="at"/>, read after the <c>.</c>, <c>?.</c>, <c>..</c>
    /// or <c>?..</c> before it: a reference qualified by its receiver, kept as what the chain of the member after it is
    /// linked to.
    /// </summary>
    private void MemberUse(ScannedText scan, int at, QualifiedName key, Locals locals, string word, int line)
    {
        var receiver = Receiver(scan, scan.Previous(at), locals, out var dynamic);
        var made = _extract.Reference(key, CodeEdgeKinds.Uses, word, line, qualifier: receiver);

        if (made >= 0)
        {
            _chained[(scan, at)] = (made, dynamic);
        }

        // A member written is its setter's use too, of the same receiver: cart.count = 3, cart..count += 1.
        if (IsWritten(scan, at))
        {
            _extract.Reference(key, CodeEdgeKinds.Uses, Setter(word), line, qualifier: receiver);
        }
    }

    /// <summary>
    /// What a call on the receiver before the token at <paramref name="dot"/> is qualified by: <c>this</c>, <c>super</c>,
    /// an import's prefix, the type a local is declared with, a type a constructor's call makes, a type's name, or a
    /// value by its name - <paramref name="dynamic"/> the local's name where it is declared <c>dynamic</c>; a chain of names
    /// one more than the chain before its last (<see cref="Chained"/>).
    /// </summary>
    private ExtractQualifier Receiver(ScannedText scan, int dot, Locals locals, out string? dynamic)
    {
        dynamic = null;
        var at = Unasserted(scan, scan.Previous(dot));

        if (scan.Is(at, ">") && ScanCalls.TypeArgumentsStart(scan, at, DartTypes) is var less and >= 0 && scan.IsName(scan.Previous(less)))
        {
            at = scan.Previous(less);
        }

        if (!scan.IsName(at))
        {
            return scan.Is(at, ")") && scan.Match(at) is var open and >= 0 && Made(scan, open) is { } made
                ? new ExtractQualifier(CodeQualifierKinds.Type, made)
                : new ExtractQualifier(CodeQualifierKinds.Value);
        }

        var before = scan.Previous(at);

        if (scan.Is(before, ".") || scan.Is(before, "?."))
        {
            return Chained(scan, at, out dynamic);
        }

        // A name that is a member of something more - a cascade's section - is a value of no type the file says.
        if (IsMember(scan, before))
        {
            return new ExtractQualifier(CodeQualifierKinds.Value);
        }

        var name = scan.Text(at);

        if (name == "this")
        {
            return new ExtractQualifier(CodeQualifierKinds.This);
        }

        if (name == "super")
        {
            return new ExtractQualifier(CodeQualifierKinds.Base);
        }

        if (locals.Types.TryGetValue(name, out var declared))
        {
            if (declared == "dynamic")
            {
                dynamic = name;
                return new ExtractQualifier(CodeQualifierKinds.Value);
            }

            return declared is not null ? new ExtractQualifier(CodeQualifierKinds.Type, declared) : new ExtractQualifier(CodeQualifierKinds.Value);
        }

        if (_prefixes.Contains(name))
        {
            return new ExtractQualifier(CodeQualifierKinds.Prefix, name);
        }

        return new ExtractQualifier(IsTypeName(name) ? CodeQualifierKinds.Named : CodeQualifierKinds.Value, name);
    }

    /// <summary>
    /// What a receiver whose last name, at <paramref name="at"/>, is a member of the names before it is: what the use of
    /// that member was qualified by says what the chain is - <c>this</c>'s member a value of its one name; a chain from a
    /// value's name or a type's or a prefix's one name more, linked to that use (<see cref="ExtractQualifier.Link"/>),
    /// which says the rest; a chain from anything else - <c>super</c>, a local, a call's result - a value of no type the
    /// file says, its <paramref name="dynamic"/> the chain's first local's where it is declared <c>dynamic</c>. Each member
    /// of a chain is read once, from the use of the member before it, so a chain of any length is read in a time of its
    /// length and written in its names once.
    /// </summary>
    private ExtractQualifier Chained(ScannedText scan, int at, out string? dynamic)
    {
        dynamic = null;

        if (!_chained.TryGetValue((scan, at), out var chained))
        {
            return new ExtractQualifier(CodeQualifierKinds.Value);
        }

        dynamic = chained.Dynamic;

        return _extract.ReferenceAt(chained.Reference).Qualifier switch
        {
            { Kind: CodeQualifierKinds.This } => new ExtractQualifier(CodeQualifierKinds.Value, scan.Text(at)),
            { Kind: CodeQualifierKinds.Value, WritesNames: true } => new ExtractQualifier(CodeQualifierKinds.Value) { Link = chained.Reference },
            { Kind: CodeQualifierKinds.Named or CodeQualifierKinds.Prefix } => new ExtractQualifier(CodeQualifierKinds.Named) { Link = chained.Reference },
            _ => new ExtractQualifier(CodeQualifierKinds.Value),
        };
    }

    /// <summary><paramref name="at"/>, or the token before it where it is a non-null assertion's <c>!</c>.</summary>
    private static int Unasserted(ScannedText scan, int at) => scan.Is(at, "!") ? scan.Previous(at) : at;

    /// <summary>
    /// The type a constructor's call at <paramref name="open"/>'s parenthesis makes, where the call is one - a type's name,
    /// a prefix before it, a constructor's name after it, <c>new</c> or <c>const</c> before - as it is written: <c>Foo</c>,
    /// <c>p.Foo</c>; <see langword="null"/> where the call is none.
    /// </summary>
    private string? Made(ScannedText scan, int open)
    {
        var at = scan.Previous(open);

        if (scan.Is(at, ">") && ScanCalls.TypeArgumentsStart(scan, at, DartTypes) is var less and >= 0)
        {
            at = scan.Previous(less);
        }

        if (!scan.IsName(at))
        {
            return null;
        }

        var names = ChainAt(scan, FirstOfChain(scan, at), scan.Next(at)).Names;

        // Foo<T>.named(: the type's arguments between its name and its constructor's.
        if (scan.Is(scan.Previous(names[0]), ".") && scan.Previous(scan.Previous(names[0])) is var greater && scan.Is(greater, ">")
            && ScanCalls.TypeArgumentsStart(scan, greater, DartTypes) is var arguments and >= 0 && scan.IsName(scan.Previous(arguments)))
        {
            names = [.. ChainAt(scan, FirstOfChain(scan, scan.Previous(arguments)), arguments).Names, .. names];
        }

        if (IsMember(scan, scan.Previous(names[0])))
        {
            return null;
        }

        var written = names.Select(index => scan.Text(index)).ToList();

        if (_prefixes.Contains(written[0]) && written.Count > 1)
        {
            return IsTypeName(written[1]) && written.Count <= 3 ? $"{written[0]}.{written[1]}" : null;
        }

        return IsTypeName(written[0]) && written.Count <= 2 ? written[0] : null;
    }

    /// <summary>
    /// The type the initializer from <paramref name="at"/> makes, where it is a constructor's call and nothing more -
    /// <c>Foo(...)</c>, <c>const Foo.named(...)</c>, a cascade on one, the call followed by a <c>;</c>, the comma before
    /// the next declarator, or <paramref name="end"/> where the initializer is known to end there; <see langword="null"/>
    /// otherwise. It reads the call alone, never on to the statement's end, so a declaration of many declarators reads each
    /// one's value once.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">Where the initializer begins.</param>
    /// <param name="end">Where it ends, where its reader knows: a field's piece; none for a local's.</param>
    private string? InitializerType(ScannedText scan, int at, int? end = null)
    {
        if (scan.Is(at, "new") || scan.Is(at, "const"))
        {
            at = scan.Next(at);
        }

        var (names, past) = ChainAt(scan, at, end ?? scan.Count);

        if (names.Count == 0)
        {
            return null;
        }

        if (scan.Is(past, "<") && ScanCalls.TypeArgumentsEnd(scan, past, DartTypes) is var arguments and >= 0)
        {
            past = arguments;

            // Foo<T>.named(...)
            if (scan.Is(past, ".") && scan.IsName(scan.Next(past)))
            {
                past = scan.Next(scan.Next(past));
            }
        }

        if (!scan.Is(past, "("))
        {
            return null;
        }

        var after = scan.Past(past);

        if (!((end is { } bound && after >= bound) || scan.Is(after, ";") || scan.Is(after, ",") || scan.Is(after, "..") || scan.Is(after, "?..")))
        {
            return null;
        }

        return Made(scan, past);
    }

    /// <summary>
    /// A <c>new</c> or <c>const</c> at <paramref name="at"/> before a constructor's call: an <c>instantiates</c> reference to
    /// its type; answers where the reading goes on - at a named constructor's name, read as a call of it - or 0 where it
    /// is none, a <c>const</c> declaration's or a collection's.
    /// </summary>
    private int Instantiated(ScannedText scan, int at, QualifiedName key)
    {
        var (names, past) = ChainAt(scan, scan.Next(at), scan.Count);

        if (names.Count == 0 || NoCalls.Contains(scan.Text(names[0])))
        {
            return 0;
        }

        var typed = past;

        if (scan.Is(typed, "<") && ScanCalls.TypeArgumentsEnd(scan, typed, DartTypes) is var arguments and >= 0)
        {
            typed = arguments;
        }

        if (!scan.Is(typed, "(") && !(scan.Is(typed, ".") && scan.IsName(scan.Next(typed)) && scan.Is(scan.Next(scan.Next(typed)), "(")))
        {
            return 0;
        }

        // p.Foo.named: the prefix, the type and the constructor's name.
        var written = names.Select(index => scan.Text(index)).ToList();
        var typeNames = written.Count > 1 && !IsTypeName(written[^1]) ? written.Count - 1 : written.Count;
        var made = Mention(key, CodeEdgeKinds.Instantiates, QualifiedName.Of(string.Join('.', written.Take(typeNames))), scan[names[0]].Line);

        // The type's last name is what the constructor's name - read on as a call on the type - is chained to: the
        // instantiation itself says what the type is written with, a prefix or a type's names.
        _chained[(scan, names[typeNames - 1])] = (made, null);

        // A constructor named after its type is read on as a call of that name on the type: Foo.named( calls Foo's named.
        return typeNames < written.Count ? names[typeNames] : scan.Next(names[typeNames - 1]);
    }

    /// <summary>The names joined by dots from <paramref name="at"/>, by index, and the index past the last.</summary>
    private static (List<int> Names, int Past) ChainAt(ScannedText scan, int at, int end)
    {
        var names = new List<int>();

        while (at < end && scan.IsName(at))
        {
            names.Add(at);
            var next = scan.Next(at);

            if (!scan.Is(next, ".") || !scan.IsName(scan.Next(next)))
            {
                return (names, next);
            }

            at = scan.Next(next);
        }

        return (names, at);
    }

    /// <summary>
    /// A local the body declares at <paramref name="at"/>, where it declares one: after <c>var</c>, <c>final</c>,
    /// <c>const</c> or <c>late</c> - its type what its initializer makes - or after a type, which it is declared with; and
    /// each later declarator of its declaration.
    /// </summary>
    private void Local(ScannedText scan, int at, Locals locals)
    {
        if (Declared(scan, at) is not { } declared)
        {
            return;
        }

        var next = scan.Next(at);
        var word = scan.Text(at);

        if (declared.Inferred)
        {
            locals.Types[word] = scan.Is(next, "=") ? InitializerType(scan, scan.Next(next)) : null;
        }
        else
        {
            locals.Types[word] = declared.Type;

            if (declared.Function)
            {
                locals.Functions.Add(word);
            }
        }

        // A declaration's later declarators - final a = 1, b = 2 - are locals of it too: of its type, or of what each one's
        // value makes where it is inferred; up to a name another declares, where a statement is left without its ;.
        if (!(scan.Is(next, "=") || scan.Is(next, ",") || scan.Is(next, ";")))
        {
            return;
        }

        foreach (var later in ScanCalls.LaterDeclarators(scan, at, scan.Count, lineEnds: false, other => Declared(scan, other) is not null))
        {
            var after = scan.Next(later);

            if (scan.IsName(later) && !Reserved.Contains(scan.Text(later)) && (scan.Is(after, "=") || scan.Is(after, ",") || scan.Is(after, ";")))
            {
                locals.Types[scan.Text(later)] = !declared.Inferred ? locals.Types[word]
                    : scan.Is(after, "=") ? InitializerType(scan, scan.Next(after))
                    : null;
            }
        }
    }

    /// <summary>
    /// What a local the body declares at <paramref name="at"/> is declared as, where it declares one: after <c>var</c>,
    /// <c>final</c>, <c>const</c> or <c>late</c>, inferred; after a type, of that type, and whether it is a function type;
    /// <see langword="null"/> where the name declares nothing. The one rule a body's local is told by, which
    /// <see cref="Local"/> reads and each declaration's later declarators are read up to.
    /// </summary>
    private (bool Inferred, string? Type, bool Function)? Declared(ScannedText scan, int at)
    {
        var next = scan.Next(at);

        if (!scan.IsName(at) || Reserved.Contains(scan.Text(at)) || !EndsDeclarator(scan, next))
        {
            return null;
        }

        var previous = scan.Previous(at);

        if (scan.Is(previous, "var") || scan.Is(previous, "final") || scan.Is(previous, "const") || scan.Is(previous, "late"))
        {
            return (true, null, false);
        }

        return TypeBefore(scan, previous, nullableToo: !scan.Is(next, ":")) is { } typed ? (false, typed.Type, typed.Function) : null;
    }

    /// <summary>
    /// The type the tokens up to <paramref name="end"/> end with, where they end with one - a name, a prefix's chain, type
    /// arguments, a nullable <c>?</c> where <paramref name="nullableToo"/>, a function type with its return type - whether
    /// it is a function type, and where it begins; <see langword="null"/> where no type ends there. A function type's
    /// return type is read where <paramref name="functions"/>, as no function type of its own.
    /// </summary>
    private (string? Type, bool Function, int Start)? TypeBefore(ScannedText scan, int end, bool nullableToo, bool functions = true)
    {
        var at = end;

        if (scan.Is(at, "?"))
        {
            if (!nullableToo)
            {
                return null;
            }

            at = scan.Previous(at);
        }

        if (scan.Is(at, ">"))
        {
            if (ScanCalls.TypeArgumentsStart(scan, at, DartTypes) is not (var less and >= 0))
            {
                return null;
            }

            at = scan.Previous(less);
        }
        else if (scan.Is(at, ")"))
        {
            // void Function(int) callback, Widget Function(BuildContext) builder: the return type before it, a function type's none.
            if (!functions || scan.Match(at) is not (var open and >= 0) || !scan.Is(scan.Previous(open), "Function"))
            {
                return null;
            }

            var function = scan.Previous(open);
            return (null, true, TypeBefore(scan, scan.Previous(function), nullableToo: true, functions: false)?.Start ?? function);
        }

        if (!scan.IsName(at) || (NoTypes.Contains(scan.Text(at)) && !scan.Is(at, "Function")))
        {
            return null;
        }

        if (scan.Is(at, "Function"))
        {
            return (null, true, at);
        }

        var last = at;
        at = FirstOfChain(scan, last);

        if (IsMember(scan, scan.Previous(at)))
        {
            return null;
        }

        var type = scan.Text(at, last + 1).Replace(" ", string.Empty, StringComparison.Ordinal);
        return (type, IsFunctionTypeName(scan.Text(last)), at);
    }

    /// <summary>
    /// The index past the type written from <paramref name="at"/>, where one begins there - a name or a prefix's chain,
    /// its type arguments, a nullable <c>?</c>, each function type written after it with its parameters
    /// (<c>Widget Function(BuildContext)?</c>) - and <paramref name="at"/> where none does: the one reading a type is
    /// passed over by, forward, as <see cref="TypeBefore"/> reads one back.
    /// </summary>
    private static int TypeAfter(ScannedText scan, int at)
    {
        if (!scan.IsName(at) || (NoTypes.Contains(scan.Text(at)) && !scan.Is(at, "Function")) || scan.Is(at, "_"))
        {
            return at;
        }

        var past = at;

        if (!scan.Is(at, "Function"))
        {
            past = ChainAt(scan, at, scan.Count).Past;

            if (scan.Is(past, "<") && ScanCalls.TypeArgumentsEnd(scan, past, DartTypes) is var arguments and >= 0)
            {
                past = arguments;
            }

            past = scan.Is(past, "?") ? scan.Next(past) : past;
        }

        while (scan.Is(past, "Function"))
        {
            past = scan.Is(scan.Next(past), "(") ? scan.Past(scan.Next(past)) : scan.Next(past);
            past = scan.Is(past, "?") ? scan.Next(past) : past;
        }

        return past;
    }

    /// <summary>Whether the token at <paramref name="next"/> may follow the name a body's declaration declares: its value, its end, the next declarator, a for-in's <c>in</c>, a closure's parameter's end, a for-each's colon.</summary>
    private static bool EndsDeclarator(ScannedText scan, int next)
        => scan.Is(next, "=") || scan.Is(next, ";") || scan.Is(next, ",") || scan.Is(next, "in") || scan.Is(next, ")") || scan.Is(next, ":");

    /// <summary>
    /// The index of the name the declaration of a body whose type begins at <paramref name="at"/> declares - a local's, a
    /// closure's parameter's, a local function's - as <see cref="Local"/> and <see cref="IsLocalFunction"/> tell a
    /// declared name from the type before it; -1 where no declaration's type begins there. The type is no value the code
    /// reads: its names are references. A member's name begins none, and is told so before any type is read from it: a
    /// chain's type is read from its first name alone, so a chain of names costs its length, asked of each name.
    /// </summary>
    private int DeclaredType(ScannedText scan, int at)
    {
        if (IsMember(scan, scan.Previous(at)))
        {
            return -1;
        }

        var name = TypeAfter(scan, at);

        if (name == at || !scan.IsName(name) || Reserved.Contains(scan.Text(name)))
        {
            return -1;
        }

        var next = scan.Next(name);
        var declares = EndsDeclarator(scan, next) || (ScanCalls.At(scan, name, DartCalls) is { } call && IsLocalFunction(scan, scan.Previous(name), call));

        return declares && TypeBefore(scan, scan.Previous(name), nullableToo: !scan.Is(next, ":")) is { } typed && typed.Start == at ? name : -1;
    }

    /// <summary>A <c>catch</c>'s exception and stack trace at <paramref name="at"/>, as locals: the exception of the type its <c>on</c> names.</summary>
    private void Caught(ScannedText scan, int at, int close, Locals locals)
    {
        var pieces = ScanCalls.Split(scan, scan.Next(at) + 1, close, null);
        var on = scan.Previous(at);
        var type = TypeBefore(scan, on, nullableToo: false) is { Type: { } named } && scan.Is(scan.Previous(FirstOfChain(scan, on)), "on") ? named : null;

        for (var index = 0; index < pieces.Count; index++)
        {
            if (scan.IsName(pieces[index].Start))
            {
                locals.Types[scan.Text(pieces[index].Start)] = index == 0 ? type : "StackTrace";
            }
        }
    }

    /// <summary>The first name of the chain the name at <paramref name="last"/> ends.</summary>
    private static int FirstOfChain(ScannedText scan, int last)
    {
        var at = last;

        while (scan.Is(scan.Previous(at), ".") && scan.IsName(scan.Previous(scan.Previous(at))))
        {
            at = scan.Previous(scan.Previous(at));
        }

        return at;
    }

    /// <summary>
    /// Whether the parenthesis at <paramref name="open"/>, closed at <paramref name="close"/>, holds a closure's
    /// parameters: a body follows it, and what precedes it is no call's name nor a statement's word that a parenthesis
    /// follows.
    /// </summary>
    private static bool OpensClosure(ScannedText scan, int open, int close)
    {
        var after = scan.Next(close);

        if (!(scan.Is(after, "{") || scan.Is(after, "=>") || scan.Is(after, "async") || (scan.Is(after, "sync") && scan.Is(scan.Next(after), "*"))))
        {
            return false;
        }

        var before = scan.Previous(open);

        return before < 0
            || (scan.IsName(before) ? scan.Text(before) is "return" or "await" or "yield" or "else" or "in" or "throw" or "when"
                : !(scan.Is(before, ">") || scan.Is(before, ")") || scan.Is(before, "]")));
    }

    /// <summary>
    /// A closure's or a local function's parameters between the parentheses at <paramref name="open"/> and
    /// <paramref name="close"/>: each a local of <paramref name="locals"/>, the span of each one's type among
    /// <paramref name="typed"/>, so the walk reads it as the types it references and its default as code.
    /// </summary>
    private static void Parameterized(ScannedText scan, int open, int close, Locals locals, Dictionary<int, int> typed)
    {
        var parameters = ParametersOf(scan, open, close);
        locals.Add(parameters);

        foreach (var (start, end) in parameters.TypeSpans.Where(span => span.End > span.Start))
        {
            typed[start] = end;
        }
    }

    /// <summary>Whether the brace at <paramref name="open"/> holds a switch expression's arms: a <c>switch</c>'s parenthesis before it, and no <c>case</c> or <c>default</c> a statement's would begin with.</summary>
    private static bool IsSwitchExpression(ScannedText scan, int open)
        => scan.Previous(open) is var close && scan.Is(close, ")") && scan.Match(close) is var paren and >= 0 && scan.Is(scan.Previous(paren), "switch")
            && !scan.Is(scan.Next(open), "case") && !scan.Is(scan.Next(open), "default") && !scan.Is(scan.Next(open), "}");

    /// <summary>
    /// Whether the call at <paramref name="call"/>, after <paramref name="previous"/>, declares a local function: a body
    /// follows its parameters, and a type - <c>void</c> among them - or a statement's start comes before its name.
    /// </summary>
    private bool IsLocalFunction(ScannedText scan, int previous, ScannedCall call)
    {
        var after = scan.Next(call.Close);

        if (!(scan.Is(after, "{") || scan.Is(after, "=>") || scan.Is(after, "async") || (scan.Is(after, "sync") && scan.Is(scan.Next(after), "*"))))
        {
            return false;
        }

        return previous < 0 || scan.Is(previous, ";") || scan.Is(previous, "{") || scan.Is(previous, "}") || scan.Is(previous, "void") || TypeBefore(scan, previous, nullableToo: true) is not null;
    }

    /// <summary>The index past the pattern that begins at <paramref name="first"/>: at its <c>:</c>, its arrow, its guard, or the bracket that ends what holds it.</summary>
    private static int PatternEnd(ScannedText scan, int first, int to)
    {
        for (var index = first; index < to && index < scan.Count; index = scan.Next(index))
        {
            if (scan.Opens(index))
            {
                index = Math.Min(scan.Past(index), to) - 1;
            }
            else if (scan.Is(index, ":") || scan.Is(index, "=>") || scan.Is(index, "when") || scan.Is(index, ";") || scan.Is(index, ")") || scan.Is(index, "]") || scan.Is(index, "}"))
            {
                return index;
            }
        }

        return Math.Min(to, scan.Count);
    }

    /// <summary>
    /// A pattern from <paramref name="from"/> to <paramref name="to"/> - one a <c>case</c>, an <c>if</c>'s <c>case</c> or a
    /// switch expression's arm matches by where <paramref name="matching"/>, one a declaration destructures by else: each
    /// string's constant parts a literal; each object pattern a <c>references</c> edge to the type it names, each getter
    /// its fields name a use of that type's member; each type a variable or a cast is written with a reference; each
    /// variable it declares - after <c>var</c> or <c>final</c> or a type, and in a declaration's pattern each name alone - a
    /// local; and in a matching one each constant a value read - a name alone, a member by its receiver, a relational
    /// pattern's operand, a map pattern's key - and a const constructor's call an <c>instantiates</c> edge. A record's
    /// field names a field, which no use is of, and <c>_</c> matches anything.
    /// </summary>
    private void Pattern(InterpolatedText text, int from, int to, QualifiedName key, Locals locals, bool matching)
    {
        var scan = text.Scan;

        // The brackets the pattern has open, each by where it closes, with the type an object pattern's tests.
        var open = new Stack<(int Close, string? Type)>();
        string? tested = null;

        for (var at = from; at < to && at < scan.Count; at++)
        {
            while (open.Count > 0 && at > open.Peek().Close)
            {
                open.Pop();
            }

            var token = scan[at];

            if (token.Kind == ScanTokenKind.Text)
            {
                Literal(text, at, key);
                continue;
            }

            if (scan.Opens(at))
            {
                open.Push((scan.CloseOf(at), scan.Is(at, "(") ? tested : null));
                tested = null;
                continue;
            }

            if (!scan.IsName(at) || IsMember(scan, scan.Previous(at)))
            {
                continue;
            }

            var word = scan.Text(at);
            var line = token.Line;
            var next = scan.Next(at);
            var previous = scan.Previous(at);
            var field = open.Count > 0 && scan.Is(open.Peek().Close, ")") && (scan.Is(previous, "(") || scan.Is(previous, ","));
            var type = open.Count > 0 ? open.Peek().Type : null;

            if ((word is "const" or "new") && Instantiated(scan, at, key) is var made and > 0)
            {
                at = made - 1;
                continue;
            }

            // A cast's type: case var count as int.
            if (word == "as")
            {
                var typeEnd = TypeAfter(scan, next);
                TypeReferences(scan, key, next, typeEnd);
                at = Math.Max(at, typeEnd - 1);
                continue;
            }

            // A field an object pattern or a record's names - Point(x: 0), (count: var c) - before its pattern.
            if (field && scan.Is(next, ":"))
            {
                if (type is not null)
                {
                    _extract.Reference(key, CodeEdgeKinds.Uses, word, line, qualifier: Qualifier(type));
                }

                at = next;
                continue;
            }

            // A variable declared after var or final, its type where one is written: case final int n, :var x.
            if (word is "var" or "final")
            {
                var named = TypeAfter(scan, next) is var past && past > next && scan.IsName(past) ? past : next;

                if (named > next)
                {
                    TypeReferences(scan, key, next, named);
                }

                if (scan.IsName(named) && !Reserved.Contains(scan.Text(named)))
                {
                    Variable(scan, named, next, at, locals, type, key);
                    at = named;
                }

                continue;
            }

            if (word == "_" || NoTypes.Contains(word))
            {
                continue;
            }

            var (names, chainEnd) = ChainAt(scan, at, to);
            var argued = scan.Is(chainEnd, "<") && ScanCalls.TypeArgumentsEnd(scan, chainEnd, DartTypes) is var arguments and >= 0 ? arguments : chainEnd;

            // An object pattern: Point(...), p.Point<int>(...).
            if (scan.Is(argued, "("))
            {
                var written = string.Join('.', names.Select(index => scan.Text(index)));
                Mention(key, CodeEdgeKinds.References, QualifiedName.Of(written), line);
                TypeReferences(scan, key, chainEnd, argued);
                tested = written;
                at = argued - 1;
                continue;
            }

            // A variable its type is written before: case int? n, Shape _.
            if (TypeAfter(scan, at) is var typed && typed > at && scan.IsName(typed) && !Reserved.Contains(scan.Text(typed)))
            {
                TypeReferences(scan, key, at, typed);

                if (!scan.Is(typed, "_"))
                {
                    Variable(scan, typed, at, at, locals, type, key);
                }

                at = typed;
                continue;
            }

            if (!matching)
            {
                // A declaration's name alone binds it, and reads the getter of that name where an object's field is short.
                Variable(scan, at, at, at, locals, type, key);
                continue;
            }

            // A constant: a name alone, or a member by its receiver - Color.red, p.kLimit.
            foreach (var name in names)
            {
                if (IsMember(scan, scan.Previous(name)))
                {
                    MemberUse(scan, name, key, locals, scan.Text(name), scan[name].Line);
                }
                else
                {
                    Bare(scan, name, key, locals, scan.Text(name), scan[name].Line);
                }
            }

            at = names[^1];
        }
    }

    /// <summary>
    /// A variable a pattern declares at <paramref name="at"/>, its type written from <paramref name="typeStart"/> - none
    /// where it begins there - and the pattern itself from <paramref name="first"/>: a local of that type; where the pattern
    /// is an object pattern's field written short, its colon first - <c>:var x</c>, <c>:x</c> - a use of the getter of its
    /// name, of the type <paramref name="tested"/>.
    /// </summary>
    private void Variable(ScannedText scan, int at, int typeStart, int first, Locals locals, string? tested, QualifiedName key)
    {
        var name = scan.Text(at);
        var colon = scan.Previous(first);

        if (tested is not null && scan.Is(colon, ":") && (scan.Is(scan.Previous(colon), "(") || scan.Is(scan.Previous(colon), ",")))
        {
            _extract.Reference(key, CodeEdgeKinds.Uses, name, scan[at].Line, qualifier: Qualifier(tested));
        }

        locals.Types[name] = typeStart < at ? TypeKey(scan, typeStart, at) : null;
    }

    /// <summary>Where a test or a group of them stands.</summary>
    /// <param name="Group">
    /// The innermost group around it - with the groups a caller makes, where a function its caller calls made it
    /// (<see cref="TitledGroup.InCaller"/>); where it is in none, the whole file's, where its tags make it one.
    /// </param>
    /// <param name="Function">The key of what declares it: <c>main</c>, another function, whatever else its code is.</param>
    /// <param name="Named">
    /// Whether <paramref name="Group"/> holds every group a runner names it by: <c>main</c> declares it, or a group does,
    /// in no function inside either.
    /// </param>
    private sealed record TestPlace(TitledGroup? Group, QualifiedName Function, bool Named);

    /// <summary>
    /// The call at <paramref name="at"/>, where <paramref name="run"/> stands, as a node of its own, where it declares a
    /// test or a group of them: named by its description as it is written, held by the node whose code it is, and listed
    /// by what a runner prints. It is a call of a test framework's, or - in <c>main</c>'s own code or a group's - one of
    /// some helper's: given a text and a closure, as a test is, by a name only the helper says. Answers where its
    /// description is written, its node's key, and whether it is a helper's; none where it declares none.
    /// </summary>
    private ((int Start, int End) Described, QualifiedName Key, bool Helper)? Test(ScannedText scan, int at, ScannedCall call, CodeRun run)
    {
        var word = scan.Text(at);
        var parent = run.Key;
        var known = IsTestCall(scan, at, word);
        var place = _groups.GetValueOrDefault(parent);

        if (call.Close >= scan.Count || (!known && !((place is not null || IsMain(parent)) && IsStatement(scan, at, word))))
        {
            return null;
        }

        var pieces = Arguments(scan, call.Open);

        // Its description is the first argument that is given by its place, and not by a name.
        if (pieces.FindIndex(piece => !IsNamed(scan, piece.Start)) is not (var first and >= 0))
        {
            return null;
        }

        // A helper's begins with a text, with a closure beside it, and any other's is no closure. It is spelled out, whole, only then.
        var (begins, ends) = pieces[first];

        if ((known ? IsClosure(scan, begins) : !(scan.IsString(scan[begins]) && pieces.Exists(piece => IsClosure(scan, IsNamed(scan, piece.Start) ? Value(scan, piece.Start) : piece.Start))))
            || scan.Signature(begins, ends) is not { Length: > 0 } name)
        {
            return null;
        }

        place ??= new TestPlace(_file, parent, IsMain(parent));

        var line = scan[at].Line;
        var group = known && word == "group";
        var named = place.Named && at >= run.LocalEnd;
        var title = known ? WrittenStrings.Of(scan, begins, ends) : null;
        var cases = !known || at < run.LoopEnd || pieces.Exists(piece => IsNamed(scan, piece.Start) && scan.Is(piece.Start, "variant"));
        List<string> tags = [.. pieces.Where(piece => IsNamed(scan, piece.Start) && scan.Is(piece.Start, "tags")).SelectMany(piece => Texts(scan, Value(scan, piece.Start), piece.End))];

        // Declared outside main's own code, it is run in the groups its caller is in, which no text here says.
        var around = named ? place.Group : TitledGroup.InCaller(place.Group);
        var listed = group ? null : TitledGroup.Test([CodeTestFrameworks.Dart], around, title, cases, tags);

        var qualified = _extract.Node(parent).Qualified.Under(name);
        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, line, scan[call.Close].EndLine, ExtractText.Signature($"{word}({name})"))
        {
            SubKind = group ? "testGroup" : "test",
            Scope = _library,
            Parent = parent,
            Summary = scan == _scan ? ScanComments.Summary(scan, at) : null,
            Test = true,
            Listed = listed,

            // Declared by another function than main, it runs where that function is called: each test of a file whose
            // main calls checksStore(make) runs the tests checksStore declares.
            WithHolder = !IsMain(place.Function),
        });

        // blocTest<CartBloc, CartState>(...): the types it is given are the test's too.
        TypeReferences(scan, key, scan.Next(at) + 1, scan.Previous(call.Open));

        if (group)
        {
            // Its group holds the groups its caller makes already: a test written in it is named by them and its own.
            _groups[key] = new TestPlace(new TitledGroup(around, title, cases, tags), place.Function, Named: true);
        }

        if (!IsMain(place.Function))
        {
            // What declares it runs before it does, and gives it what it uses.
            _extract.Reference(key, CodeEdgeKinds.References, _extract.Node(place.Function).Name, line, qualifier: new ExtractQualifier(CodeQualifierKinds.Own, place.Function));
        }
        else if (!_extract.Node(place.Function).Test)
        {
            Suite(place.Function);
        }

        return ((begins, ends), key, !known);
    }

    /// <summary>
    /// Makes <c>main</c>, the function of <paramref name="key"/>, the test its whole file is, by whatever names a runner
    /// lists the file's tests. Flutter runs the function of the nearest configuration around it, where the tree has one.
    /// </summary>
    private void Suite(QualifiedName key)
    {
        _extract.Change(key, node => node with { Test = true, Listed = TitledGroup.Test([CodeTestFrameworks.Dart], _file, null, cases: true, []) });
        _extract.Reference(key, CodeEdgeKinds.References, Executable, _extract.Node(key).Start, qualifier: new ExtractQualifier(CodeQualifierKinds.Fixture), probe: true);
    }

    /// <summary>Whether the node of <paramref name="key"/> is the function a Dart program begins at.</summary>
    private bool IsMain(QualifiedName key) => _extract.Node(key) is { Name: Main, Parent: null, SubKind: "function" };

    /// <summary>
    /// Whether the call of <paramref name="word"/> at <paramref name="at"/> declares a test or a group: <c>test</c>,
    /// <c>testWidgets</c> or <c>group</c> written alone, wherever the file takes it from, for helpers hand them on; or any
    /// of <see cref="_testCalls"/> as the file imports it from its library.
    /// </summary>
    private bool IsTestCall(ScannedText scan, int at, string word)
        => _testCalls.TryGetValue(word, out var library) && Written(scan, at) is { } written
            && ((library == _testLibrary && written.Count == 1) || library.Named(written) is [_]);

    /// <summary>
    /// Whether the call of <paramref name="word"/> at <paramref name="at"/> is a statement of its own that calls a function
    /// - no type - alone or through an import's prefix: what a helper that declares a test is called by, whose result is
    /// nothing.
    /// </summary>
    private bool IsStatement(ScannedText scan, int at, string word)
    {
        if (IsTypeName(word) || Written(scan, at) is not { } written || (written.Count > 1 && !_prefixes.Contains(written[0])))
        {
            return false;
        }

        var before = scan.Previous(written.Count > 1 ? scan.Previous(scan.Previous(at)) : at);
        return before >= 0 && Beginnings.Contains(scan.Text(before));
    }

    /// <summary>Whether the argument at <paramref name="start"/> is given by a name: <c>tags: 'slow'</c>.</summary>
    private static bool IsNamed(ScannedText scan, int start) => scan.IsName(start) && scan.Is(scan.Next(start), ":");

    /// <summary>Where the value of the argument given by a name at <paramref name="start"/> begins.</summary>
    private static int Value(ScannedText scan, int start) => scan.Next(scan.Next(start));

    /// <summary>Whether a closure begins at <paramref name="at"/>.</summary>
    private static bool IsClosure(ScannedText scan, int at) => scan.Is(at, "(") && scan.Match(at) is var close and > 0 && OpensClosure(scan, at, close);

    // ---- Names and types ----

    /// <summary>The names joined by dots at <paramref name="at"/>, joined by dots, and the index past the last; no chain where no name is there.</summary>
    private static (string? Chain, int Past) Chain(ScannedText scan, int at, int end)
    {
        var (names, past) = ChainAt(scan, at, end);
        return (names.Count > 0 ? string.Join('.', names.Select(index => scan.Text(index))) : null, past);
    }

    /// <summary>
    /// The type a reference of <paramref name="kind"/> names: its last name, qualified by the prefix written before it -
    /// an import's, where the file imports by it - or the names before it as a type's. Answers the reference it made.
    /// </summary>
    private int Mention(QualifiedName key, string kind, QualifiedName chain, int line)
        => _extract.Reference(key, kind, chain.PastLastDot(), line, qualifier: chain.BeforeLastDot() is { } scopes ? Qualifier(scopes.Whole()) : null);

    /// <summary>What a name written after <paramref name="written"/> is qualified by: an import's prefix, where the file imports by it; a type's name otherwise.</summary>
    private ExtractQualifier Qualifier(string written)
        => _prefixes.Contains(written) ? new ExtractQualifier(CodeQualifierKinds.Prefix, written) : new ExtractQualifier(CodeQualifierKinds.Type, written);

    /// <summary>
    /// A <c>references</c> edge from the node of <paramref name="key"/> to each type the tokens of <paramref name="scan"/>
    /// from <paramref name="start"/> to <paramref name="end"/> name that <c>dart:core</c> does not declare, that no type
    /// parameter in force is, and that is no record field's name: a signature's, and each a body writes - a local's, a
    /// closure's parameter's, a cast's and a test's, a call's and a literal's type arguments, a pattern's.
    /// </summary>
    private void TypeReferences(ScannedText scan, QualifiedName key, int start, int end)
    {
        for (var at = start; at < end && at < scan.Count; at = scan.Next(at))
        {
            if (!scan.IsName(at) || NoTypes.Contains(scan.Text(at)) || MemberModifiers.Contains(scan.Text(at)) || Builtins.Contains(scan.Text(at))
                || _typeParameters.Contains(scan.Text(at)) || IsMember(scan, scan.Previous(at)) || scan.Is(at, "dynamic"))
            {
                continue;
            }

            // A record's field - (int count, String name) or {int count} - follows its type, within the span.
            var next = scan.Next(at);

            if (next < end && (scan.Is(next, ",") || scan.Is(next, ")") || scan.Is(next, "}")) && scan.Previous(at) >= start
                && TypeBefore(scan, scan.Previous(at), nullableToo: true) is not null)
            {
                continue;
            }

            var (chain, past) = Chain(scan, at, end);

            if (chain is not null && !(chain.Contains('.', StringComparison.Ordinal) && !_prefixes.Contains(chain[..chain.IndexOf('.', StringComparison.Ordinal)])))
            {
                Mention(key, CodeEdgeKinds.References, QualifiedName.Of(chain), scan[at].Line);
            }

            at = Math.Max(at, scan.Previous(past));
        }
    }

    /// <summary>The type an extension's <c>on</c> names from <paramref name="at"/> to <paramref name="end"/>, as its members are declared to extend it: the chain of its name, or the type as written where it is no name.</summary>
    private string ExtendedType(int at, int end)
        => Chain(_scan, at, end).Chain is { } chain ? chain : ExtractText.Flat(_scan.Spelled(at, end)) is { Length: > 0 } written ? written : "?";

    /// <summary>
    /// What a declaration from <paramref name="start"/> to <paramref name="end"/> is declared with, as a type qualifier names
    /// it: the chain of its type's name, its arguments and a nullable mark left out - <c>dynamic</c> as it is; <see langword="null"/>
    /// where it is no name's - a record, a function type, none.
    /// </summary>
    private static string? TypeKey(ScannedText scan, int start, int end)
    {
        var at = start;

        while (at < end && scan.IsName(at) && (MemberModifiers.Contains(scan.Text(at)) || ParameterModifiers.Contains(scan.Text(at))))
        {
            at = scan.Next(at);
        }

        if (at >= end || !scan.IsName(at) || scan.Is(at, "void") || scan.Is(at, "Function"))
        {
            return null;
        }

        var (chain, past) = Chain(scan, at, end);

        if (scan.Is(past, "<"))
        {
            past = scan.AngleEnd(past, end);
        }

        // A function type written after its return type - int Function(int) - is no value of that type.
        return scan.Is(past, "?") ? scan.Is(scan.Next(past), "Function") ? null : chain : scan.Is(past, "Function") ? null : chain;
    }

    /// <summary>Whether the type from <paramref name="start"/> to <paramref name="end"/> is a function's: it writes <c>Function</c>, or names a function type.</summary>
    private bool IsFunctionType(int start, int end) => IsFunctionType(_scan, start, end) || (TypeKey(_scan, start, end) is { } type && IsFunctionTypeName(type));

    private static bool IsFunctionType(ScannedText scan, int start, int end) => scan.Code(start, end).Any(index => scan.Is(index, "Function"));

    /// <summary>Whether <paramref name="type"/> names a function type: one of the file's typedefs, or one of Flutter's callbacks.</summary>
    private bool IsFunctionTypeName(string type) => _functionTypes.Contains(type) || CallbackTypes.Contains(type);

    /// <summary>Whether <paramref name="name"/> is private to its library: it begins with <c>_</c>.</summary>
    private static bool IsPrivate(string name) => name.StartsWith('_');

    /// <summary>Whether <paramref name="name"/> is written as a type's is: its first letter, past any <c>_</c> or <c>$</c>, a capital.</summary>
    /// <param name="name">A name.</param>
    internal static bool IsTypeName(string name) => name.TrimStart('_', '$') is { Length: > 0 } trimmed && char.IsUpper(trimmed[0]);

    /// <summary>The id of a declaration of the qualified name <paramref name="qualified"/>.</summary>
    private QualifiedName Id(QualifiedName qualified) => qualified.Prepend(_prefix);

}
