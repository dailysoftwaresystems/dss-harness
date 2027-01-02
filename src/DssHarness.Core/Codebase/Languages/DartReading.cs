using System.Text;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>An import or an export whose file a condition chooses: <c>import 'a.dart' if (dart.library.io) 'b.dart';</c>.</summary>
/// <param name="Address">The address it names where none of its conditions holds.</param>
/// <param name="Start">Where that is written.</param>
/// <param name="Branches">Each other address, in order: the first whose condition holds is taken.</param>
internal sealed record DartChoice(string Address, int Start, IReadOnlyList<DartBranch> Branches);

/// <summary>One of the addresses a condition chooses.</summary>
/// <param name="Condition">The condition, its words one space apart.</param>
/// <param name="Start">Where its address is written, its quotes with it.</param>
/// <param name="End">Where that ends.</param>
internal readonly record struct DartBranch(string Condition, int Start, int End);

/// <summary>
/// One Dart file's reading over the structural scanner: its directives - <c>library</c>, <c>import</c>, <c>export</c>,
/// <c>part</c> and <c>part of</c> - as imports; what stands at its top and in its types - each class, mixin, extension,
/// extension type, enum, typedef, function, getter, setter, operator, field, constructor and enum value with its lines,
/// signature and summary; and each name its code writes with where it stands, which <see cref="DartResolver"/> binds.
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
/// It says of no name what it names: a name is a reference at its place - a call where arguments follow it, a use elsewhere, an
/// operator by <c>operator</c> and its symbol, one a value's dot leads to qualified as such - and the analyzer alone says what
/// stands behind it. What is not read is marked: an augmentation, a declaration written in no way this reads, and what
/// follows a bracket or a string that never closes. The paths the code makes are read beside its strings
/// (<see cref="ScanPaths"/>), by Dart's rules (<see cref="DartPaths"/>).
/// </para>
/// <para>
/// In a test file - under <c>test/</c>, ending <c>_test.dart</c>, or one that imports a test framework - each <c>test</c>,
/// <c>testWidgets</c> and <c>group</c> call is a node of its own, named by its description, the calls it makes its tests,
/// and so is each <c>blocTest</c> and <c>testGoldens</c> call where the file imports that; but a call in a description,
/// whose code is its test's, makes none, and one given a closure first has no description. A test <c>main</c> declares is
/// listed by its title and those of the groups around it. One another function declares, or a function inside
/// <c>main</c>, is run where that function is called, which may be in other groups: it is listed by no name, and refers to
/// what declares it, whose code runs before it does.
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
    /// The kinds of the marks a Dart file is given, each the sign of a limit of Dart's help (<see cref="CodeGraphLimit.Signs"/>): by its
    /// binding, a call through a function value, a member of a value of the type dynamic and what finds declarations while it runs; by
    /// the reading, what is passed over unread, and what follows a bracket or a string that never closes.
    /// </summary>
    internal const string
        FunctionValue = "function-value",
        DynamicValue = "dynamic-value",
        Reflection = "reflection",
        PassedOver = "passed-over",
        Unclosed = "unclosed",
        UnclosedOnItsLine = "unclosed-on-its-line";

    /// <summary>
    /// The file Flutter runs around each test file below its folder, the nearest where there are several, and the
    /// function of it that Flutter hands each one's <c>main</c>.
    /// </summary>
    internal const string
        Configuration = "flutter_test_config.dart",
        Executable = "testExecutable";

    /// <summary>The name of a type's unnamed constructor, which a source calls by its type's name alone (<see cref="DartExtractor.UnnamedConstructor"/>).</summary>
    internal const string Unnamed = "new";

    /// <summary>The function a program begins at, and the mark of an override.</summary>
    private const string
        Main = "main",
        Override = "@override";

    /// <summary>Whether it is read to be compared (<see cref="CodeFileInput.Compared"/>): each member of an enum then says where it is written, and how it is counted (<see cref="CodeCounted"/>).</summary>
    public bool Compared { get; init; }

    /// <summary>The constant Dart gives every enum, which holds each value of it.</summary>
    internal const string Listed = "values";

    /// <summary>Dart's reserved words.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "assert", "break", "case", "catch", "class", "const", "continue", "default", "do", "else", "enum", "extends", "false",
        "final", "finally", "for", "if", "in", "is", "new", "null", "rethrow", "return", "super", "switch", "this", "throw",
        "true", "try", "var", "void", "while", "with",
    };

    /// <summary>The names no call is made by: the reserved words, and those a parenthesis follows that call nothing.</summary>
    private static readonly HashSet<string> NoCalls = new(Reserved, StringComparer.Ordinal) { "await", "yield", "Function", "as", "when", "late", "required", "covariant" };

    /// <summary>The name the language writes its root type by, the one every value is of.</summary>
    internal const string ObjectType = "Object";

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

    /// <summary>Whether a runner looks for tests in the file at <paramref name="path"/>, by its name.</summary>
    /// <param name="path">A Dart file.</param>
    internal static bool IsSuite(string path) => path.EndsWith("_test.dart", StringComparison.Ordinal);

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

    /// <summary>The prefixes the file imports by (<c>as p</c>).</summary>
    private readonly HashSet<string> _prefixes = new(StringComparer.Ordinal);

    /// <summary>The type the extension being read extends, as its members are declared to; <see langword="null"/> outside one.</summary>
    private string? _extending;

    /// <summary>Whether the extension being read is private, so its members are its library's alone.</summary>
    private bool _privateExtension;

    /// <summary>The bodies of the file's functions, by where each begins and ends: what no other file's binding reads (<see cref="Surface"/>).</summary>
    private readonly List<(int Start, int Last)> _hidden = [];

    /// <summary>What each function hands on as it is given, by its key: its first parameter, where it is given by its place and its body writes that name once.</summary>
    private readonly Dictionary<QualifiedName, string> _handed = [];

    /// <summary>Each test and group a function makes for its caller, as text: what a call of that function declares is told by it (<see cref="Surface"/>).</summary>
    private readonly List<string> _made = [];

    /// <summary>Where the last name or index stands of each target a sign before it changes in place: <c>++grid[0]</c>.</summary>
    private readonly HashSet<(ScannedText Scan, int At)> _incremented = [];

    /// <summary>The scope the file's declarations are put in: its library's, by the library's path or, for a part that names it so, its name.</summary>
    private QualifiedName _library;

    /// <summary>The library's name, where it has one and parts that may name it by it; <see langword="null"/> otherwise.</summary>
    private QualifiedName? _named;

    /// <summary>Each import and export of the file whose file a condition chooses, in order.</summary>
    internal List<DartChoice> Choices { get; } = [];

    /// <summary>Whether the file is a part of another's library.</summary>
    private bool _part;

    /// <summary>Reads <paramref name="text"/>, the file <paramref name="path"/>.</summary>
    /// <param name="language">The implementation's name, which prefixes every id.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="text">Its text.</param>
    public DartReading(string language, string path, CodeText text)
    {
        _text = DartLexer.Scan(text);
        _extract.Steps = (registered, own) => ScanSteps.OfBraces(_text!, (start, end) => DartLexer.Scan(_scan!.Source, start, end, _text!.Lines, _text!.Closes), _scan!.StatementEnd, registered, own, keeping: "+ - * | & ^");
        _scan = _text.Scan;
        _prefix = $"{language}:";
        _path = path;
        _library = QualifiedName.Of(path);
        _paths = new ScanPaths(_extract, path, DartPaths.Of(_pathLibrary, _globLibrary));
        _suite = IsSuite(path);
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
        UnclosedMarks.Add(_extract, _scan, Unclosed, UnclosedOnItsLine);
        _extract.Generated = Generated();
        return _extract.Build() with { Surface = Surface() };
    }

    /// <summary>
    /// What the file shows the files that import it, as one digest: all its code but the bodies of its functions, which no type
    /// of another file is read of - Dart reads a function's type from its head alone, and a variable's from its initializer - and
    /// each test a function makes for its caller, which a call of it in another file declares.
    /// </summary>
    private ExtractSurface Surface()
    {
        var shown = new StringBuilder();
        var bodies = new Queue<(int Start, int Last)>(_hidden.OrderBy(body => body.Start));

        for (var at = 0; at < _scan.Count; at++)
        {
            Work.Step();

            while (bodies.TryPeek(out var body) && body.Start <= at)
            {
                bodies.Dequeue();
                at = Math.Max(at, body.Last);
            }

            if (at < _scan.Count)
            {
                shown.Append(_scan.Text(at)).Append('\n');
            }
        }

        shown.AppendJoin('\n', _made);
        return new ExtractSurface([], [new ExtractSurfaceRow(ExtractSurfaceKinds.Project, string.Empty, string.Empty, FileContentHash.HalfOf(FileContentHash.OfText(shown.ToString())), 0)]);
    }

    /// <summary>Why the file is generated: its name a generator's, or what its first lines say; <see langword="null"/> where it is not.</summary>
    private string? Generated()
        => GeneratedEndings.FirstOrDefault(ending => _path.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) is { } ending
            ? $"its name ends {ending}, as a generator names what it writes"
            : ScanComments.Generated(_scan);

    // ---- Directives: the library, its imports, exports and parts ----

    /// <summary>
    /// Each directive at the file's top: a <c>library</c>'s name; an <c>import</c> or an <c>export</c> of a file, and of the file
    /// each of its configurations names, as any of them may be the one taken; a <c>part</c> as an import of the part; a <c>part of</c> as
    /// the library the file's declarations are put in, an import of its file that shares its imports.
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
        var branches = new List<DartBranch>();
        var next = _scan.Next(uriAt);

        // import 'a.dart' if (dart.library.io) 'b.dart' - the first whose condition holds is taken, else the one before them all.
        while (_scan.Is(next, "if") && _scan.Is(_scan.Next(next), "("))
        {
            var asks = _scan.Next(next);
            var past = _scan.Past(asks);

            if (!IsText(past))
            {
                break;
            }

            if (Uri(past) is { } other)
            {
                conditions.Add(other);
                branches.Add(new DartBranch(string.Join(' ', _scan.Code(asks + 1, past - 1).Select(at => _scan.Text(at))), (int)_scan[past].Start, (int)_scan[past].End));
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

        if (branches.Count > 0)
        {
            Choices.Add(new DartChoice(uri, (int)_scan[uriAt].Start, branches));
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

        foreach (var target in conditions.Prepend(uri))
        {
            _extract.Import(File(target, line) with
            {
                Prefix = export ? null : prefix,
                Show = show,
                Hide = hide,
                Export = export,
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
    private IEnumerable<DartImportedLibrary> Libraries => [_pathLibrary, _globLibrary, _testLibrary, _blocLibrary, _goldenLibrary];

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

    // ---- Types ----

    /// <summary>
    /// A class, a mixin or an enum named at <paramref name="nameAt"/>: a type node over its head and body, its clauses'
    /// edges, and its members read in its own scope - a class alias (<c>class C = S with M;</c>) over its statement.
    /// </summary>
    private int Type(int start, int head, int nameAt, int end, ScanFrame frame, string subKind, List<string> modifiers, List<string> marks)
    {
        if (!_scan.IsName(nameAt) || Reserved.Contains(_scan.Text(nameAt)))
        {
            return _scan.Next(head);
        }

        var at = _scan.Next(nameAt);
        var parametersAt = at;

        if (_scan.Is(at, "<"))
        {
            at = _scan.AngleEnd(at, end);
        }

        if (subKind == "class" && _scan.Is(at, "="))
        {
            var stop = _scan.StatementEnd(at, end);
            var alias = DeclareType(start, head, _scan.LastOf(stop), frame, _scan.Text(nameAt), nameAt, subKind, modifiers, marks, signatureEnd: _scan.Is(_scan.LastOf(stop), ";") ? _scan.LastOf(stop) : stop);
            Code(alias, parametersAt, at);
            Clauses(alias, _scan.Next(at), stop, CodeEdgeKinds.Inherits);
            return stop;
        }

        var open = BodyOpen(at, end);

        if (open < 0)
        {
            return PassOver(head, _scan.StatementEnd(at, end));
        }

        var (inner, close) = _scan.Bounds(open, end);
        var name = _scan.Text(nameAt);
        var key = DeclareType(start, head, Math.Min(inner, _scan.Count - 1), frame, name, nameAt, subKind, modifiers, marks, signatureEnd: open);
        Code(key, parametersAt, at);
        Clauses(key, at, open, kind: null);
        Members(open, inner, frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name), subKind == "enum" ? key : null);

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
        var nameAt = -1;

        if (_scan.IsName(at) && !_scan.Is(at, "on"))
        {
            (name, nameAt) = (_scan.Text(at), at);
            at = _scan.Next(at);
        }

        var parametersAt = at;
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
        var key = DeclareType(start, head, Math.Min(inner, _scan.Count - 1), frame, named, nameAt, "extension", [], marks, signatureEnd: open, seenIn: hidden ? _library : null);
        var extended = ExtendedType(on, open);

        // One on its own type parameter extends every type that parameter may be: its bound's, or every value's.
        if (typeParameters.Contains(extended, StringComparer.Ordinal))
        {
            extended = BoundOf(parametersAt, end, extended) is { } bound && !typeParameters.Contains(bound, StringComparer.Ordinal) ? bound : ObjectType;
        }

        Code(key, parametersAt, open);

        // What it extends and whether it is private are its members', read later on the stack.
        using (_walks.Holding(
            () => (_extending, _privateExtension) = (extended, hidden),
            () => (_extending, _privateExtension) = (null, false)))
        {
            Members(open, inner, frame.Inside(frame.Qualify(named), frame.Qualify(named), key, named), enumKey: null);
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
        var nameAt = at;
        var nameLine = _scan[at].Line;
        var next = _scan.Next(at);

        if (_scan.Is(next, "<"))
        {
            next = _scan.AngleEnd(next, end);
        }

        var constructorAt = at;

        if (_scan.Is(next, ".") && _scan.IsName(_scan.Next(next)))
        {
            constructorAt = _scan.Next(next);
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
        var key = DeclareType(start, head, Math.Min(inner, _scan.Count - 1), frame, name, nameAt, "extensionType", modifiers, marks, signatureEnd: open);
        var inside = frame.Inside(frame.Qualify(name), frame.Qualify(name), key, name);
        Code(key, _scan.Next(nameAt), next);
        Clauses(key, _scan.Next(close), open, kind: null);

        // The representation: a field of its type, and the constructor that takes it.
        var representation = ParametersOf(_scan, next, close);
        var constructor = constructorAt == nameAt ? Unnamed : _scan.Text(constructorAt);

        foreach (var (fieldAt, type) in representation.Names)
        {
            var field = _scan.Text(fieldAt);
            var fieldKey = _extract.Add(new ExtractNode(Id(inside.Qualify(field)), CodeNodeKinds.Member, field, inside.Qualify(field), nameLine, _scan[close].EndLine, _scan.Signature(next + 1, close))
            {
                SubKind = "field",
                Scope = inside.Scope,
                Parent = key,
                Modifiers = ["final"],
                ValueType = type is "dynamic" ? null : type,
                SeenIn = IsPrivate(field) ? _library : null,
                At = PlaceOf(fieldAt),
            });

            Code(fieldKey, next + 1, fieldAt);
        }

        _extract.Add(new ExtractNode(Id(inside.Qualify(constructor)), CodeNodeKinds.Member, constructor, inside.Qualify(constructor), nameLine, _scan[close].EndLine, _scan.Signature(at, close + 1))
        {
            SubKind = CodeSubKinds.Constructor,
            Scope = inside.Scope,
            Parent = key,
            Modifiers = modifiers,
            MinArity = representation.Least,
            MaxArity = representation.Most,
            SeenIn = IsPrivate(constructor) ? _library : null,
            At = PlaceOf(constructorAt),
        });

        Members(open, inner, inside, enumKey: null);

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
        var key = DeclareType(start, head, last, frame, name, nameAt, "typedef", [], marks, signatureEnd: aliasEnd);

        Code(key, _scan.Next(head), nameAt);
        Code(key, _scan.Next(nameAt), aliasEnd);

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
    private QualifiedName DeclareType(int start, int head, int last, ScanFrame frame, string name, int nameAt, string subKind, List<string> modifiers, List<string> marks, int signatureEnd, QualifiedName? seenIn = null)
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
            At = nameAt >= 0 ? PlaceOf(nameAt) : null,
        });

        Code(key, start, head);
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
                var (names, past) = ChainAt(_scan, at, end);

                // The type is its last name's: one before it is an import's prefix.
                _extract.Reference(key, kind, _scan.Text(names[^1]), _scan[names[^1]].Line, at: PlaceOf(names[^1]));

                if (_scan.Is(past, "<"))
                {
                    var arguments = _scan.AngleEnd(past, end);
                    Code(key, past + 1, arguments - 1);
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
    /// values first, now - their walk on the stack.
    /// </summary>
    private void Members(int open, int inner, ScanFrame frame, QualifiedName? enumKey)
    {
        var at = enumKey is not null ? Values(open + 1, inner, frame, enumKey) : open + 1;
        _walks.Walk(at, inner, next => Declaration(next, inner, frame));
    }

    /// <summary>
    /// An enum's values from <paramref name="at"/>, to the <c>;</c> that ends them or the body's end: each a constant of
    /// the enum's type, a call of the constructor it names with what its arguments call; answers where its members begin.
    /// </summary>
    private int Values(int at, int inner, ScanFrame frame, QualifiedName enumKey)
    {
        var stop = ScanCalls.TopLevel(_scan, at, inner, ";", DartTypes);

        // What Dart itself gives the enum, which no code writes and code reads: each value, in the order they are written in, which no name says. What names one alone reads none of it.
        var values = _extract.Add(new ExtractNode(Id(frame.Qualify(Listed)), CodeNodeKinds.Member, Listed, frame.Qualify(Listed), _scan[at - 1].Line, _scan[at - 1].Line, $"static const List<{frame.Owner}> {Listed}")
        {
            SubKind = "constant",
            Scope = frame.Scope,
            Parent = enumKey,
            Modifiers = [CodeModifiers.Static],
            Written = [],
        });
        _extract.Ordered(values, CodeOrder.Listed);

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
                At = PlaceOf(name),

                // With the comma that ends it, which would else be the enum's own.
                Written = Compared ? [(_scan[pieceStart].Start, _scan[_scan.Is(pieceEnd, ",") ? pieceEnd : _scan.LastOf(pieceEnd)].End)] : null,

                // Its index is where it stands, whatever its constructor is given.
                Counted = Compared ? new CodeCounted(_scan[at].Start, Always: true) : null,
            });

            _extract.Ordered(values, CodeOrder.Listed, key);
            _extract.Reference(values, CodeEdgeKinds.Uses, _scan.Text(name), _scan[name].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.Own, key));
            Code(key, pieceStart, name);
            Code(key, _scan.Next(name), pieceEnd);

            // The constructor each value runs, said or not: the analyzer tells which at the value's own name.
            _extract.Reference(key, CodeEdgeKinds.Calls, Unnamed, _scan[name].Line, at: PlaceOf(name));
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

    /// <summary>What Dart calls itself: of a value called as a function, gone over, awaited, listened to, compared by its hash or turned into a text, and of a member it has not.</summary>
    private static readonly HashSet<string> CalledByDart = new(StringComparer.Ordinal) { "call", "iterator", "moveNext", "current", "then", "listen", "hashCode", "toString", "noSuchMethod" };

    /// <summary>Whether code may run <paramref name="node"/> and write no name of it: an operator, a type's unnamed constructor, which a source runs by its type's name (<see cref="Unnamed"/>), and what Dart calls itself (<see cref="CalledByDart"/>) of a value, by a member or an extension.</summary>
    internal static bool RunsUnnamed(ExtractNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.SubKind == "operator" || (node.SubKind == "constructor" && node.Name == Unnamed)
            || (node.SubKind is "method" or "getter" && node.Parent is not null && CalledByDart.Contains(node.Name) && !node.Modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal));
    }

    /// <summary>
    /// A function, a method, a getter, a setter or an operator, its name at <paramref name="nameAt"/> - an operator's
    /// <c>operator</c> - its type from <paramref name="typeStart"/>: a member node over its head and body, what its
    /// signature names, the member it overrides, and what its body calls.
    /// </summary>
    private int Callable(int start, int head, int typeStart, int nameAt, int end, ScanFrame frame, List<string> marks, List<string> modifiers, string subKind)
    {
        var name = _scan.Text(nameAt);
        var at = _scan.Next(nameAt);
        var placed = nameAt;

        // Where its type ends: before get, set or operator, else before its name.
        var typeEnd = subKind is "getter" or "setter" ? _scan.Previous(nameAt) : nameAt;

        if (subKind == "operator")
        {
            var symbol = ScanCalls.TopLevel(_scan, at, end, "(", null);
            name = "operator" + string.Concat(_scan.Code(at, symbol).Select(index => _scan.Text(index)));
            (placed, at) = (at, symbol);
        }
        else if (subKind == "setter")
        {
            name += "=";
        }

        var past = at;

        if (_scan.Is(at, "<"))
        {
            at = _scan.AngleEnd(at, end);
        }

        Parameters parameters;
        int signatureEnd;

        if (subKind == "getter")
        {
            parameters = new Parameters(null, null, []);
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
            At = PlaceOf(placed),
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

        if (body >= 0)
        {
            _hidden.Add((body, last));

            if (_testFile && _scan.Is(signatureEnd - 1, ")") && Handed(_scan.Match(signatureEnd - 1), body, last) is { } handed)
            {
                _handed[key] = handed;
            }
        }

        // Its annotations, its type, its parameters and its body: all its code but its own name.
        Code(key, start, subKind == "operator" ? nameAt : placed);
        Code(key, past, last + 1);

        return last + 1;
    }

    /// <summary>
    /// A constructor named at <paramref name="at"/> - its type's name, and <c>.name</c> where it has one: a member node
    /// named <c>new</c> or that name, what its initializers and body call, and the constructor a redirecting one names.
    /// </summary>
    private int Constructor(int start, int head, int at, int end, ScanFrame frame, List<string> marks, List<string> modifiers)
    {
        var name = Unnamed;
        var placed = at;
        var next = _scan.Next(at);

        if (_scan.Is(next, "."))
        {
            placed = _scan.Next(next);
            name = _scan.Text(placed);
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
            SubKind = CodeSubKinds.Constructor,
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = body >= 0 ? _scan[body].Line : null,
            Summary = ScanComments.Summary(_scan, start),
            Modifiers = [.. named, .. marks],
            MinArity = parameters.Least,
            MaxArity = parameters.Most,
            Prototype = named.Contains("external", StringComparer.Ordinal),
            SeenIn = IsPrivate(name) ? _library : null,
            At = PlaceOf(placed),
        });

        if (body >= 0)
        {
            _hidden.Add((body, last));
        }

        Code(key, start, at);
        Code(key, next, last + 1);
        return last + 1;
    }

    /// <summary>
    /// The variables or fields a declaration from <paramref name="typeStart"/> declares: each a member node of the type
    /// written before the first - or, where none is, the type its initializer makes - what its initializer calls.
    /// </summary>
    private int Variables(int start, int head, int typeStart, int end, ScanFrame frame, List<string> marks, List<string> modifiers)
    {
        // To its ; however many braces its values hold: a map, a set, a function's body.
        var stop = ArrowEnd(_scan, head - 1, end);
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
            var valueType = declaredType is "dynamic" ? null : declaredType;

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
                At = PlaceOf(nameAt),
            });

            // The declaration's annotations are its first variable's, and its type each one's.
            Code(key, pieceStart == firstStart ? start : typeStart, typeEnd);

            if (assign < pieceEnd)
            {
                Code(key, assign + 1, pieceEnd);
            }
        }

        return stop;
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

    /// <summary>The index past the expression that follows <paramref name="arrow"/>, an arrow's or a variable's: past its <c>;</c>, or at the bracket that closes what holds it.</summary>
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

    /// <summary>
    /// The type the list at <paramref name="less"/> bounds its type parameter <paramref name="name"/> by - the one its
    /// <c>extends</c> names - as an extended type is read; <see langword="null"/> where it bounds it by none.
    /// </summary>
    private string? BoundOf(int less, int end, string name)
    {
        var past = _scan.AngleEnd(less, end);

        foreach (var piece in ScanCalls.Split(_scan, less + 1, past - 1, DartTypes))
        {
            var at = _scan.Code(piece.Start, piece.End).FirstOrDefault(index => _scan.IsName(index) && !_scan.Is(index, "covariant"), -1);

            if (at >= 0 && string.Equals(_scan.Text(at), name, StringComparison.Ordinal))
            {
                var bound = _scan.Next(at);

                return _scan.Is(bound, "extends") && _scan.Next(bound) < piece.End ? ExtendedType(_scan.Next(bound), piece.End) : null;
            }
        }

        return null;
    }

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
    /// A callable's parameters: how many a call gives - its required positional and named ones the fewest - and the name each
    /// binds, by its index, with the type it is written with; none where it writes none, or a function's.
    /// </summary>
    private sealed record Parameters(int? Least, int? Most, IReadOnlyList<(int NameAt, string? Type)> Names);

    /// <summary>
    /// The parameters between the parentheses at <paramref name="open"/> and <paramref name="close"/>: positional ones, then
    /// <c>[...]</c> optional ones or <c>{...}</c> named ones, each with its type, its default and its modifiers; an
    /// initializing one (<c>this.x</c>, <c>super.x</c>) binds no name of its own, the field's being the one it names.
    /// </summary>
    private static Parameters ParametersOf(ScannedText scan, int open, int close)
    {
        var least = 0;
        var most = 0;
        var names = new List<(int, string?)>();

        void One(int start, int end, bool optional, bool named)
        {
            var at = Annotations(scan, start, end, null);

            if (at >= end)
            {
                return;
            }

            var required = false;

            while (scan.IsName(at) && ParameterModifiers.Contains(scan.Text(at)) && scan.Next(at) < end && scan.IsName(scan.Next(at)))
            {
                required |= scan.Is(at, "required");
                at = scan.Next(at);
            }

            most++;
            least += (named && required) || (!optional && !named) ? 1 : 0;

            var stop = Math.Min(ScanCalls.TopLevel(scan, at, end, "=", DartTypes), ScanCalls.TopLevel(scan, at, end, ":", DartTypes));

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
                    // A parameter written as a function - int compare(int a, int b) - is of no type a name writes.
                    function |= name >= 0 && scan.Is(index, "(") && scan.Previous(index) == name;
                    index = Math.Min(scan.Past(index), stop) - 1;
                }
                else if (scan.IsName(index) && !scan.Is(index, "Function"))
                {
                    name = index;
                }
            }

            if (name >= 0)
            {
                names.Add((name, function ? null : TypeKey(scan, at, name)));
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

        return new Parameters(least, most, names);
    }

    // ---- The names a declaration's code writes ----

    /// <summary>Whether the name at <paramref name="at"/> is one of Dart's reserved words, and no member after a dot.</summary>
    private static bool IsWord(ScannedText scan, int at) => Reserved.Contains(scan.Text(at)) && !IsMember(scan, scan.Previous(at));

    /// <summary>Where the token at <paramref name="at"/> begins in the file's text, as the analyzer names a place by the name written there.</summary>
    private int PlaceOf(int at) => PlaceOf(_scan, at);

    private static int PlaceOf(ScannedText scan, int at) => checked((int)scan[at].Start);

    /// <summary>The code of the declaration of <paramref name="key"/> from <paramref name="from"/> to <paramref name="to"/>, its own name left out by who asks (<see cref="Calls"/>).</summary>
    private void Code(QualifiedName key, int from, int to) => Calls(_text, from, to, key);

    /// <summary>
    /// Each name the tokens of <paramref name="text"/> from <paramref name="from"/> to <paramref name="to"/> write, and each
    /// operator they may run, as a reference of the node of <paramref name="key"/> at its place in the file: a call where an
    /// argument list follows it, a use else. What a name is of - a declaration, a type, a local, nothing - is no text's to
    /// say: the analyzer says it of the place (<see cref="DartResolver"/>), and one it says nothing of links nothing. A string's
    /// interpolations are read as text of their own and a test framework's test calls as nodes of their own.
    /// </summary>
    /// <remarks>
    /// The code a run holds that is read as code of its own - an interpolation's, a test call's - is a run on a stack of
    /// the reading's own (<see cref="CodeRun"/>), read before the run it stands in goes on: in the order the text writes it,
    /// and never a call into the reading, so no nesting of them reaches past its stack.
    /// </remarks>
    private void Calls(InterpolatedText text, int from, int to, QualifiedName key)
    {
        var runs = new Stack<CodeRun>();
        runs.Push(new CodeRun(text, from, to, key));

        while (runs.TryPeek(out var run))
        {
            if (run.At >= run.To || run.At >= run.Text.Scan.Count)
            {
                runs.Pop();
                continue;
            }

            _extract.Here = run.Text.Scan[run.At].Start;
            run.At = CallAt(run, runs) + 1;
        }
    }

    /// <summary>One run of code <see cref="Calls"/> reads (<see cref="ScanRun{TKey, TLocals}"/>), with what tells a test it holds.</summary>
    private sealed class CodeRun : ScanRun<QualifiedName, int>
    {
        /// <summary>A run of <paramref name="text"/> from <paramref name="from"/> to <paramref name="to"/>.</summary>
        public CodeRun(InterpolatedText text, int from, int to, QualifiedName key)
            : base(text, from, to, key, 0)
        {
        }

        /// <summary>A run of the whole of the text <paramref name="scanned"/> scans, once it is reached.</summary>
        public CodeRun(Func<InterpolatedText> scanned, QualifiedName key)
            : base(scanned, key, 0)
        {
        }

        /// <summary>
        /// Whether its code says a test's description, in which a call makes no test: a test's name is its description, written
        /// whole, so no text is part of two names, however they nest.
        /// </summary>
        public bool Describes { get; init; }

        /// <summary>Where the loop it stands in, or last stood in, ends: what it makes before that it may make many times.</summary>
        public int LoopEnd { get; set; }

        /// <summary>Where the local function it stands in, or last stood in, ends: what it makes before that is made where that is called.</summary>
        public int LocalEnd { get; set; }

        /// <summary>Where the pattern it stands in, or last stood in, ends: a name an argument list seems to follow there names the type it matches, and makes none.</summary>
        public int PatternEnd { get; set; }

        /// <summary>The patterns the arms of the switch expressions it stands in match by, by where each begins, with where it ends.</summary>
        public Dictionary<int, int> Arms { get; } = [];
    }

    /// <summary>
    /// Reads the token where <paramref name="run"/> stands, as <see cref="Calls"/> reads each, stacking on
    /// <paramref name="runs"/> the code it holds that is read as code of its own; answers the index of the last token it
    /// read, the run going on past it.
    /// </summary>
    private int CallAt(CodeRun run, Stack<CodeRun> runs)
    {
        var text = run.Text;
        var scan = text.Scan;
        var at = run.At;
        var to = run.To;
        var key = run.Key;
        var token = scan[at];

        if (run.Arms.Remove(at, out var armEnd))
        {
            run.PatternEnd = Math.Max(run.PatternEnd, armEnd);
        }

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
                    runs.Push(new CodeRun(() => DartLexer.Scan(scan.Source, spanStart, spanEnd, text.Lines, text.Closes), key) { Describes = run.Describes });
                }
            }

            return at;
        }

        if (token.Kind != ScanTokenKind.Name)
        {
            // A closure kept - in a variable, or handed back - runs where it is called, as a local function does: what it
            // makes is made there. One in another ends before that does.
            if (_testFile && at >= run.LocalEnd && scan.Is(at, "(") && scan.Match(at) is var close and > 0 && OpensClosure(scan, at, close)
                && scan.Previous(at) is var before and >= 0 && (scan.Is(before, "=") || scan.Is(before, "return")))
            {
                run.LocalEnd = Body(scan, close + 1, to).Last;
            }
            else if (scan.Is(at, "{") && IsSwitchExpression(scan, at))
            {
                foreach (var (armStart, armStop) in ScanCalls.Split(scan, at + 1, scan.CloseOf(at), DartTypes))
                {
                    run.Arms[armStart] = PatternEnd(scan, armStart, armStop);
                }
            }
            else if (OperatorAt(scan, at) is { } symbol)
            {
                // Asked for, never named: a text cannot tell a type's list from a comparison, nor a value from a dynamic one.
                _extract.Reference(key, CodeEdgeKinds.Calls, symbol, token.Line, probe: true, at: PlaceOf(scan, at));

                // What is indexed to be changed in place is read there too: list[0] += 1.
                if (symbol == Index && (_incremented.Contains((scan, at)) || Compounds(scan, scan.Past(at))))
                {
                    _extract.Reference(key, CodeEdgeKinds.Uses, symbol, token.Line, probe: true, at: PlaceOf(scan, at));
                }
                else if (symbol is "operator+" or "operator-" && at + 1 < scan.Count && scan[at].Start + 1 == scan[at + 1].Start && scan.Text(at) == scan.Text(at + 1) && Incremented(scan, scan.Next(at + 1)) is var target and >= 0)
                {
                    _incremented.Add((scan, target));
                }
            }

            return at;
        }

        var word = scan.Text(at);

        if (_testFile && word is "for" or "while" or "do")
        {
            Loop(run, word);
        }

        if (word is "case")
        {
            run.PatternEnd = Math.Max(run.PatternEnd, PatternEnd(scan, scan.Next(at), to));
        }
        else if (word is "var" or "final")
        {
            run.PatternEnd = Math.Max(run.PatternEnd, Destructured(scan, at));
        }

        if (word is "super" or "this" && scan.Is(scan.Next(at), "(") && !IsMember(scan, scan.Previous(at)))
        {
            var open = scan.Next(at);
            _extract.Reference(key, CodeEdgeKinds.Calls, Unnamed, token.Line, ScanCalls.CallArity(scan, open, scan.CloseOf(open), DartCalls), new ExtractQualifier(word == "super" ? CodeQualifierKinds.Base : CodeQualifierKinds.This), at: PlaceOf(scan, at));
            return at;
        }

        if (IsWord(scan, at))
        {
            return at;
        }

        var member = IsMember(scan, scan.Previous(at));

        // What the names before it lead to: a value or a type its place says, or the type this one is built on.
        var on = !member ? null : new ExtractQualifier(scan.Is(scan.Previous(scan.Previous(at)), "super") ? CodeQualifierKinds.Base : CodeQualifierKinds.Value);

        // What a type is matched by - Circle(:r) - is no call; a constant's constructor in a pattern is: const Circle(1).
        if ((at < run.PatternEnd && !scan.Is(scan.Previous(at), "const")) || ScanCalls.At(scan, at, member ? DartMemberCalls : DartCalls) is not { } call)
        {
            _extract.Reference(key, CodeEdgeKinds.Uses, word, token.Line, qualifier: on, at: PlaceOf(scan, at));

            // What is changed in place is read there too, which the analyzer says of the write alone: count += 1, count++.
            if (Compounds(scan, scan.Next(at)) || _incremented.Contains((scan, at)))
            {
                _extract.Reference(key, CodeEdgeKinds.Uses, word, token.Line, probe: true, at: PlaceOf(scan, at));
            }

            return at;
        }

        if (_testFile && !member && at >= run.LocalEnd && IsLocalFunction(scan, scan.Previous(at), call))
        {
            // One in another ends before that does, so a stretch of code is passed over once, however they nest.
            run.LocalEnd = Body(scan, call.Close + 1, to).Last;
        }

        // A test call is a node of its own, what its arguments call its own - those before its description, the code that
        // says that, and those after it, each a run read next.
        if (_testFile && !run.Describes && Test(scan, at, call, run) is { } test)
        {
            runs.Push(new CodeRun(text, test.Described.End, call.Close, test.Key));
            runs.Push(new CodeRun(text, test.Described.Start, test.Described.End, test.Key) { Describes = true });
            runs.Push(new CodeRun(text, scan.Next(at), test.Described.Start, test.Key));
            _extract.Reference(test.Key, CodeEdgeKinds.Calls, word, token.Line, call.Arity, at: PlaceOf(scan, at));
            return call.Close;
        }

        // for (final name in names) and names.forEach((name) {}) alike.
        if (member && word is "forEach" or "map")
        {
            run.LoopEnd = Math.Max(run.LoopEnd, call.Close);
        }

        _extract.Reference(key, CodeEdgeKinds.Calls, word, token.Line, call.Arity, on, at: PlaceOf(scan, at));

        return at;
    }

    /// <summary>The operator an index runs, as a type declares it.</summary>
    internal const string Index = "operator[]";

    /// <summary>Whether what begins at <paramref name="at"/>, after a value, changes it in place: <c>+=</c> and its kind, <c>??=</c>, <c>++</c> and <c>--</c>.</summary>
    private static bool Compounds(ScannedText scan, int at)
    {
        if (at >= scan.Count || scan.Is(at, "??="))
        {
            return at < scan.Count;
        }

        var last = at;

        while (last + 1 < scan.Count && last - at < LongestCompound - 1 && scan[last].Length == 1 && scan[last].Start + 1 == scan[last + 1].Start && scan[last].Kind == ScanTokenKind.Punctuation && !scan.Is(last, "="))
        {
            if (scan.Text(last) is not ("+" or "-" or "*" or "/" or "~" or "%" or "&" or "|" or "^" or "<" or ">"))
            {
                return false;
            }

            if (last == at && scan.Text(at) is "+" or "-" && scan.Text(at + 1) == scan.Text(at))
            {
                return true;
            }

            last++;
        }

        return last > at && scan.Is(last, "=");
    }

    /// <summary>The length of Dart's longest operator that changes a value in place, <c>&gt;&gt;&gt;=</c>.</summary>
    private const int LongestCompound = 4;

    /// <summary>
    /// Where the last name or index stands of the target that begins at <paramref name="at"/>, after <c>++</c> or <c>--</c>: what is changed in place, and
    /// so read too. -1 where none is: a call's answer, or no target at all, as after <c>count++</c>.
    /// </summary>
    private static int Incremented(ScannedText scan, int at)
    {
        var target = -1;

        if (at < scan.Count && scan.Is(at, "("))
        {
            at = scan.Past(at);
        }
        else if (at < scan.Count && scan.IsName(at))
        {
            target = scan.Is(at, "this") || scan.Is(at, "super") ? -1 : at;
            at = scan.Next(at);
        }
        else
        {
            return -1;
        }

        while (at < scan.Count)
        {
            if (IsMember(scan, at) && scan.IsName(scan.Next(at)))
            {
                target = scan.Next(at);
                at = scan.Next(target);
            }
            else if (scan.Is(at, "["))
            {
                target = at;
                at = scan.Past(at);
            }
            else if (scan.Is(at, "("))
            {
                target = -1;
                at = scan.Past(at);
            }
            else if (scan.Is(at, "!") && !scan.Is(at + 1, "=") || (scan.Is(at, "?") && scan.Is(scan.Next(at), "[")))
            {
                at = scan.Next(at);
            }
            else
            {
                break;
            }
        }

        return target;
    }

    /// <summary>
    /// The name of the first parameter of the function whose parameters open at <paramref name="open"/>, where it is given by its place and the body, from
    /// <paramref name="body"/> to <paramref name="last"/>, writes that name once: what it is there is what its caller gives, neither set anew nor hidden by
    /// another of its name. Null where it is none.
    /// </summary>
    private string? Handed(int open, int body, int last)
    {
        if (open < 0 || Arguments(_scan, open) is not [var (start, end), ..] || _scan.Is(start, "{") || _scan.Is(start, "["))
        {
            return null;
        }

        var name = -1;

        for (var at = start; at < end && !_scan.Is(at, "="); at = _scan.Next(at))
        {
            name = _scan.IsName(at) ? at : name;
        }

        if (name < 0)
        {
            return null;
        }

        var written = 0;

        for (var at = body; at <= last && written < 2; at++)
        {
            Work.Step();
            written += _scan.Is(at, _scan.Text(name)) ? 1 : 0;
        }

        return written == 1 ? _scan.Text(name) : null;
    }


    /// <summary>
    /// Where the pattern the <c>var</c> or <c>final</c> at <paramref name="at"/> declares by ends - <c>var Point(:x) = p</c>,
    /// <c>final [first, ...] = items</c>, <c>for (final MapEntry(:key) in entries)</c> - or <paramref name="at"/> where it declares by a name.
    /// </summary>
    private static int Destructured(ScannedText scan, int at)
    {
        var first = scan.Next(at);

        if (scan.Opens(first))
        {
            return scan.Past(first);
        }

        // Past an import's prefix: final shapes.Circle(:r) = c.
        while (scan.IsName(first) && scan.Is(scan.Next(first), "."))
        {
            first = scan.Next(scan.Next(first));
        }

        return ScanCalls.At(scan, first, DartMemberCalls) is { } call && (scan.Is(scan.Next(call.Close), "=") || scan.Is(scan.Next(call.Close), "in")) ? call.Close : at;
    }

    /// <summary>
    /// The operator that may begin at <paramref name="at"/>, one a type may declare, as a declaration of it is named; null where
    /// none does - a generator's star, a list's bracket, a word's own mark. A later character of one is none of its own.
    /// </summary>
    private static string? OperatorAt(ScannedText scan, int at)
    {
        if (scan[at].Length != 1 || (at > 0 && scan[at - 1] is var before && before.Start + before.Length == scan[at].Start && Continues(scan.Text(at - 1), scan.Text(at))))
        {
            return null;
        }

        var previous = scan.Previous(at);

        return scan.Text(at) switch
        {
            // An index, where what it is of stands before it: a list's begins a value.
            "[" => previous >= 0 && ((scan.IsName(previous) && !IsWord(scan, previous)) || scan.Is(previous, ")") || scan.Is(previous, "]") || scan.Is(previous, "?") || scan.Is(previous, "!")
                || scan.Is(previous, "this") || scan.Is(previous, "super") || scan.Is(previous, "..") || scan.Is(previous, "?..")) ? Index : null,
            "*" => scan.Is(previous, "sync") || scan.Is(previous, "async") || scan.Is(previous, "yield") ? null : "operator*",
            "=" => Follows("=") ? "operator==" : null,
            "!" => Follows("=") ? "operator==" : null,
            "&" => Follows("&") ? null : "operator&",
            "|" => Follows("|") ? null : "operator|",
            "~" => Follows("/") ? "operator~/" : "operator~",
            "<" => Follows("<") ? "operator<<" : Follows("=") ? "operator<=" : "operator<",
            ">" => Follows(">") ? "operator>>" : Follows("=") ? "operator>=" : "operator>",
            "+" or "-" or "/" or "%" or "^" => "operator" + scan.Text(at),
            _ => null,
        };

        bool Follows(string next) => at + 1 < scan.Count && scan[at].Start + 1 == scan[at + 1].Start && scan.Is(at + 1, next);

        static bool Continues(string first, string second) => (first, second) switch
        {
            (_, "=") => first is "=" or "!" or "<" or ">" or "+" or "-" or "*" or "/" or "%" or "&" or "|" or "^" or "~",
            ("~", "/") => true,
            _ => first == second && first is "&" or "|" or "<" or ">" or "+" or "-",
        };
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

    /// <summary>Whether the token at <paramref name="at"/> makes what follows it a member of what precedes it: <c>.</c>, <c>?.</c>, <c>..</c>, <c>?..</c>.</summary>
    private static bool IsMember(ScannedText scan, int at) => at >= 0 && at < scan.Count && Accessors.Contains(scan.Text(at));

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

    /// <summary>Whether the brace at <paramref name="open"/> holds a switch expression's arms: a <c>switch</c>'s parenthesis before it, and no <c>case</c> or <c>default</c> a statement's would begin with.</summary>
    private static bool IsSwitchExpression(ScannedText scan, int open)
        => scan.Previous(open) is var close && scan.Is(close, ")") && scan.Match(close) is var paren and >= 0 && scan.Is(scan.Previous(paren), "switch")
            && !scan.Is(scan.Next(open), "case") && !scan.Is(scan.Next(open), "default") && !scan.Is(scan.Next(open), "}");

    /// <summary>
    /// Whether the call at <paramref name="call"/>, after <paramref name="previous"/>, declares a local function: a body
    /// follows its parameters, and a type or a statement's start comes before its name - never a guard, whose arrow follows it.
    /// </summary>
    private static bool IsLocalFunction(ScannedText scan, int previous, ScannedCall call)
        => scan.Next(call.Close) is var after
            && (scan.Is(after, "{") || scan.Is(after, "=>") || scan.Is(after, "async") || (scan.Is(after, "sync") && scan.Is(scan.Next(after), "*")))
            && (previous < 0 || scan.Is(previous, ";") || scan.Is(previous, "{") || scan.Is(previous, "}") || scan.Is(previous, "void") || scan.Is(previous, ">") || scan.Is(previous, "?") || scan.Is(previous, ")")
                || (scan.IsName(previous) && !IsWord(scan, previous) && !scan.Is(previous, "when")));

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
    private ((int Start, int End) Described, QualifiedName Key)? Test(ScannedText scan, int at, ScannedCall call, CodeRun run)
    {
        var word = scan.Text(at);
        var parent = run.Key;
        var place = _groups.GetValueOrDefault(parent);

        if (call.Close >= scan.Count || !IsTestCall(scan, at, word))
        {
            return null;
        }

        var pieces = Arguments(scan, call.Open);

        // Its description is the first argument that is given by its place, and not by a name.
        if (pieces.FindIndex(piece => !IsNamed(scan, piece.Start)) is not (var first and >= 0))
        {
            return null;
        }

        // One given a closure first is no framework's. It is spelled out, whole, only then.
        var (begins, ends) = pieces[first];

        if (IsClosure(scan, begins) || scan.Signature(begins, ends) is not { Length: > 0 } name)
        {
            return null;
        }

        place ??= new TestPlace(_file, parent, IsMain(parent));

        var line = scan[at].Line;
        var group = word == "group";
        var named = place.Named && at >= run.LocalEnd;
        var title = WrittenStrings.Of(scan, begins, ends);
        var cases = at < run.LoopEnd || pieces.Exists(piece => IsNamed(scan, piece.Start) && scan.Is(piece.Start, "variant"));
        List<string> tags = [.. pieces.Where(piece => IsNamed(scan, piece.Start) && scan.Is(piece.Start, "tags")).SelectMany(piece => Texts(scan, Value(scan, piece.Start), piece.End))];

        // Declared outside main's own code, it is run in the groups its caller is in, which no text here says.
        var around = named ? place.Group : TitledGroup.InCaller(place.Group);
        var listed = group ? null : TitledGroup.Test([CodeTestFrameworks.Dart], around, title, cases, tags);

        var qualified = _extract.Node(parent).Qualified.Under(name);
        var titled = first == 0 && scan == _scan && scan.Next(begins) >= ends && _handed.TryGetValue(parent, out var handed) && scan.Is(begins, handed);

        if (!IsMain(place.Function))
        {
            _made.Add($"{qualified}\n{string.Join('.', Written(scan, at) ?? [word])}\n{titled}\n{cases}");
        }

        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, line, scan[call.Close].EndLine, ExtractText.Signature($"{word}({name})"))
        {
            SubKind = group ? "testGroup" : "test",
            Scope = _library,
            Parent = parent,
            Summary = scan == _scan ? ScanComments.Summary(scan, at) : null,
            Test = true,
            Only = pieces.Exists(piece => IsNamed(scan, piece.Start) && scan.Is(piece.Start, "solo") && Value(scan, piece.Start) is var solo && scan.Is(solo, "true") && scan.Next(solo) >= piece.End),
            Listed = listed,
            Skips = ScanCalls.MaySkip(scan, at, call.Close, marks: group),

            // Where the framework's name is written: what the analyzer binds it to says whether it is one.
            At = PlaceOf(scan, at),

            // Declared by another function than main, it runs where that function is called: each test of a file whose
            // main calls checksStore(make) runs the tests checksStore declares.
            WithHolder = !IsMain(place.Function),
            TitledByCaller = titled,
        });

        _extract.Registers(scan[at].Start, scan[call.Close].End, group);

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

        return ((begins, ends), key);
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

    /// <summary>Whether <paramref name="name"/> is private to its library: it begins with <c>_</c>.</summary>
    private static bool IsPrivate(string name) => name.StartsWith('_');

    /// <summary>Whether <paramref name="name"/> is written as a type's is: its first letter, past any <c>_</c> or <c>$</c>, a capital.</summary>
    /// <param name="name">A name.</param>
    internal static bool IsTypeName(string name) => name.TrimStart('_', '$') is { Length: > 0 } trimmed && char.IsUpper(trimmed[0]);

    /// <summary>The id of a declaration of the qualified name <paramref name="qualified"/>.</summary>
    private QualifiedName Id(QualifiedName qualified) => qualified.Prepend(_prefix);

}
