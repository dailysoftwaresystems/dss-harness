using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.Codebase.Pytest;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// One Python file's reading over the structural scanner: its module, a namespace named by the dotted path the file is
/// written at - a package's <c>__init__.py</c> its directory's - and one open scope, every name of which an importer may
/// reach; what stands at its top and in its classes - each <c>class</c> a type, each <c>def</c> and <c>async def</c> a function
/// or a method, <c>__init__</c> a constructor, each name assigned at the top or in a class a constant or a field, a target
/// list's each, each attribute a method assigns through <c>self</c> or <c>cls</c> a field of its class, each <c>type</c>
/// alias a type, nested classes and functions kept with the node that holds them - with its lines, signature and summary;
/// its imports - a bare module looked for by the package layout and its roots, a relative one beside the file - each name
/// they bind for the code of the declaration they are written in; its base lists, the first an <c>inherits</c> and the others
/// <c>mixesIn</c>; each call a body makes by its name and arity, with what its receiver is where the code says - <c>self</c>,
/// <c>cls</c>, <c>super()</c>, a class, what an import reaches - and the head and each member of a chain on its way, each
/// class a call makes where the code writes a capitalized name, each type an annotation, a string annotation, an
/// <c>isinstance</c>, an <c>except</c> or a <c>case</c>'s class pattern names, each attribute and name a body reads without
/// calling it and does not bind - a local, a parameter, a lambda's, a comprehension's or a closure's being the code's own -
/// each decorator's code, the name it calls with what it decorates a call, each string literal the file holds and each path its
/// code makes (<see cref="PythonPaths"/>), and what a call names by a string - an attribute, a module, a fixture, what a mock takes
/// the place of (<see cref="Asks"/>); what is run before the file's own top (<see cref="RunBefore"/>); the tests the runners collect, with what each lists one by - a pytest file's <c>test*</c>
/// functions and <c>Test*</c> classes, a <c>TestCase</c> subclass wherever it is declared, a test class's <c>test*</c> methods, and
/// any other class's, for the test classes built on it - each fixture a parameter of a test or of a fixture names a reference of it,
/// but a name a parameter set gives in its place; what is run with what holds it and never by its name - a special method, a set-up,
/// a hook, a fixture used for every test.
/// </summary>
/// <remarks>
/// Python's blocks are made by indentation, which is no token: each token says its line, and the reader finds its column
/// from where it begins, past the last form feed its line's blanks hold (<see cref="Margin"/>). A statement ends where the next
/// logical line begins - the first token on a later line outside every bracketed group, one a backslash ending its line's code
/// does not continue (<see cref="Continued"/>) - that starts no deeper than the statement's own column: the next
/// statement of its block, or the dedent that ends the block. A header's suite is deeper than its header, and so is passed
/// over whole, however deep it nests; the suite itself is the statements that begin at one column, or the simple statements
/// of the header's own line. The file's logical lines and where each one's block ends are found once, in one pass with a
/// stack of the lines still open (<see cref="Lines"/>), so where a statement ends is looked up, never walked again by each
/// block it is nested in. A decorator's line belongs to the declaration it stands above. Each block's statements are read
/// in a walk of the reader's stack (<see cref="ScanStack"/>), never a call into the reading from inside one, so a block nested
/// any depth is read in the order the text writes it and no nesting reaches past the reader's stack. A function's body is a
/// scope of its own, closed, whose parent is the function or the module around it and never a class (<see cref="ExtractScope"/>),
/// as Python looks a body's names up. A declaration's head and body are read once every declaration of the file is made, each
/// before the declarations it holds, the functions around a body open while it is read, so a closure's names are its own
/// (<see cref="Bodies"/>): a run over its tokens (<see cref="Calls"/>) that passes a nested declaration over whole, at once, and
/// what a statement keeps to itself - a name declared, an annotation, an import, a pattern's captures - marked as it is read
/// (<see cref="Keep"/>), so each token is read once, by the one node it is the code of. The module is the namespace its names are
/// declared in; what its top does outside its declarations is the code of one node besides, <c>(module)</c>, made where a reference
/// first needs it (<see cref="TopCode"/>).
/// </remarks>
internal sealed class PythonReading
{
    /// <summary>
    /// The words of the language: no call is made by them and no value the code reads. Its soft keywords - <c>match</c>,
    /// <c>case</c>, <c>type</c> - are names, a keyword only where they head a statement of their own (<see cref="CompoundAt"/>,
    /// <see cref="TypeAlias"/>): a function or a variable may be named by one.
    /// </summary>
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "and", "as", "assert", "async", "await", "break", "class", "continue", "def", "del", "elif", "else", "except", "finally", "for", "from", "global", "if",
        "import", "in", "is", "lambda", "nonlocal", "not", "or", "pass", "raise", "return", "try", "while", "with", "yield",
    };

    /// <summary>The names the language and its standard library answer to, which every file sees and the repository does not: no call a reference names.</summary>
    private static readonly HashSet<string> Builtins = new(StringComparer.Ordinal)
    {
        "True", "False", "None", "NotImplemented", "Ellipsis", "abs", "aiter", "all", "anext", "any", "ascii", "bin", "bool", "breakpoint", "bytearray",
        "bytes", "callable", "chr", "classmethod", "compile", "complex", "delattr", "dict", "dir", "divmod", "enumerate", "eval", "exec", "filter",
        "float", "format", "frozenset", "getattr", "globals", "hasattr", "hash", "hex", "id", "input", "int", "isinstance", "issubclass", "iter", "len", "list",
        "locals", "map", "max", "memoryview", "min", "next", "object", "oct", "open", "ord", "pow", "print", "property", "range", "repr", "reversed",
        "round", "set", "setattr", "slice", "sorted", "staticmethod", "str", "sum", "super", "tuple", "type", "vars", "zip", "__import__", "__name__",
        "ArithmeticError", "AssertionError", "AttributeError", "BaseException", "BufferError", "EOFError", "Exception", "FileExistsError",
        "FileNotFoundError", "FloatingPointError", "GeneratorExit", "ImportError", "IndentationError", "IndexError", "KeyError", "KeyboardInterrupt",
        "LookupError", "MemoryError", "ModuleNotFoundError", "NameError", "NotImplementedError", "OSError", "OverflowError", "RecursionError",
        "ReferenceError", "RuntimeError", "StopAsyncIteration", "StopIteration", "SyntaxError", "SystemError", "SystemExit", "TabError", "TypeError",
        "UnboundLocalError", "UnicodeDecodeError", "UnicodeEncodeError", "UnicodeError", "UnicodeTranslateError", "ValueError", "ZeroDivisionError",
    };

    /// <summary>
    /// What pytest's decorators are, by the dotted name an import of their package reaches them by: a fixture - pytest's own, and
    /// pytest-asyncio's for a coroutine - and a parameter set, whose names a test is given in place of a fixture of each name. Each
    /// is known by what binds the decorator's head, an import of the package, never by the last name it is written with.
    /// </summary>
    private static readonly HashSet<string> FixtureDecorators = new(StringComparer.Ordinal) { "pytest.fixture", "pytest.yield_fixture", "pytest_asyncio.fixture" };

    /// <inheritdoc cref="FixtureDecorators"/>
    private const string ParameterSets = "pytest.mark.parametrize";

    /// <summary>
    /// What else makes several cases of a test, by its decorator's dotted name: those of parameterized, ddt and absl, the libraries
    /// that do for unittest what a parameter set does for pytest.
    /// </summary>
    private static readonly HashSet<string> CaseDecorators = new(StringComparer.Ordinal)
    {
        "parameterized.parameterized", "parameterized.parameterized.expand", "ddt.data", "ddt.idata", "ddt.file_data",
        "absl.testing.parameterized.parameters", "absl.testing.parameterized.named_parameters", "absl.testing.parameterized.product",
    };

    /// <summary>
    /// What pytest and pytest-mock give a test or a fixture by a parameter's name, by the dotted name of what it is, as an import would
    /// reach it: what the code asks of it is known as a call of an imported name is (<see cref="Named"/>).
    /// </summary>
    internal const string Request = "pytest.FixtureRequest";

    /// <inheritdoc cref="Request"/>
    private const string
        MonkeyPatch = "pytest.MonkeyPatch",
        Mocker = "pytest_mock.MockerFixture";

    /// <summary>The names of the parameters that are given each (<see cref="Request"/>).</summary>
    private static readonly Dictionary<string, string> Served = new(StringComparer.Ordinal)
    {
        ["request"] = Request,
        ["monkeypatch"] = MonkeyPatch,
        ["mocker"] = Mocker,
        ["class_mocker"] = Mocker,
        ["module_mocker"] = Mocker,
        ["package_mocker"] = Mocker,
        ["session_mocker"] = Mocker,
    };

    /// <summary>The calls whose arguments each name a fixture by a string: pytest's mark and its request's, and those that put a fixture among a parameter set's values.</summary>
    private static readonly HashSet<string> FixtureCalls = new(StringComparer.Ordinal)
    {
        "pytest.mark.usefixtures", Request + ".getfixturevalue", "pytest.lazy_fixture", "pytest_lazyfixture.lazy_fixture", "pytest_lazyfixtures.lf",
    };

    /// <summary>The calls whose first argument names a module they import by a string.</summary>
    private static readonly HashSet<string> ModuleCalls = new(StringComparer.Ordinal)
    {
        "importlib.import_module", "importlib.__import__", "builtins.__import__", "pytest.importorskip", RunModule,
    };

    /// <summary>The one of <see cref="ModuleCalls"/> that runs its module as a program: a package's <c>__main__</c>, where it names a package.</summary>
    private const string RunModule = "runpy.run_module";

    /// <summary>
    /// The calls whose first argument, where it is a string, names a declaration by its module's dotted path and its own name after it:
    /// what a mock takes the place of - <c>patch("shop.cart.total")</c> - and what the standard library finds so; each with whether a
    /// name the code computes there finds a declaration, as none that only takes its place does.
    /// </summary>
    private static readonly Dictionary<string, bool> TargetCalls = new(StringComparer.Ordinal)
    {
        ["unittest.mock.patch"] = false,
        ["unittest.mock.patch.dict"] = false,
        ["mock.patch"] = false,
        ["mock.patch.dict"] = false,
        [Mocker + ".patch"] = false,
        [Mocker + ".patch.dict"] = false,
        [MonkeyPatch + ".setattr"] = false,
        [MonkeyPatch + ".delattr"] = false,
        ["pkgutil.resolve_name"] = true,
        ["pydoc.locate"] = true,
    };

    /// <summary>
    /// The calls an argument of which names an attribute by a string, by which it is: <c>getattr(cart, "total")</c> reads it as
    /// <c>cart.total</c> does, and <c>patch.object(cart, "total")</c> puts another in its place.
    /// </summary>
    private static readonly Dictionary<string, int> AttributeCalls = new(StringComparer.Ordinal)
    {
        ["builtins.getattr"] = 1,
        ["builtins.setattr"] = 1,
        ["builtins.delattr"] = 1,
        ["builtins.hasattr"] = 1,
        [AttributeGetter] = 0,
        ["operator.methodcaller"] = 0,
        ["unittest.mock.patch.object"] = 1,
        ["mock.patch.object"] = 1,
        [Mocker + ".patch.object"] = 1,
        [Mocker + ".spy"] = 1,
        [MonkeyPatch + ".setattr"] = 1,
        [MonkeyPatch + ".delattr"] = 1,
    };

    /// <summary>The one of <see cref="AttributeCalls"/> each argument of which names one, a chain of them where dots part it.</summary>
    private const string AttributeGetter = "operator.attrgetter";

    /// <summary>
    /// Those of <see cref="AttributeCalls"/> the language answers to, marked where the code computes the name, each with whether it
    /// finds the attribute then: one that sets it, takes it away or asks whether it is there calls none.
    /// </summary>
    private static readonly Dictionary<string, bool> ComputedAttributes = new(StringComparer.Ordinal)
    {
        ["builtins.getattr"] = true,
        ["builtins.setattr"] = false,
        ["builtins.delattr"] = false,
        ["builtins.hasattr"] = false,
        [AttributeGetter] = true,
        ["operator.methodcaller"] = true,
    };

    /// <summary>
    /// The calls that find or make declarations while the code runs, whatever they are given, by what a mark says of each and the kind
    /// it is of. Code a string holds may name any declaration its module sees, so <c>eval</c> and <c>exec</c> are among them.
    /// </summary>
    private static readonly Dictionary<string, (string Why, string Kind)> Finders = new(StringComparer.Ordinal)
    {
        ["builtins.eval"] = ("a call of eval or exec: code a string holds", ComputedCode),
        ["builtins.exec"] = ("a call of eval or exec: code a string holds", ComputedCode),
        ["builtins.globals"] = ("declarations found by globals: the names the module's top binds", FoundDeclarations),
        ["inspect.getmembers"] = ("declarations found by inspect.getmembers: the members of a module or a class", FoundDeclarations),
        ["inspect.getmembers_static"] = ("declarations found by inspect.getmembers_static: the members of a module or a class", FoundDeclarations),
        ["types.new_class"] = ("a class made by types.new_class", FoundDeclarations),
        ["importlib.util.spec_from_file_location"] = ("a dynamic import: a module the code loads from a file it names", DynamicImport),
        ["importlib.machinery.SourceFileLoader"] = ("a dynamic import: a module the code loads from a file it names", DynamicImport),
        ["runpy.run_path"] = ("a dynamic import: a module the code loads from a file it names", DynamicImport),
        ["pkgutil.iter_modules"] = ("a dynamic import: the modules found in a package", DynamicImport),
        ["pkgutil.walk_packages"] = ("a dynamic import: the modules found in a package", DynamicImport),
        ["importlib.metadata.entry_points"] = ("a dynamic import: what the entry points of installed packages name", DynamicImport),
        ["importlib_metadata.entry_points"] = ("a dynamic import: what the entry points of installed packages name", DynamicImport),
        ["pkg_resources.iter_entry_points"] = ("a dynamic import: what the entry points of installed packages name", DynamicImport),
    };

    /// <summary>What a call that names a module by a name the code computes is marked with (<see cref="DynamicImport"/>).</summary>
    private const string ComputedModule = "a dynamic import: a module the code names by a computed name";

    /// <summary>
    /// The methods unittest, Django and pytest run around a class's tests, whatever class of it declares them: what makes or runs the
    /// class runs them (<see cref="ExtractNode.WithHolder"/>).
    /// </summary>
    private static readonly HashSet<string> ClassSetUps = new(StringComparer.Ordinal)
    {
        "setUp", "tearDown", "setUpClass", "tearDownClass", "asyncSetUp", "asyncTearDown", "setUpTestData",
        "setup_method", "teardown_method", "setup_class", "teardown_class",
    };

    /// <summary>The functions unittest and pytest run around a module's tests, or ask them of.</summary>
    private static readonly HashSet<string> ModuleSetUps = new(StringComparer.Ordinal)
    {
        "setUpModule", "tearDownModule", "setup_module", "teardown_module", "setup_function", "teardown_function", "load_tests",
    };

    /// <summary>The names pytest reads from a module or a class: the marks of its tests, the plugins it loads, what it collects.</summary>
    private static readonly HashSet<string> RunnerNames = new(StringComparer.Ordinal) { "pytestmark", "pytest_plugins", "__test__", "collect_ignore", "collect_ignore_glob" };

    /// <summary>The assigning punctuators, each a read and a write of the name it follows.</summary>
    private static readonly HashSet<string> Augments = new(StringComparer.Ordinal) { "+=", "-=", "*=", "/=", "//=", "%=", "@=", "&=", "|=", "^=", ">>=", "<<=", "**=" };

    /// <summary>
    /// The kinds of the marks the reading makes, each the sign of a limit of the implementation's help (<see cref="CodeGraphLimit.Signs"/>):
    /// an answer says of a file the limits its marks show, and no other.
    /// </summary>
    internal const string
        ComputedAttribute = "computed-attribute",
        DynamicImport = "dynamic-import",
        ComputedCode = "computed-code",
        FunctionValue = "function-value",
        ComputedExports = "computed-exports",
        Unclosed = "unclosed",
        UnclosedOnItsLine = "unclosed-on-its-line",
        RefusedEscape = "refused-escape",
        UnreadHead = "unread-head",
        FoundDeclarations = "found-declarations",
        BoundTest = "bound-test";

    /// <summary>
    /// The keywords a compound statement begins with: its header to a colon, then its suite. <c>async for</c> and <c>async
    /// with</c>, and <c>match</c> with its <c>case</c> clauses, are told apart where they head a statement (<see cref="CompoundAt"/>).
    /// </summary>
    private static readonly HashSet<string> Compound = new(StringComparer.Ordinal) { "if", "elif", "else", "while", "for", "try", "except", "finally", "with" };

    /// <summary>How Python writes its calls: a name that is no word of the language, then <c>(</c>; a trailing comma ends the arguments.</summary>
    private static readonly ScanCallRules PythonMemberCalls = new(new HashSet<string>(StringComparer.Ordinal), null, TrailingComma: true);

    private readonly InterpolatedText _text;
    private readonly ScannedText _scan;
    private readonly string _prefix;
    private readonly string _path;

    /// <summary>
    /// Whether pytest collects the file by its name - its <c>python_files</c>, <c>test_*.py</c> and <c>*_test.py</c> where its
    /// configuration sets none (<see cref="PytestNaming.CollectsFile(string)"/>): the one file whose functions and classes pytest's naming
    /// names are tests.
    /// </summary>
    private readonly bool _pytestFile;

    /// <summary>
    /// What pytest collects tests by in the file: of the runs that collect it, of every configuration above it a run may take - of
    /// none where none collects it (<see cref="PytestNaming.Within"/>), for no run runs a member of a class of it on that class.
    /// </summary>
    private readonly PytestNaming _naming;

    /// <summary>
    /// What pytest names a class's methods and the names it binds by: the naming of every run of any file of the tree
    /// (<see cref="PytestNaming.Members"/>), for a class built on one of the file's may stand in a file a run whose naming is
    /// none of the file's own collects, and runs what it inherits by that naming.
    /// </summary>
    private readonly PytestNaming _members;

    /// <summary>
    /// Whether a runner collects the file by its name - pytest's files (<see cref="_pytestFile"/>), and unittest's and Django's
    /// <c>test*.py</c>, <c>tests.py</c> among them (<see cref="UnittestFile"/>): which each <c>conftest.py</c> above it is run before
    /// (<see cref="RunBefore"/>).
    /// </summary>
    private readonly bool _collectedFile;

    /// <summary>Whether the file is a package's <c>__init__.py</c>: the one that says its directory is a unit of the layout (<see cref="FileExtract.FolderUnit"/>).</summary>
    private readonly bool _package;

    /// <summary>Whether the file is a <c>conftest.py</c>, whose fixtures - its own module's and those it takes from others - pytest gives every test under its directory.</summary>
    private readonly bool _conftest;
    private readonly ScanExtract _extract = new();

    /// <summary>The paths the file's code makes.</summary>
    private readonly PythonPaths _paths;

    /// <summary>The run whose string's path is being read: the code the names around the string are read in (<see cref="Named"/>).</summary>
    private CodeRun? _reading;

    /// <summary>The module's key; none of a file that writes nothing.</summary>
    private QualifiedName? _module;

    /// <summary>The key of the node of what the file's top does outside its declarations, once a reference needs it (<see cref="TopCode"/>).</summary>
    private QualifiedName? _topCode;

    /// <summary>The walks of the file's blocks.</summary>
    private readonly ScanStack _walks = new();

    /// <summary>Where each line's indentation is counted from, by its number, one past it once found (<see cref="Margin"/>); 0 for a line not yet asked about.</summary>
    private long[]? _margins;

    /// <summary>Where each token begins that no run of the body it stands in reads: a declaration's own, read by its own reading.</summary>
    private readonly HashSet<long> _kept = [];

    /// <summary>The names the imports at the module's top bind - in its conditional blocks too - by the name the code reaches them by.</summary>
    private readonly Dictionary<string, Binding> _bindings = new(StringComparer.Ordinal);

    /// <summary>The names the imports of each function and class bind for its own code, by the declaration's key (<see cref="BindingOf"/>).</summary>
    private readonly Dictionary<QualifiedName, LocalBindings> _local = [];

    /// <summary>
    /// The names the module's top binds, in the order the file first binds them - what it declares and what it imports alike: those not
    /// written with a leading underscore are what a <c>*</c> import of it binds where <see cref="_all"/> names none
    /// (<see cref="Published"/>).
    /// </summary>
    private readonly List<string> _top = [];

    /// <summary>Whether <see cref="_top"/> holds a name already, so each is kept once.</summary>
    private readonly HashSet<string> _bound = new(StringComparer.Ordinal);

    /// <summary>
    /// The names a <c>global</c> statement declares, anywhere in the file, in the order it declares them: each one the function
    /// it stands in binds at the module's top where it is called (<see cref="TopNames"/>).
    /// </summary>
    private readonly List<string> _declaredGlobal = [];

    /// <summary>Those names, each once.</summary>
    private readonly HashSet<string> _globals = new(StringComparer.Ordinal);

    /// <summary>Where a function's statement gives a value to a name some <c>global</c> of the file declares, by the target's token: the module's variable, where the function binds none of its own.</summary>
    private readonly HashSet<int> _givenGlobal = [];

    /// <summary>
    /// The first place the file's code may bind a name at the module's top that no statement of it says, and what it holds there
    /// (<see cref="Unsaid"/>); <see langword="null"/> where none.
    /// </summary>
    private (int Line, string Why)? _unsaid;

    /// <summary>The entries of the module's <c>__all__</c>, where it is a list of string literals alone.</summary>
    private readonly List<string> _all = [];

    /// <summary>Whether the module's <c>__all__</c> is a list of string literals the code leaves alone (<see cref="ChangedAll"/>).</summary>
    private bool _allLiteral;

    /// <summary>The classes the file declares, by name: what a member reached through their name is qualified by.</summary>
    private readonly HashSet<string> _classes = new(StringComparer.Ordinal);

    /// <summary>The functions the file declares, by name: called by their name, never through a value.</summary>
    private readonly HashSet<string> _functions = new(StringComparer.Ordinal);

    /// <summary>
    /// What each class the file declares is by its type, by name, as its bases say once they are read (<see cref="Cases"/>): a
    /// <c>TestCase</c> subclass, one that may be one by a base another file declares, or neither - what a class built on it is.
    /// </summary>
    private readonly Dictionary<string, Cases> _cases = new(StringComparer.Ordinal);

    /// <summary>The test classes the file declares, by key: a method of one named <c>test*</c> is a test.</summary>
    private readonly HashSet<QualifiedName> _testTypes = [];

    /// <summary>Whether each class asked of is made by a function - declared in one, or in a class that is (<see cref="MadeInFunction"/>) - by key.</summary>
    private readonly Dictionary<QualifiedName, bool> _madeInFunction = [];

    /// <summary>Those of <see cref="_testTypes"/> pytest alone runs: no <c>TestCase</c> subclass, nor one that may be.</summary>
    private readonly HashSet<QualifiedName> _pytestTypes = [];

    /// <summary>What a class assigns to <c>__test__</c>, by its key: whether pytest is to collect it, whatever its name.</summary>
    private readonly Dictionary<QualifiedName, bool> _collects = [];

    /// <summary>The classes that declare a method of their own abstract, by key.</summary>
    private readonly HashSet<QualifiedName> _abstract = [];

    /// <summary>The fixtures each class declares, by its key and the fixture's name.</summary>
    private readonly Dictionary<(QualifiedName Type, string Name), QualifiedName> _typeFixtures = [];

    /// <summary>What each function is given of <see cref="Served"/>, by its key: by its own parameters, or by those of a function around it.</summary>
    private readonly Dictionary<QualifiedName, HashSet<string>> _given = [];

    /// <summary>Each fixture the file declares: its name, whether it makes a case of each of its parameters, and the fixtures it needs.</summary>
    private readonly List<(string Name, bool Cases, List<string> Needs)> _fixtures = [];

    /// <summary>Each test the file lists, and the fixtures it needs.</summary>
    private readonly List<(QualifiedName Key, List<string> Needs)> _tests = [];

    /// <summary>The fixtures more than the tests that name them need: those used for every test, and those a mark names.</summary>
    private readonly HashSet<string> _shared = new(StringComparer.Ordinal);

    /// <summary>Whether the file makes cases of its tests by a hook of its own, <c>pytest_generate_tests</c>.</summary>
    private bool _generates;

    /// <summary>Whether a <c>*</c> import at the module's top may bind a name the file does not.</summary>
    private bool _starred;

    /// <summary>The modules, and what holds a declaration, that a call names by a string, each by the prefix it is reached by, imported once.</summary>
    private readonly HashSet<string> _asked = new(StringComparer.Ordinal);

    /// <summary>
    /// The classes that may be test classes by a base another file declares, by key: each is marked so
    /// (<see cref="ExtractNode.TestByType"/>), and each method of one named <c>test*</c> too, for the project's checker to say.
    /// </summary>
    private readonly HashSet<QualifiedName> _maybeTestTypes = [];

    /// <summary>
    /// What a declaration's statements read that the walk meets before the file's names are bound - an <c>except</c>'s types, a
    /// <c>case</c>'s class, an annotation, a type alias's value, a class's assigned values - by where it begins: read by the run of
    /// the code it stands in when that run reaches it (<see cref="CallAt"/>), once every name of the file is bound and the functions
    /// around it are open, in the order the text writes it, with where the run goes on past it (<see cref="Defer"/>).
    /// </summary>
    private readonly Dictionary<long, Deferred> _deferred = [];

    /// <summary>
    /// The names the imports of the functions around the code under way bind, the nearest last: what a body reads through a closure,
    /// as Python looks a name up through the functions around it (<see cref="Bodies"/>, <see cref="BindingOf"/>).
    /// </summary>
    private readonly Dictionary<string, List<Binding>> _enclosed = new(StringComparer.Ordinal);

    /// <summary>The type parameters each declaration that writes some declares - <c>def f[T]</c>, <c>class C[T]</c>, <c>type A[T]</c> - by its key.</summary>
    private readonly Dictionary<QualifiedName, HashSet<string>> _typeParameters = [];

    /// <summary>The type parameters the code of each node sees - its own and those of every declaration around it - by its key, found once a node (<see cref="TypeParametersOf"/>).</summary>
    private readonly Dictionary<QualifiedName, ImmutableHashSet<string>> _typeScopes = [];

    /// <summary>
    /// What a class and the module assign to <c>pytestmark</c> - the marks pytest applies to every test under it, one or a list or a tuple
    /// of them - by the node's key: each mark's tokens, the last assignment's, as Python keeps it (<see cref="Parametrized"/>).
    /// </summary>
    private readonly Dictionary<QualifiedName, List<(int From, int To)>> _pytestmarks = [];

    /// <summary>
    /// What the parameter sets of the module and of each class give every test under it, by the node's key: the module's
    /// <c>pytestmark</c>'s, and a class's decorators' and <c>pytestmark</c>'s with those of the node around it - found once a node, as
    /// its head is read, each from the one around it (<see cref="Parametrized"/>).
    /// </summary>
    private readonly Dictionary<QualifiedName, ParameterNames> _parameterNames = [];

    /// <summary>
    /// Whether the code read around a declaration (<see cref="ScanExtract.Around"/>) runs in its type parameters' scope - a class's bases
    /// and keywords, which see <c>T</c> of <c>class C[T]</c> - rather than outside it, as its decorators and a function's defaults do.
    /// </summary>
    private bool _typed;

    /// <summary>
    /// The work of the reading's walks over the file's structure, counted: each token's column asked (<see cref="Column"/>) - finding
    /// where each statement and block ends by indentation - each token a split of simple statements passes (<see cref="Simple(int, int)"/>),
    /// and each name of a chain whose members' qualifiers are found (<see cref="Receivers"/>). It grows with the file's text, never with
    /// a depth times a length - blocks nested deep around a long suite, classes nested in blocks, a long chain.
    /// </summary>
    internal long Work { get; private set; }

    /// <summary>The names of the functions and classes the file declares outside every class - at its top or in a function: each, as a name the module's top binds (<see cref="_bound"/>) or an import does, one a builtin of its name gives way to (<see cref="Shadows"/>).</summary>
    private readonly HashSet<string> _free = new(StringComparer.Ordinal);

    /// <summary>Where each declaration the file holds - a function's or a class's, with the decorators above it - begins, by its first token, and the index past its last: what the code around it, and what that code binds, passes over whole, at once.</summary>
    private readonly Dictionary<int, int> _declared = [];

    /// <summary>Where each name a <c>case</c>'s pattern binds begins - a capture, a name <c>as</c> gives, a starred one: bound by the body around it, as a <c>for</c>'s targets are.</summary>
    private readonly HashSet<long> _captures = [];

    /// <summary>
    /// The colon that ends each header the file writes - a compound statement's, a <c>def</c>'s, a <c>class</c>'s - by index: what a
    /// statement on the header's own line begins after, as no other colon at a statement's depth - an annotation's - is (<see cref="StatementHead"/>).
    /// </summary>
    private readonly HashSet<int> _headerColons = [];

    /// <summary>Each line an escape of a string Python refuses stands on, marked dynamic once (<see cref="MarkRefused(int)"/>).</summary>
    private readonly HashSet<int> _refused = [];

    /// <summary>
    /// The reading of each declaration's head and body, in the order the text writes the declarations - each before those it holds -
    /// read once every declaration of the file is made (<see cref="Bodies"/>).
    /// </summary>
    private readonly List<Body> _bodies = [];

    /// <summary>
    /// The test* names the file binds to a value at a pytest file's top or in a class (<see cref="Assign"/>), each with the
    /// class it is in - none at the top - whether its value says what it runs, and its line: listed once every class's bases
    /// are read (<see cref="BoundTests"/>).
    /// </summary>
    private readonly List<(QualifiedName Key, QualifiedName? Class, bool Read, int Line)> _boundTests = [];

    /// <summary>
    /// The names the functions around the code under way bind - their locals and parameters, a closure's - by how many of them bind
    /// each: the code's own, nearer than any declaration or import of its name, as a body's locals are (<see cref="Bodies"/>).
    /// </summary>
    private readonly Dictionary<string, int> _closure = new(StringComparer.Ordinal);

    /// <summary>
    /// For each scope the file puts declarations in, by name: the scope a function declared there finds the names its body
    /// reads in next after its own - a function's or the module's own scope, and a class's the one around the class, since
    /// a class encloses no function's body.
    /// </summary>
    private readonly Dictionary<QualifiedName, QualifiedName> _enclosing = [];

    /// <summary>Each class the file declares, by its key: its scope and the names it declares - what an attribute a method assigns is a field of.</summary>
    private readonly Dictionary<QualifiedName, ClassInfo> _classInfo = [];

    /// <summary>Each method that takes a receiver - <c>self</c>, or a class method's <c>cls</c> - by its key: the class an attribute its body assigns through it is a field of.</summary>
    private readonly Dictionary<QualifiedName, ClassInfo> _methods = [];

    /// <summary>
    /// The node whose code a node's references are read in, by the node's key, where it is another's than the node's own: a field an
    /// attribute a method assigns declares (<see cref="Attribute"/>), whose annotation is the method's code - its imports, the functions
    /// around it and its type parameters the ones it sees (<see cref="BindingOf"/>, <see cref="TypeParametersOf"/>).
    /// </summary>
    private readonly Dictionary<QualifiedName, QualifiedName> _codeOf = [];

    /// <summary>For each token, the logical line it is on, by its place among <see cref="_lineStarts"/> (<see cref="Lines"/>).</summary>
    private readonly int[] _lineOf;

    /// <summary>Where each logical line begins, by its first token, in order.</summary>
    private readonly List<int> _lineStarts;

    /// <summary>For each logical line, the first later one that begins no deeper - the line its block ends at, the next statement of its own block or a dedent - by its place; how many lines there are where none does.</summary>
    private readonly int[] _blockEnd;

    /// <summary>For each scanned text a run reads, the brackets that open a comprehension - each that holds a <c>for</c> of its own - and those <c>for</c>s, by their index; found once a text (<see cref="ComprehensionsOf"/>).</summary>
    private readonly Dictionary<ScannedText, Comprehensions> _comprehensions = new(ReferenceEqualityComparer.Instance);

    /// <summary>The names the lambdas and comprehensions the run under way is inside bind, by how many of them bind each: their own, as a body's locals are.</summary>
    private readonly Dictionary<string, int> _inner = new(StringComparer.Ordinal);

    /// <summary>Reads <paramref name="text"/>, the file <paramref name="path"/>, whose tests pytest collects by <paramref name="naming"/>.</summary>
    /// <param name="language">The implementation's name, which prefixes every id.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="text">Its text.</param>
    /// <param name="naming">What pytest collects tests by, as the configuration above the file names it.</param>
    public PythonReading(string language, string path, CodeText text, PytestNaming naming)
    {
        _text = PythonLexer.Scan(text);
        _scan = _text.Scan;
        _prefix = $"{language}:";
        _path = path;
        var name = CodeGraphIds.FileName(path);
        _package = name is "__init__.py" or "__init__.pyi";
        _conftest = name == "conftest.py";
        _naming = naming.Within(path);
        _members = naming.Members;
        _pytestFile = naming.CollectsFile(path);
        _collectedFile = _pytestFile || UnittestFile(name);
        _paths = new PythonPaths(_extract, path, _pytestFile, Words, names => _reading is { } run ? Named(names, run) : null, declared => _classes.Contains(declared) || _functions.Contains(declared));
        (_lineOf, _lineStarts, _blockEnd) = Lines();
        _extract.BodiesRun = true;
        _extract.StaticsUnmarked = true;
        _extract.Steps = (_, _) => ScanSteps.OfLines(_text, (start, end) => PythonLexer.Scan(_scan.Source, start, end, _text.Lines, _text.Closes), _lineStarts, _blockEnd);
    }

    /// <summary>
    /// Whether unittest and Django collect the file named <paramref name="name"/> by its name - <c>test*.py</c>, so <c>tests.py</c>, the
    /// module Django's <c>startapp</c> writes - which those runners search for <c>TestCase</c> subclasses alone; a directory's name
    /// makes no file one. pytest's files are its naming's (<see cref="PytestNaming.CollectsFile(string)"/>): by default neither a
    /// <c>testing.py</c> nor a <c>testclient.py</c>, whose names unittest's pattern takes.
    /// </summary>
    private static bool UnittestFile(string name)
        => name.EndsWith(".py", StringComparison.Ordinal) && name.StartsWith("test", StringComparison.Ordinal);

    /// <summary>
    /// Whether a name a class binds may be a test by its name, the class's bases not read yet: pytest's python_functions of a run of
    /// any file (<see cref="_members"/>), for a class built on its class may stand in any file, or unittest's <c>test*</c> - kept
    /// (<see cref="_boundTests"/>), and listed as a method of its name is once the bases are read (<see cref="NamesMember"/>).
    /// </summary>
    private bool Testlike(string name) => _members.CollectsFunction(name) || name.StartsWith("test", StringComparison.Ordinal);

    /// <summary>
    /// Whether the class of <paramref name="holder"/> may be unittest's and is none pytest alone runs - a <c>TestCase</c> subclass,
    /// or a class of a file a runner collects that a base another file declares may make one: unittest's loader names its tests by
    /// <c>test*</c>, and pytest runs it so, whatever pytest's naming says.
    /// </summary>
    private bool Unittest(QualifiedName holder)
        => !_pytestTypes.Contains(holder) && (_maybeTestTypes.Contains(holder) || TestCase(holder));

    /// <summary>
    /// Whether the file knows the class of <paramref name="holder"/> is a <c>TestCase</c> subclass, by bases it reads: unittest's
    /// loader names its tests, by <c>test*</c> alone, wherever it stands and whatever is built on it - not so one that only may be
    /// one, by a base another file declares, which the link may find is none.
    /// </summary>
    private bool TestCase(QualifiedName holder) => _testTypes.Contains(holder) && _extract.Node(holder).TestBase;

    /// <summary>
    /// Whether a run of the file runs the member of the class of <paramref name="holder"/> named <paramref name="name"/> - a method,
    /// or a name the class binds, one rule of both - on that class itself: by pytest's python_functions of a run that collects the
    /// file (<see cref="_naming"/>), for a class pytest alone runs; by unittest's <c>test*</c>, for one that may be unittest's
    /// (<see cref="Unittest"/>); by either, for any other, whose bases may make it either's. One no run of the file runs there is
    /// run by the classes built on it alone (<see cref="ExtractTest.BuiltOn"/>).
    /// </summary>
    private bool RunsOwn(QualifiedName holder, string name)
        => _pytestTypes.Contains(holder) ? _naming.CollectsFunction(name)
            : Unittest(holder) ? name.StartsWith("test", StringComparison.Ordinal)
            : _naming.CollectsFunction(name) || name.StartsWith("test", StringComparison.Ordinal);

    /// <summary>
    /// Whether the member of the class of <paramref name="holder"/> named <paramref name="name"/> - a method, or a name the class
    /// binds - is listed for the test classes built on it: one a run of the file runs on the class itself (<see cref="RunsOwn"/>),
    /// or, of a class the file does not know is a <c>TestCase</c> (<see cref="TestCase"/>) - one that only may be one among
    /// them, for where the link finds no <c>TestCase</c> among its bases it is a plain base - one the naming of a run of any
    /// file names (<see cref="_members"/>), for a class built on it may stand in a file that run collects, and runs what it
    /// inherits by its own naming.
    /// </summary>
    private bool NamesMember(QualifiedName holder, string name)
        => RunsOwn(holder, name) || (!TestCase(holder) && _members.CollectsFunction(name));

    /// <summary>A class the file declares: its key, its qualified name - its scope - and the names it declares, each once.</summary>
    private sealed record ClassInfo(QualifiedName Key, QualifiedName Qualified, HashSet<string> Names);

    /// <summary>
    /// A declaration's reading (<see cref="_bodies"/>): the scope of the function around it, or the module's, where its head runs
    /// (<paramref name="Outer"/>); its own scope where it is a function, whose locals and imports the functions it holds see
    /// (<paramref name="Own"/>), none for a class, whose names no function it holds sees; its key; what its head runs, read where it
    /// is defined; and its body, which answers the names it binds where it is a function's.
    /// </summary>
    private sealed record Body(QualifiedName Outer, QualifiedName? Own, QualifiedName Key, Action Head, Func<HashSet<string>?> Code);

    /// <summary>What a class is by its type, as unittest runs one: a <c>TestCase</c> subclass, one that may be one by a base another file declares, or neither.</summary>
    private enum Cases { None, Maybe, Case }

    /// <summary>One read the walk leaves to the run of the code it stands in (<see cref="_deferred"/>): what it reads, and the index past the tokens it reads, where the run goes on.</summary>
    private sealed record Deferred(int To, Action<Stack<CodeRun>, CodeRun> Read);

    /// <summary>
    /// The names the module's top binds, once <see cref="Read"/> has read it - what it declares and what it imports alike, in the
    /// order the file first binds them, then each a <c>global</c> statement declares, which the function it stands in binds there
    /// where it is called: the names its module holds of its own as it is loaded, or may; <see langword="null"/> where a
    /// <c>*</c> import at its top may bind a name the file does not say.
    /// </summary>
    public IReadOnlyList<string>? TopNames => _starred ? null : [.. _top, .. _declaredGlobal.Where(name => !_bound.Contains(name)).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Once <see cref="Read"/> has read it, the first place the file's code may bind a name at the module's top that no statement
    /// of it says, by its line and what it holds there, as a clause; <see langword="null"/> where none: a write through what holds
    /// the module's names - a call of <c>globals</c>, of <c>vars</c> or <c>locals</c> with nothing given, a function's or a
    /// frame's globals - code a string holds (<c>exec</c>, <c>eval</c>), and the module itself, reached through
    /// <c>sys.modules</c> or imported by its own name, whose attributes are its names. What a statement says - a declaration,
    /// an assignment, an import, a <c>global</c> - is in <see cref="TopNames"/>.
    /// </summary>
    public (int Line, string Why)? Unsaid => _unsaid;

    /// <summary>Keeps <paramref name="line"/> and <paramref name="why"/> as where the code may bind a name no statement says, the first (<see cref="Unsaid"/>).</summary>
    private void Unsays(int line, string why)
    {
        if (_unsaid is not { } kept || line < kept.Line)
        {
            _unsaid = (line, why);
        }
    }

    /// <summary>The calls that write, or may, the names at the module's top whatever they are given, by what they are.</summary>
    private static readonly Dictionary<string, string> TopWriters = new(StringComparer.Ordinal)
    {
        ["builtins.globals"] = "a call of globals, whose names are the module's",
        ["builtins.exec"] = "a call of exec, whose code a string holds",
        ["builtins.eval"] = "a call of eval, whose code a string holds",
    };

    /// <summary>The calls that give the names at the module's top where they are given nothing, at its top: those of where they are called.</summary>
    private static readonly Dictionary<string, string> NamesHere = new(StringComparer.Ordinal)
    {
        ["builtins.vars"] = "a call of vars with nothing given, whose names are those of where it is called",
        ["builtins.locals"] = "a call of locals, whose names are those of where it is called",
    };

    /// <summary>The members by which a function or a frame gives the names of its module's top, which a write through them binds.</summary>
    private static readonly HashSet<string> GlobalsMembers = new(StringComparer.Ordinal) { "__globals__", "f_globals", "f_locals" };

    /// <summary>The file's extract.</summary>
    public FileExtract Read()
    {
        if (_scan.Count > 0)
        {
            // The module is a namespace named by its dotted path, one open scope: every name it declares an importer may reach. It is
            // declared in its own scope, so its own code - what stands at its top outside its declarations - is looked up there.
            var dotted = Module();
            var module = QualifiedName.Of(dotted);
            var statements = Statements(0, _scan.Count, Column(0));
            var key = _extract.Add(new ExtractNode(Id(module), CodeNodeKinds.Namespace, Simple(dotted), module, 1, Math.Max(1, _text.Lines.Starts.Count), module.Whole())
            {
                SubKind = "module",
                Scope = module,
                Summary = ScanComments.Summary(_scan, 0) ?? Docstring(statements),
            });

            _module = key;
            _extract.Scope(module, open: true, parent: null);
            _enclosing[module] = module;

            Walk(statements, ScanFrame.Top.Inside(module, module, key, null));

            // What the module's pytestmark gives every test of the file, read in the module's code once its imports are bound.
            _parameterNames[key] = Parametrized(_pytestmarks.GetValueOrDefault(key) ?? [], key, ParameterNames.None);

            // Each body is read once every declaration of the file is made, as Python runs a body once the module is: a name it
            // reads that the file declares or imports below it is the file's, not a builtin's or a value's.
            Bodies();
            BoundTests();
            ProtocolMembers();
            FieldsByPlace();

            // What the top does outside its declarations is the module's own code; a name the module assigns is what it declares,
            // so a read of it there is a use of it, as anywhere else.
            var bound = Bind(0, _scan.Count);
            bound.ExceptWith(_bound);
            Calls(_text, 0, _scan.Count, key, bound, null);
            CaseFixtures();
        }

        UnclosedMarks.Add(_extract, _scan, Unclosed, UnclosedOnItsLine);
        RunBefore();

        // A Python name is bound by the module's own names and its imports, or not at all: the repository's declarations are not
        // looked through for one bound by neither. What a * import of the module binds is said here, once every name is bound - what
        // its own * imports bind among it where no literal __all__ names it - and a package's __init__.py says its directory is a
        // unit of the layout whatever it holds, the commonest one, empty or of comments alone, among them.
        _extract.BoundWithin = true;
        _extract.Published = Published();
        _extract.PublishesTaken = !_allLiteral;
        _extract.FolderUnit = _package;
        _extract.Generated = ScanComments.Generated(_scan);
        return _extract.Build();
    }

    /// <summary>
    /// Makes what is run before the file's own top an import of it, though no line of it says so, each where the tree holds it: the
    /// <c>__init__.py</c> of the package it is in - for a package's own, of the one around it - as Python runs a module's packages
    /// first; and of a file a runner collects, and of a <c>conftest.py</c>, each other <c>conftest.py</c> of its directory and of
    /// those above it, whose hooks and fixtures used for every test no test names. Each is on the file's first line, and reached by
    /// a prefix no code writes, so it binds no name. Nothing for a stub, which is never run.
    /// </summary>
    private void RunBefore()
    {
        if (_path.EndsWith(".pyi", StringComparison.Ordinal))
        {
            return;
        }

        var depth = _path.Count(character => character == '/');

        void Runs(int level, string name)
            => _extract.Import(new ExtractImport(CodeImportForms.Relative, string.Concat(Enumerable.Repeat("../", level)) + name, 1) { Prefix = ExtractImport.BeforeTop });

        // What stands at the tree's root is in no package of the tree.
        var around = _package ? 1 : 0;

        if (depth > around)
        {
            Runs(around, "__init__.py");
        }

        for (var level = _conftest ? 1 : 0; (_collectedFile || _conftest) && level <= depth; level++)
        {
            Runs(level, "conftest.py");
        }
    }

    /// <summary>
    /// Marks dynamic, once each, every line an escape of a string Python refuses stands on - text Python does not compile, which a
    /// file being edited may hold: a character's name Unicode has not, a <c>\N</c> with no name in braces, a <c>\x</c>, a <c>\u</c> or
    /// <c>\U</c> short of its digits, a <c>\U</c> past every character. The escape is kept as written in its literal's value, so the
    /// literal still says what it reads; each mark is of the kind that tells the limit it shows (<see cref="RefusedEscape"/>).
    /// </summary>
    /// <param name="line">The line the escape stands on.</param>
    private void MarkRefused(int line)
    {
        if (_refused.Add(line))
        {
            _extract.Dynamic(line, "an escape Python refuses - a character's name Unicode has not, a \\N with no name in braces, a \\x, \\u or \\U short of its digits, a \\U past every character: kept as written", RefusedEscape);
        }
    }

    /// <summary>
    /// Marks each line the part's refused escapes stand on (<see cref="MarkRefused(int)"/>): in the file's own text, the line each
    /// escape is on; in a string's text - a string annotation's - the file line the escape's line of that text is, the line the
    /// string begins on and the escape's own less one, the text's lines being the string's.
    /// </summary>
    /// <param name="value">The part, decoded.</param>
    /// <param name="line">The line of the file the string's text the part is written in begins on; <see langword="null"/> where the part is the file's own.</param>
    private void MarkRefusedIn(ScanLiteralValue value, int? line)
    {
        foreach (var refused in value.RefusedLines)
        {
            MarkRefused(line is { } written ? written + refused - 1 : refused);
        }
    }

    /// <summary>
    /// Reads each declaration's head and body (<see cref="_bodies"/>), in the order the text writes them, each before those it holds:
    /// the head where the declaration is defined - the function around it, whose names are bound while it is read - then the body,
    /// whose own locals and parameters, where it is a function's, are bound while the functions it holds are read (<see cref="_closure"/>),
    /// and the names its imports bind with them (<see cref="_enclosed"/>), as a closure sees them. The functions open are a stack: each
    /// pushed once, and popped once a declaration is reached that the function does not hold, so every name is bound and unbound once.
    /// </summary>
    private void Bodies()
    {
        var open = new Stack<(QualifiedName Scope, HashSet<string> Names, LocalBindings? Imports)>();

        void Close()
        {
            var (_, names, imports) = open.Pop();

            foreach (var name in names)
            {
                if (--_closure[name] == 0)
                {
                    _closure.Remove(name);
                }
            }

            foreach (var name in imports?.Names.Keys ?? Enumerable.Empty<string>())
            {
                var bound = _enclosed[name];
                bound.RemoveAt(bound.Count - 1);

                if (bound.Count == 0)
                {
                    _enclosed.Remove(name);
                }
            }
        }

        foreach (var body in _bodies)
        {
            while (open.TryPeek(out var top) && !top.Scope.Equals(body.Outer))
            {
                Close();
            }

            body.Head();

            if (body.Code() is { } names && body.Own is { } own)
            {
                var imports = _local.GetValueOrDefault(body.Key);
                open.Push((own, names, imports));

                foreach (var name in names)
                {
                    _closure[name] = _closure.GetValueOrDefault(name) + 1;
                }

                foreach (var (name, binding) in imports?.Names ?? [])
                {
                    (_enclosed.TryGetValue(name, out var bound) ? bound : _enclosed[name] = []).Add(binding);
                }
            }
        }

        while (open.Count > 0)
        {
            Close();
        }
    }

    // ---- Blocks ----

    /// <summary>
    /// The column the token at <paramref name="at"/> begins at: where it begins, less where its line's indentation is counted from
    /// (<see cref="Margin"/>).
    /// </summary>
    private int Column(int at)
    {
        Work++;
        return (int)(_scan[at].Start - Margin(_scan[at].Line));
    }

    /// <summary>
    /// Where the indentation of <paramref name="line"/> is counted from: past the last form feed among the blanks the line begins
    /// with, where Python's tokenizer counts the column from nothing again, else where the line begins - each line's found once.
    /// </summary>
    private long Margin(int line)
    {
        _margins ??= new long[_text.Lines.Count + 1];

        if (_margins[line] == 0)
        {
            var margin = _text.Lines.StartOf(line);

            for (var at = margin; at < _scan.Source.Length && _scan.Source[at] is ' ' or '\t' or '\f'; at++)
            {
                if (_scan.Source[at] == '\f')
                {
                    margin = at + 1;
                }
            }

            // Kept one past the margin, so a line not yet asked about is told by none.
            _margins[line] = margin + 1;
        }

        return _margins[line] - 1;
    }

    /// <summary>
    /// The statements of the block that begins at <paramref name="from"/>, each beginning at <paramref name="column"/>, in the order
    /// they are written: each from its first token to where the next begins or the block ends - the first token on a later line that
    /// begins no deeper than the block, a header's suite passed over whole - and none past <paramref name="to"/> or once a line
    /// dedents.
    /// </summary>
    private List<(int From, int To)> Statements(int from, int to, int column)
    {
        var statements = new List<(int From, int To)>();

        for (var at = from; at < to && at < _scan.Count && Column(at) == column && !Continued(_scan.Previous(at), at);)
        {
            var end = StatementEnd(at, to, column);
            statements.Add((at, end));
            at = end;
        }

        return statements;
    }

    /// <summary>
    /// The file's logical lines, found once: for each token the line it is on, where each line begins - the first token on a
    /// later line than the one before it, outside every bracketed group and not continued by a backslash - and for each line
    /// the first later one that begins no deeper, its block's end, found with a stack of the lines whose blocks are still
    /// open, each pushed and popped once.
    /// </summary>
    private (int[] LineOf, List<int> Starts, int[] BlockEnd) Lines()
    {
        var lineOf = new int[_scan.Count];
        var starts = new List<int>();

        for (var at = 0; at < _scan.Count;)
        {
            var next = _scan.Count;

            // Each token is tried before the group it opens is passed over, so a bracket that begins a line begins it - the line's
            // first token's own group among them.
            for (var index = _scan.Opens(at) ? _scan.Past(at) : _scan.Next(at); index < _scan.Count; index = _scan.Opens(index) ? _scan.Past(index) : _scan.Next(index))
            {
                if (_scan[index].Line > _scan[_scan.Previous(index)].EndLine && !Continued(_scan.Previous(index), index))
                {
                    next = index;
                    break;
                }
            }

            Array.Fill(lineOf, starts.Count, at, next - at);
            starts.Add(at);
            at = next;
        }

        var blockEnd = new int[starts.Count];
        var open = new Stack<int>();

        for (var line = 0; line < starts.Count; line++)
        {
            var column = Column(starts[line]);

            while (open.TryPeek(out var top) && Column(starts[top]) >= column)
            {
                blockEnd[open.Pop()] = line;
            }

            open.Push(line);
        }

        while (open.TryPop(out var left))
        {
            blockEnd[left] = starts.Count;
        }

        return (lineOf, starts, blockEnd);
    }

    /// <summary>
    /// Where the statement that begins at <paramref name="at"/>, in the block of <paramref name="column"/>, ends: the lines of
    /// decorators above a declaration are its own, the statement being the one they stand above; it ends where the next statement
    /// of the block begins or the block dedents (<see cref="NextLine"/>), a header's suite - deeper than the block - passed over
    /// whole, however deep it nests. Never past <paramref name="to"/>.
    /// </summary>
    private int StatementEnd(int at, int to, int column)
    {
        var start = at;

        while (_scan.Is(start, "@") && LineEnd(start, to) is var next && next > start && next < to && next < _scan.Count)
        {
            start = next;
        }

        return start >= to || start >= _scan.Count ? Math.Min(to, _scan.Count) : NextLine(start, to, column);
    }

    /// <summary>Where the logical line that holds the token at <paramref name="at"/> ends: the first token on a later line, every bracketed group passed over whole; <paramref name="to"/> where none stands.</summary>
    private int LineEnd(int at, int to) => NextLine(at, to, int.MaxValue);

    /// <summary>
    /// The first token past <paramref name="at"/> and before <paramref name="to"/> that begins a logical line of its own: it stands
    /// on a later line than the token before it, which a backslash does not continue, and it begins no deeper than
    /// <paramref name="column"/> - the next statement of a block or its dedent, where the column is the block's; any line, where
    /// the column is past every one. Every bracketed group is passed over whole, so a line a bracket holds is no line of its own
    /// wherever it begins, and the token a group lands on is tried like any other. <paramref name="to"/>, or the text's end, where
    /// none stands. Read from the file's logical lines (<see cref="Lines"/>): the block of a line deeper than the column is passed
    /// over whole at once, by where it ends - its own line's, where the column is that line's.
    /// </summary>
    private int NextLine(int at, int to, int column)
    {
        var limit = Math.Min(to, _scan.Count);

        if (at < 0 || at >= _scan.Count)
        {
            return limit;
        }

        var own = _lineOf[at];
        var line = _lineStarts[own] == at && Column(at) == column ? _blockEnd[own] : own + 1;

        while (line < _lineStarts.Count && Column(_lineStarts[line]) > column)
        {
            line = _blockEnd[line];
        }

        return line < _lineStarts.Count ? Math.Min(_lineStarts[line], limit) : limit;
    }

    /// <summary>
    /// Whether the line that holds the token at <paramref name="next"/> continues the one that holds the token at <paramref name="previous"/>:
    /// the two are on different lines, and each line break between them follows a backslash that ends its line's code - so a line
    /// whose break follows a comment, whose backslash is the comment's own, is continued by none, and neither is a blank line.
    /// </summary>
    private bool Continued(int previous, int next)
    {
        if (previous < 0 || next <= previous || _scan[next].Line == _scan[previous].Line)
        {
            return false;
        }

        var start = _scan[previous].End;
        var stop = _scan[next].Start;

        // A comment between them runs to the end of its line, whose break no backslash of the code goes before.
        if (_scan.HoldsComment(start, stop))
        {
            return false;
        }

        var joined = false;

        for (var at = start; at < stop; at++)
        {
            if (ScanLexing.LineBreakAt(_scan.Source, at, stop) is var width and > 0)
            {
                if (at == start || _scan.Source[at - 1] != '\\')
                {
                    return false;
                }

                joined = true;
                at += width - 1;
            }
        }

        return joined;
    }

    /// <summary>
    /// The suite of the header whose colon is at <paramref name="colon"/> and whose statement begins at <paramref name="column"/>: the
    /// simple statements written on the header's own line, or the block of lines indented past it - from its first token to where
    /// it dedents or to <paramref name="to"/>. Its statements, and where its tokens end; none where the suite is left empty.
    /// </summary>
    private (List<(int From, int To)> Statements, int To) Suite(int colon, int to, int column)
    {
        var first = _scan.Next(colon);

        if (first >= to || first >= _scan.Count)
        {
            return ([], Math.Min(to, _scan.Count));
        }

        if (_scan[first].Line == _scan[colon].Line)
        {
            var end = LineEnd(first, to);
            return (Simple(first, end), end);
        }

        if (Column(first) <= column)
        {
            return ([], first);
        }

        var statements = Statements(first, to, Column(first));

        return (statements, statements.Count > 0 ? statements[^1].To : first);
    }

    /// <summary>The simple statements from <paramref name="from"/> to <paramref name="to"/>, split at the semicolons between them.</summary>
    private List<(int From, int To)> Simple(int from, int to)
    {
        var statements = new List<(int From, int To)>();

        for (var at = from; at < to && at < _scan.Count;)
        {
            var end = at;

            while (end < to && end < _scan.Count && !_scan.Is(end, ";"))
            {
                Work++;
                end = _scan.Opens(end) ? Math.Min(_scan.Past(end), to) : _scan.Next(end);
            }

            statements.Add((at, Math.Min(end, to)));

            if (end >= to || end >= _scan.Count)
            {
                break;
            }

            at = _scan.Next(end);
        }

        return statements;
    }

    /// <summary>Reads <paramref name="statements"/>, each in <paramref name="frame"/>: one at a time, in the order they are written.</summary>
    private void Walk(List<(int From, int To)> statements, ScanFrame frame)
        => _walks.Walk(0, statements.Count, index =>
        {
            var (from, to) = statements[index];
            Statement(from, to, frame);
            return index + 1;
        });

    // ---- Statements ----

    /// <summary>The statement from <paramref name="at"/> to <paramref name="to"/>, read in <paramref name="frame"/>: the decorators above it, then what it declares or the code it holds.</summary>
    private void Statement(int at, int to, ScanFrame frame)
    {
        var decorators = new List<(int From, int To)>();

        // Each decorator: the expression to its line's end; the declaration it decorates follows on a line of its own.
        while (_scan.Is(at, "@") && _scan.Next(at) is var from && LineEnd(from, to) is var end && end > from)
        {
            decorators.Add((from, end));
            at = end;
        }

        // A text that ends in a decorator: no declaration follows it.
        if (at >= _scan.Count)
        {
            return;
        }

        // async for, async with and match: a compound statement told by more than its first word.
        if (CompoundAt(at, to) is { } compound)
        {
            Header(at, compound.Keyword, compound.Colon, to, frame);
            return;
        }

        if (Is(at, "def") || (Is(at, "async") && Is(_scan.Next(at), "def")))
        {
            Function(at, to, frame, decorators);
        }
        else if (Is(at, "class"))
        {
            Class(at, to, frame, decorators);
        }
        else if (Compound.Contains(Text(at)) && HeaderColon(at, to) is var colon && colon >= 0)
        {
            Header(at, colon, to, frame);
        }
        else
        {
            foreach (var (start, end) in Simple(at, Math.Min(to, _scan.Count)))
            {
                SimpleStatement(start, end, frame);
            }
        }
    }

    /// <summary>The colon that ends the header from <paramref name="at"/>, before <paramref name="to"/>, at the header's own depth; -1 where none does.</summary>
    private int HeaderColon(int at, int to)
        => ScanCalls.TopLevel(_scan, at, to, ":", null) is { } colon && colon < to && colon < _scan.Count ? colon : -1;

    /// <summary>
    /// The compound statement the statement at <paramref name="at"/>, ending at <paramref name="to"/>, is where its first word alone
    /// does not tell it: <c>async for</c> and <c>async with</c>, whose keyword is the word after <c>async</c>; and <c>match</c>, a
    /// keyword only where it heads a header whose colon ends its line and whose suite's first clause is a <c>case</c> - so
    /// <c>match = ...</c>, <c>match: str</c> and <c>match(x)</c> are what they read as. Its keyword and its colon;
    /// <see langword="null"/> where it is none of them.
    /// </summary>
    private (int Keyword, int Colon)? CompoundAt(int at, int to)
    {
        if (Is(at, "async") && (Is(_scan.Next(at), "for") || Is(_scan.Next(at), "with")) && HeaderColon(_scan.Next(at), to) is var colon && colon >= 0)
        {
            return (_scan.Next(at), colon);
        }

        if (Is(at, "match") && HeaderColon(_scan.Next(at), to) is var header && header > _scan.Next(at) && _scan.Next(header) is var first
            && first < to && first < _scan.Count && _scan[first].Line > _scan[header].EndLine && Column(first) > Column(at) && Is(first, "case"))
        {
            return (at, header);
        }

        return null;
    }

    /// <summary>A compound statement's header whose keyword is its first word (<see cref="Header(int, int, int, int, ScanFrame)"/>).</summary>
    private void Header(int at, int colon, int to, ScanFrame frame) => Header(at, at, colon, to, frame);

    /// <summary>
    /// A compound statement's header, from its first word at <paramref name="at"/> - its keyword at <paramref name="keyword"/>, the
    /// word after <c>async</c> where one is written - to its colon at <paramref name="colon"/>: what the header keeps to itself - a
    /// <c>for</c>'s targets to the <c>in</c>, the names <c>as</c> gives, a soft keyword itself - marked so the body's run reads the
    /// rest as its code, a <c>case</c>'s pattern read for what it names and binds (<see cref="Pattern"/>), an <c>except</c>'s types
    /// named (<see cref="TypeNames"/>); then its suite read as statements of the same frame - a <c>match</c>'s, its clauses.
    /// </summary>
    private void Header(int at, int keyword, int colon, int to, ScanFrame frame)
    {
        _headerColons.Add(colon);
        var word = Text(keyword);

        if (word == "match")
        {
            Match(at, colon, to, frame);
            return;
        }

        if (word == "for")
        {
            var end = ScanCalls.TopLevel(_scan, _scan.Next(keyword), colon, "in", null);
            KeepTargets(_scan.Next(keyword), end < colon ? end : colon);
        }
        else if (word == "case" && frame.Parent is not null)
        {
            // case is a keyword here alone: kept; its pattern to its guard read for what it names and what it binds, the guard the
            // body's code.
            var end = ScanCalls.TopLevel(_scan, _scan.Next(keyword), colon, "if", null);
            Keep(keyword, _scan.Next(keyword));
            Pattern(_scan.Next(keyword), end < colon ? end : colon, frame);
        }
        else if (word == "except" && frame.Parent is { } catcher)
        {
            // What the clause catches - a type, or a tuple of them - is named for the node whose code the block is, where the code
            // runs; the language's own exceptions, ValueError among them, name nothing of the repository's (<see cref="TypeNames"/>).
            // Written as anything but types - a call that answers them - it is the body's code.
            var from = _scan.Next(keyword);
            var end = ScanCalls.TopLevel(_scan, from, colon, "as", null) is var asWord && asWord < colon ? asWord : colon;

            if (IsTypeList(_scan, from, end))
            {
                Defer(from, end, frame, () => TypeNames(_scan, from, end, catcher, null));
                Keep(from, end);
            }
        }

        for (var index = keyword; index < colon && index < _scan.Count; index = _scan.Opens(index) ? Math.Min(_scan.Past(index), colon) : _scan.Next(index))
        {
            // with ... as name, except ... as name: the name is bound, no value the code reads.
            if (Is(index, "as") && _scan.IsName(_scan.Next(index)))
            {
                KeepTargets(_scan.Next(index), _scan.Next(_scan.Next(index)));
            }
        }

        Walk(Suite(colon, to, Column(at)).Statements, frame);
    }

    /// <summary>
    /// Keeps the names a loop's or a <c>with</c>'s targets from <paramref name="from"/> to <paramref name="to"/> bind, which the code
    /// reads no value of; one an element or a member is given of is read, and one some <c>global</c> declares left to the run of the
    /// code, which says what it is given.
    /// </summary>
    private void KeepTargets(int from, int to)
    {
        for (var index = from; index < to && index < _scan.Count; index = _scan.Next(index))
        {
            if (!_scan.IsName(index) || _scan.Is(_scan.Previous(index), "."))
            {
                continue;
            }

            var next = _scan.Next(index);

            if (_scan.Is(next, "[") || _scan.Is(next, "."))
            {
                index = _scan.Is(next, "[") ? Math.Max(_scan.Past(next) - 1, next) : next;
            }
            else if (_globals.Contains(Text(index)))
            {
                _givenGlobal.Add(index);
            }
            else
            {
                Keep(index, next);
            }
        }
    }

    /// <summary>
    /// A <c>match</c> statement from <paramref name="at"/>, its header's colon at <paramref name="colon"/>: <c>match</c> kept, a keyword
    /// here alone, its subject the body's code; each clause of its suite a <c>case</c> header (<see cref="Header(int, int, int, int, ScanFrame)"/>)
    /// read in its turn, in a walk of the reader's stack.
    /// </summary>
    private void Match(int at, int colon, int to, ScanFrame frame)
    {
        Keep(at, _scan.Next(at));
        var clauses = Suite(colon, to, Column(at)).Statements;

        _walks.Walk(0, clauses.Count, index =>
        {
            var (from, end) = clauses[index];

            if (Is(from, "case") && HeaderColon(_scan.Next(from), end) is var clause && clause > _scan.Next(from))
            {
                Header(from, from, clause, end, frame);
            }
            else
            {
                Statement(from, end, frame);
            }

            return index + 1;
        });
    }

    /// <summary>
    /// A <c>case</c>'s pattern from <paramref name="from"/> to <paramref name="to"/>, read as Python reads one for the node whose code
    /// <paramref name="frame"/>'s block is: a class pattern's class - a name, or a dotted one, before <c>(</c> - a reference to it,
    /// never a call, read where the code runs (<see cref="Defer"/>); a value pattern - a dotted name - the body's code, a use of what it
    /// names; a literal the body's code, a string's value kept; a keyword pattern's attribute name no value read; and a capture - a name
    /// alone, one after <c>as</c>, <c>*</c> or <c>**</c> - bound by the body, as a <c>for</c>'s target is (<see cref="_captures"/>).
    /// </summary>
    private void Pattern(int from, int to, ScanFrame frame)
    {
        var key = frame.Parent!;

        for (var at = from; at < to && at < _scan.Count;)
        {
            if (!_scan.IsName(at) || _scan.Is(_scan.Previous(at), "."))
            {
                at = _scan.Next(at);
                continue;
            }

            var chain = Chain(_scan, at);
            var next = _scan.Next(chain[^1]);
            var word = Text(at);

            if (_scan.Is(next, "("))
            {
                // Point(x=0, y=yy): the class it matches against named, its own parentheses read on for what they bind.
                var named = at;
                Defer(named, next, frame, () => TypeNames(_scan, named, next, key, null));
                Keep(at, next);
                at = next;
                continue;
            }

            if (chain.Count > 1 || Words.Contains(word) || word is "None" or "True" or "False")
            {
                // Status.PAID, a word, a literal of the language's: the body's code.
                at = next;
                continue;
            }

            Keep(at, next);

            // A keyword pattern's attribute - x in Point(x=0) - binds nothing; any other name alone is a capture.
            if (!_scan.Is(next, "="))
            {
                _captures.Add(_scan[at].Start);
            }

            at = next;
        }
    }

    /// <summary>
    /// A simple statement from <paramref name="at"/> to <paramref name="to"/>, the semicolons between them already parted: an import, a
    /// declaration the graph keeps, or code the body's run reads.
    /// </summary>
    private void SimpleStatement(int at, int to, ScanFrame frame)
    {
        if (Is(at, "import") || Is(at, "from"))
        {
            Import(at, to, frame);
            return;
        }

        if (Is(at, "global") || Is(at, "nonlocal"))
        {
            // Each name a global statement declares is one the function binds at the module's top where it is called.
            if (Is(at, "global"))
            {
                for (var index = _scan.Next(at); index < to && index < _scan.Count && (_scan.IsName(index) || _scan.Is(index, ",")); index = _scan.Next(index))
                {
                    if (_scan.IsName(index))
                    {
                        _declaredGlobal.Add(Text(index));
                        _globals.Add(Text(index));
                    }
                }
            }

            Keep(at, to);
            return;
        }

        // The module's __all__ taken away - del __all__ - or changed after it was assigned - __all__ += [...]: no list of literals
        // names what a * import of it binds. What a del takes away - a name, an item a key names - is the body's code, read as any is.
        if (Is(at, "del"))
        {
            for (var index = _scan.Next(at); index < to && index < _scan.Count && !_scan.Is(index, ";"); index = _scan.Next(index))
            {
                if (Is(index, "__all__"))
                {
                    ChangedAll(_scan[at].Line);
                }
            }

            Keep(at, _scan.Next(at));
            return;
        }

        if (Is(at, "__all__") && _scan.Next(at) is var after && after < _scan.Count && after < to && _scan[after].Kind == ScanTokenKind.Punctuation && Augments.Contains(Text(after)))
        {
            ChangedAll(_scan[at].Line);
        }

        if (TypeAlias(at, to, frame))
        {
            return;
        }

        // a = b = value, a, *b = value, self.x = value: each target list before an = at the statement's top is what it assigns,
        // the last one's value the statement's.
        var attributes = frame.Parent is { } holder && _methods.ContainsKey(holder);
        var groups = new List<Targets>();

        for (var target = at; target < to && TargetsAt(target, to, attributes) is { } targets; target = targets.Value)
        {
            groups.Add(targets);

            if (targets.Value < 0)
            {
                break;
            }
        }

        if (groups.Count > 0)
        {
            Assign(at, groups, to, frame);
        }
    }

    /// <summary>
    /// The annotation and the assignment of the name at <paramref name="at"/>, where its line annotates it or assigns it before
    /// <paramref name="to"/>; <see langword="null"/> where it does neither. A value is none where no token follows the <c>=</c> before
    /// <paramref name="to"/> - <c>x =</c>, which a text ends after (<see cref="ValueAfter"/>).
    /// </summary>
    private Assigned? Assignment(int at, int to)
    {
        var next = _scan.Next(at);

        if (_scan.Is(next, "="))
        {
            return new Assigned(-1, next, ValueAfter(next, to));
        }

        if (!_scan.Is(next, ":"))
        {
            return null;
        }

        // The annotation ends at the = of the assignment, where one stands; else at the statement's end, and no value is given.
        var equal = ScanCalls.TopLevel(_scan, _scan.Next(next), to, "=", null);

        return equal < to ? new Assigned(equal, equal, ValueAfter(equal, to)) : new Assigned(to, -1, -1);
    }

    /// <summary>Where the value an <c>=</c> at <paramref name="equal"/> assigns begins: the token after it, where one is written before <paramref name="to"/>; -1 where none is.</summary>
    private int ValueAfter(int equal, int to) => _scan.Next(equal) is var value && value < to && value < _scan.Count ? value : -1;

    /// <summary>An assignment of the name at its head: where its annotation ends, its <c>=</c> where one is written, and where its value begins; -1 where a member is none.</summary>
    private sealed record Assigned(int AnnotationEnd, int Assign, int Value);

    /// <summary>One name a target list writes, by its index: a name, or the attribute a method's receiver reaches (<c>x</c> of <c>self.x</c>), and whether it is starred.</summary>
    private sealed record Target(int At, bool Attribute, bool Starred);

    /// <summary>One target list of an assignment: the names it writes, where its annotation ends, its <c>=</c>, and where its value begins; -1 where a member is none.</summary>
    private sealed record Targets(IReadOnlyList<Target> Names, int AnnotationEnd, int Assign, int Value);

    /// <summary>
    /// The targets the assignment at <paramref name="at"/> writes before an <c>=</c> at the statement's top: one name, with its
    /// annotation where one is written (<c>x: int = 1</c>, <c>x: int</c>); or names joined by commas, each maybe starred, the list
    /// maybe in parentheses or brackets (<c>a, *b = ...</c>, <c>(a, b) = ...</c>); and, where <paramref name="attributes"/> says the
    /// statement is a method's, an attribute its receiver reaches among them (<c>self.x = ...</c>, <c>cls.x: int = 0</c>).
    /// <see langword="null"/> where the tokens are no targets: an expression, a call, a subscript, an attribute of another value.
    /// </summary>
    private Targets? TargetsAt(int at, int to, bool attributes)
    {
        if (_scan.IsName(at) && !Words.Contains(Text(at)) && Assignment(at, to) is { } single)
        {
            return new Targets([new Target(at, false, false)], single.AnnotationEnd, single.Assign, single.Value);
        }

        if (attributes && AttributeAt(at) is var name and >= 0 && Assignment(name, to) is { } attribute)
        {
            return new Targets([new Target(name, true, false)], attribute.AnnotationEnd, attribute.Assign, attribute.Value);
        }

        var close = _scan.Is(at, "(") || _scan.Is(at, "[") ? _scan.Match(at) : -1;
        var cursor = close > at ? _scan.Next(at) : at;
        var stop = close > at ? close : Math.Min(to, _scan.Count);
        var names = new List<Target>();
        var commas = 0;

        while (cursor < stop && !_scan.Is(cursor, "="))
        {
            var starred = _scan.Is(cursor, "*");
            cursor = starred ? _scan.Next(cursor) : cursor;

            if (_scan.IsName(cursor) && !Words.Contains(Text(cursor)) && !_scan.Is(_scan.Next(cursor), "."))
            {
                names.Add(new Target(cursor, false, starred));
                cursor = _scan.Next(cursor);
            }
            else if (attributes && AttributeAt(cursor) is var reached and >= 0)
            {
                names.Add(new Target(reached, true, starred));
                cursor = _scan.Next(reached);
            }
            else
            {
                return null;
            }

            if (cursor >= stop || _scan.Is(cursor, "="))
            {
                break;
            }

            if (!_scan.Is(cursor, ","))
            {
                return null;
            }

            commas++;
            cursor = _scan.Next(cursor);
        }

        var equal = close > at ? _scan.Next(close) : cursor;

        return names.Count > 0 && (close > at || commas > 0) && equal < to && _scan.Is(equal, "=")
            ? new Targets(names, -1, equal, ValueAfter(equal, to))
            : null;
    }

    /// <summary>The index of the attribute <c>x</c> where the tokens at <paramref name="at"/> are a method's receiver reaching it alone - <c>self.x</c>, <c>cls.x</c>, no member of it after; -1 where they are not.</summary>
    private int AttributeAt(int at)
        => (Is(at, "self") || Is(at, "cls")) && _scan.Is(_scan.Next(at), ".") && _scan.Next(_scan.Next(at)) is var name && _scan.IsName(name) && !_scan.Is(_scan.Next(name), ".") ? name : -1;

    /// <summary>
    /// The target lists <paramref name="groups"/> of the statement at <paramref name="at"/> assign, the last one's value the
    /// statement's: at the file's top or in a class each name a constant where it is written in capitals and a field otherwise
    /// (<see cref="AssignName"/>), the value the code of the name it is given to - each element of a tuple the name's in its place
    /// where the two are as long and none is starred, else the whole value the last name's; inside a function each name a local, its
    /// annotation's types the function's references and its value the function's code, and an attribute a method assigns through its
    /// receiver a field of its class where the class declares it nowhere else (<see cref="Attribute"/>), a write of the field
    /// otherwise, which the method's code reads as a use.
    /// </summary>
    private void Assign(int at, List<Targets> groups, int to, ScanFrame frame)
    {
        var last = groups[^1];
        var value = last.Value;
        var end = value < 0 ? to : LineEnd(last.Assign, to);
        var local = frame.Owner is null && frame.Depth > 1;
        var owner = frame.Parent is { } holder && _methods.TryGetValue(holder, out var method) ? method : null;
        var keys = new List<QualifiedName>();

        // The names of the target lists before the last - a of a = b = value - each given the whole value, whose code the last
        // list's names hold.
        var chained = new List<QualifiedName>();

        // Each name's signature is its target list's, from where the list begins - (a, b) = of each of a and b.
        var from = at;

        foreach (var group in groups)
        {
            chained.AddRange(keys);
            keys.Clear();
            var signatureEnd = group.Value < 0 ? end : group.Value;

            foreach (var target in group.Names)
            {
                if (target.Attribute)
                {
                    if (owner is not null && Attribute(target.At, from, signatureEnd, end, owner) is { } field)
                    {
                        keys.Add(field);
                        _codeOf[field] = frame.Parent!;
                    }
                }
                else if (local)
                {
                    // A name a global statement declares is left to the run of the function's code, which says what it is given.
                    if (_globals.Contains(Text(target.At)))
                    {
                        _givenGlobal.Add(target.At);
                    }
                    else
                    {
                        Keep(target.At, _scan.Next(target.At));
                    }
                }
                else
                {
                    keys.Add(AssignName(target.At, from, signatureEnd, value, end, frame));

                    if (value >= 0 && frame is { Owner: not null, Parent: { } valued })
                    {
                        _valued.Add((valued, keys[^1]));
                    }
                }
            }

            if (group.AnnotationEnd >= 0)
            {
                // name: T = value - the annotation's types named by the node it declares, else by the node whose code the line is,
                // where the code runs.
                var annotation = _scan.Next(_scan.Next(group.Names[0].At));
                var annotated = keys.Count > 0 ? keys[0] : frame.Parent!;

                if (keys.Count > 0 && frame is { Owner: not null, Parent: { } fielded })
                {
                    _fields.Add((fielded, keys[0], annotation));
                }

                var annotationEnd = group.AnnotationEnd;
                Defer(annotation, annotationEnd, frame, () => TypeNames(_scan, annotation, annotationEnd, annotated, null));
                Keep(_scan.Next(group.Names[0].At), group.AnnotationEnd);
            }

            from = group.Value;
        }

        // Inside a function the value is the function's code, read by its run; an annotation alone gives no value.
        if (local)
        {
            return;
        }

        Keep(at, value < 0 ? to : value);

        if (value < 0)
        {
            return;
        }

        var pieces = Pieces(value, end);
        var given = keys.ToList();
        var apart = given.Count > 1 && given.Count == pieces.Count && !last.Names.Any(target => target.Starred);

        bool Assigns(string name) => groups.Any(group => group.Names.Any(target => !target.Attribute && Text(target.At) == name));

        // A test* name pytest collects, bound to a value rather than declared - at a pytest file's top, or in a class: a test
        // that runs what the value is, the value's code its own. Only the name that holds the value's code - the last, or each
        // its own element - is told what it runs: a name of an earlier target list (test_a = test_b = make()), and one given
        // a part of a value not taken apart (test_a, test_b = make()), run what the reader does not tell.
        for (var index = 0; index < chained.Count + given.Count; index++)
        {
            var mine = index - chained.Count;
            var key = mine < 0 ? chained[index] : given[mine];

            if (frame.Depth == 1 ? _pytestFile && _naming.CollectsFunction(_extract.Node(key).Name) : frame.Owner is not null && Testlike(_extract.Node(key).Name))
            {
                var (start, stop) = apart && mine >= 0 ? pieces[mine] : (value, end);

                // pytest collects a callable alone: a name bound to what never is one is no test.
                if (NeverCalled(start, stop))
                {
                    continue;
                }

                var holds = apart ? mine >= 0 : mine == given.Count - 1;
                _boundTests.Add((key, frame.Depth == 1 ? null : frame.Parent, holds && Says(start, stop), _scan[start].Line));
            }
        }

        // pytestmark, at the module's top or in a class: the marks pytest applies to every test under it - one, or each of a list's or
        // a tuple's - the last assignment's, as Python keeps it (<see cref="Parametrized"/>).
        if (Assigns("pytestmark"))
        {
            _pytestmarks[frame.Parent!] = pieces;
        }

        // pytest_plugins, at the module's top: each module pytest loads as it loads this one.
        if (frame.Depth == 1 && Assigns("pytest_plugins"))
        {
            Plugins(pieces);
        }

        // The module's own code is read now, as Python runs it; a class's with the class's (<see cref="Body"/>), where the functions
        // around the class are open, by the run of the class's code as it reaches the value - a name the class declares there the
        // class's own, as anywhere in that code - each element of a tuple the name's in its place, the first read first.
        if (frame.Depth == 1)
        {
            for (var index = 0; index < (apart ? given.Count : 1); index++)
            {
                var (start, stop) = apart ? pieces[index] : (value, end);
                Calls(_text, start, stop, apart ? given[index] : given[^1], Bind(start, stop), frame.Owner);
            }

            Keep(value, end);
            return;
        }

        _deferred[_scan[value].Start] = new Deferred(end, (runs, run) =>
        {
            for (var index = apart ? given.Count - 1 : 0; index >= 0; index--)
            {
                var (start, stop) = apart ? pieces[index] : (value, end);
                runs.Push(new CodeRun(_text, start, stop, apart ? given[index] : given[^1], Bind(start, stop)) { Own = run.Own });
            }
        });
    }

    /// <summary>
    /// Whether the value from <paramref name="start"/> to <paramref name="stop"/> says what a test bound to it runs: a lambda,
    /// whose code it is; a name or a chain of names - a function, another test - and each call on it after, what the call it
    /// names gives: <c>make()</c>, <c>mod.make(1)(2)</c>, <c>pytest.mark.slow(f)</c>. Any other - an element, a conditional,
    /// an operator's result - says nothing of it.
    /// </summary>
    private bool Says(int start, int stop)
    {
        if (Is(start, "lambda"))
        {
            return true;
        }

        if (!_scan.IsName(start))
        {
            return false;
        }

        var at = _scan.Next(start);

        while (at < stop && _scan.Is(at, ".") && _scan.IsName(_scan.Next(at)))
        {
            at = _scan.Next(_scan.Next(at));
        }

        while (at < stop && _scan.Is(at, "("))
        {
            at = _scan.Past(at);
        }

        return at >= stop;
    }

    /// <summary>
    /// Whether the value from <paramref name="start"/> to <paramref name="stop"/> is never a callable, so never a test pytest
    /// collects: a literal - a number, a string, bytes, an f-string, strings written one after another, <c>True</c>,
    /// <c>False</c>, <c>None</c>, <c>...</c> - a list, a set or a dict written out, a tuple, and what an operator gives: a
    /// comparison, <c>not</c>, <c>in</c>, <c>is</c>, arithmetic - but <c>and</c> and <c>or</c>, which give one of their
    /// operands, a conditional, a lambda, an <c>await</c> or a <c>yield</c> and a <c>:=</c>, any of which may give one. Each
    /// token at its top read once, and parentheses around one value gone through on a loop.
    /// </summary>
    private bool NeverCalled(int start, int stop)
    {
        while (_scan.Is(start, "(") && _scan.Past(start) >= stop)
        {
            var close = _scan.Match(start);
            var inner = _scan.Next(start);

            if (close < 0)
            {
                return false;
            }

            // An empty pair, or one a comma at its top is in, is a tuple; any other holds one value.
            if (inner >= close || ScanCalls.Split(_scan, inner, close, null).Count > 1)
            {
                return true;
            }

            (start, stop) = (inner, close);
        }

        if (start >= stop)
        {
            return false;
        }

        if ((_scan.Is(start, "[") || _scan.Is(start, "{")) && _scan.Past(start) >= stop)
        {
            return true;
        }

        var (operated, other) = (false, false);

        for (var at = start; at < stop; at = _scan.Opens(at) ? _scan.Past(at) : _scan.Next(at))
        {
            var token = _scan[at];

            // A call, an element or what a bracket holds after something else may give a callable.
            if (_scan.Opens(at))
            {
                other = true;
            }
            else if (_scan.Is(at, ",") || (token.Kind == ScanTokenKind.Punctuation && NeverCallableOperators.Contains(_scan.Text(at))) || (token.Kind == ScanTokenKind.Name && _scan.Text(at) is "not" or "in" or "is"))
            {
                operated = true;
            }
            else if (token.Kind == ScanTokenKind.Name && _scan.Text(at) is "and" or "or" or "if" or "else" or "lambda" or "await" or "yield" || _scan.Is(at, ":="))
            {
                return false;
            }
            else if (!(token.Kind is ScanTokenKind.Number or ScanTokenKind.Text || _scan.Is(at, "...") || (token.Kind == ScanTokenKind.Name && _scan.Text(at) is "True" or "False" or "None")))
            {
                other = true;
            }
        }

        return operated || !other;
    }

    /// <summary>The operators whose result is never a callable where a test is bound: comparisons, arithmetic and bitwise ones, and a comma's tuple is told apart.</summary>
    private static readonly HashSet<string> NeverCallableOperators = new(StringComparer.Ordinal)
    {
        "==", "!=", "<", ">", "<=", ">=", "+", "-", "*", "/", "//", "%", "**", "@", "<<", ">>", "&", "|", "^", "~",
    };

    /// <summary>
    /// Lists each test* name the file binds to a value (<see cref="_boundTests"/>) as a test* function or method is listed: at
    /// a pytest file's top a test of pytest's; in a class by the one rule of a class's members (<see cref="RunsOwn"/>,
    /// <see cref="NamesMember"/>) - a test where the class is a test class and a run of the file runs it there, a test by its type
    /// where the class may be one, and listed for the test classes built on it whatever it is - in groups its caller makes where
    /// a function makes the class - one no run of the file runs there run by those alone (<see cref="ExtractTest.BuiltOn"/>), and
    /// none of a <c>TestCase</c>'s that pytest's naming alone names. One whose value says nothing of what it
    /// runs is marked: the test may run any code of the file's projects. A name
    /// bound to what is never a callable is none of them (<see cref="NeverCalled"/>).
    /// </summary>
    private void BoundTests()
    {
        foreach (var (key, holder, read, line) in _boundTests)
        {
            var name = _extract.Node(key).Name;

            if (holder is not null && !NamesMember(holder, name))
            {
                continue;
            }

            var own = holder is null || RunsOwn(holder, name);
            var test = own && (holder is null || _testTypes.Contains(holder));
            var byType = own && !test && _maybeTestTypes.Contains(holder!);
            IReadOnlyList<string> frameworks = holder is not null && !_pytestTypes.Contains(holder) ? [CodeTestFrameworks.Pytest, CodeTestFrameworks.Unittest] : [CodeTestFrameworks.Pytest];
            var listed = holder is not null && MadeInFunction(holder)
                ? TitledGroup.Test(frameworks, TitledGroup.InCaller(null), name, false, []) with { ByType = true, BuiltOn = !own }
                : new ExtractTest(frameworks) { Name = name, ByType = holder is not null, BuiltOn = !own };

            _extract.Change(key, node => node with { Test = test, TestByType = byType, Listed = listed });

            // Listed, it runs what its value is wherever it is run - on its class, or on one built on it alone.
            if (!read)
            {
                _extract.Dynamic(line, $"the test {name}, bound to a value the reader does not read", BoundTest);
            }
        }
    }

    /// <summary>The elements of the value from <paramref name="value"/> to <paramref name="end"/>, split at its top's commas - a tuple's, a parenthesized or bracketed one's inside its brackets.</summary>
    private List<(int Start, int End)> Pieces(int value, int end)
    {
        var pieces = ScanCalls.Split(_scan, value, end, null);

        return pieces.Count == 1 && (_scan.Is(value, "(") || _scan.Is(value, "[")) && _scan.Match(value) is var close and > 0 && _scan.Next(close) >= end
            ? ScanCalls.Split(_scan, _scan.Next(value), close, null)
            : pieces;
    }

    /// <summary>Whether <paramref name="name"/> is written in capitals: a letter at least, and nothing but capitals, digits and underscores.</summary>
    private static bool Capitals(string name)
        => name.Any(char.IsAsciiLetter) && name.All(character => char.IsAsciiLetter(character) && char.IsUpper(character) || char.IsAsciiDigit(character) || character == '_');

    /// <summary>
    /// The name at <paramref name="at"/> assigned at the file's top or in a class, its signature its target list's, from
    /// <paramref name="signatureStart"/> to <paramref name="signatureEnd"/>, the statement's value from <paramref name="value"/> to <paramref name="end"/>: a constant where its name is written in capitals
    /// and a field otherwise, the module's or the class's name - a class's made with the class, as what a dataclass, an enum or a
    /// model makes of it no name says (<see cref="ExtractNode.WithHolder"/>), and so is one pytest reads. Answers its key.
    /// </summary>
    private QualifiedName AssignName(int at, int signatureStart, int signatureEnd, int value, int end, ScanFrame frame)
    {
        var name = Text(at);
        var qualified = frame.Qualify(name);

        if (frame.Depth == 1)
        {
            Top(name);
        }

        if (frame.Parent is { } holder && _classInfo.TryGetValue(holder, out var info))
        {
            info.Names.Add(name);
        }

        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[at].Line, _scan[_scan.LastOf(end)].EndLine, _scan.Signature(signatureStart, signatureEnd))
        {
            At = (int)_scan[at].Start,
            SubKind = Capitals(name) ? "constant" : "field",
            Scope = frame.Scope,
            Parent = frame.Parent,
            Summary = ScanComments.Summary(_scan, at),
            WithHolder = frame.Owner is not null || RunnerNames.Contains(name),
        });

        // A class's __test__: whether pytest collects its tests, whatever it is named (<see cref="Tested"/>).
        if (name == "__test__" && frame.Owner is not null && value >= 0 && _scan.Next(value) >= end && (Is(value, "True") || Is(value, "False")))
        {
            _collects[frame.Parent!] = Is(value, "True");
        }

        // The module's __all__ is read as the names a * import of it binds where it is a list of string literals alone: the names
        // are what the module publishes (<see cref="FileExtract.Published"/>), the literals this assignment places in the node being
        // its entries. Annotated without a value, or given anything else, it is marked (<see cref="ComputedExports"/>), and the module's
        // public names are published for them.
        if (name == "__all__" && frame.Depth == 1)
        {
            _allLiteral = value >= 0 && IsLiteralList(value, end);

            if (_allLiteral)
            {
                for (var entry = value; entry < end && entry < _scan.Count; entry = _scan.Next(entry))
                {
                    _all.AddRange(_scan[entry].Kind == ScanTokenKind.Text ? _scan.LiteralParts(_scan[entry]).Select(part => part.Value) : []);
                }
            }
            else
            {
                ChangedAll(_scan[at].Line);
            }
        }

        return key;
    }

    /// <summary>
    /// The modules <c>pytest_plugins</c> names, by the strings <paramref name="pieces"/>, its value's: each an import of the file
    /// (<see cref="Asked"/>); one the code computes marked dynamic.
    /// </summary>
    private void Plugins(List<(int Start, int End)> pieces)
    {
        foreach (var piece in pieces)
        {
            var line = _scan[piece.Start].Line;

            if (Constant(_scan, piece) is not { } plugin || !Asked(plugin, beside: false, line))
            {
                _extract.Dynamic(line, ComputedModule, DynamicImport);
            }
        }
    }

    /// <summary>
    /// The attribute at <paramref name="at"/> a method assigns through its receiver - <c>self.x = ...</c>, <c>cls.x: int = 0</c> - its
    /// signature its target list's, from <paramref name="signatureStart"/> to <paramref name="signatureEnd"/>, and its statement to
    /// <paramref name="end"/>, in a method of <paramref name="owner"/>:
    /// the first assignment of a name the class declares nowhere else - in its body, by a method, by an earlier assignment of a method -
    /// is a field of the class, a constant where its name is written in capitals, over the statement's lines and held by the class, as a
    /// name its body assigns is; the receiver and the name kept to it. Any later one is a write of that field, which the method's code
    /// reads as a use of it, as a name the language keeps to itself - <c>__dict__</c> - is no field. Answers the field's key where it
    /// declares one.
    /// </summary>
    private QualifiedName? Attribute(int at, int signatureStart, int signatureEnd, int end, ClassInfo owner)
    {
        var name = Text(at);
        var receiver = _scan.Previous(_scan.Previous(at));

        if ((name.StartsWith("__", StringComparison.Ordinal) && name.EndsWith("__", StringComparison.Ordinal)) || !owner.Names.Add(name))
        {
            return null;
        }

        var qualified = ExtractText.Qualify(owner.Qualified, name);
        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[receiver].Line, _scan[_scan.LastOf(end)].EndLine, _scan.Signature(signatureStart, signatureEnd))
        {
            At = (int)_scan[at].Start,
            SubKind = Capitals(name) ? "constant" : "field",
            Scope = owner.Qualified,
            Parent = owner.Key,
            Summary = ScanComments.Summary(_scan, receiver),
        });

        Keep(receiver, _scan.Next(at));
        return key;
    }

    /// <summary>
    /// A type alias at <paramref name="at"/> - <c>type Name[params] = value</c>, Python 3.12's - where the statement is one: at the
    /// file's top or in a class a type of sub-kind <c>alias</c> over its line, the types its value names its references; inside a
    /// function a local, its value's types the function's. Its type parameters are its own: names no reference is made of, their
    /// bounds' types named. Whether it was one.
    /// </summary>
    private bool TypeAlias(int at, int to, ScanFrame frame)
    {
        var nameAt = _scan.Next(at);

        if (!Is(at, "type") || !_scan.IsName(nameAt))
        {
            return false;
        }

        var types = TypeParameters(nameAt);
        var equal = types.Close >= 0 ? _scan.Next(types.Close) : _scan.Next(nameAt);

        if (!_scan.Is(equal, "=") || equal >= to)
        {
            return false;
        }

        var value = _scan.Next(equal);
        var end = LineEnd(equal, to);
        var name = Text(nameAt);

        if (frame.Owner is null && frame.Depth > 1)
        {
            // A function's own alias: its parameters its own, their bounds and its value read by the function's run where it stands.
            var function = frame.Parent!;
            var own = TypeParameterList(types);
            Defer(at, end, frame, () =>
            {
                TypeParameterBounds(types, function, own);
                TypeNames(_scan, value, end, function, own);
            });
            Keep(at, end);
            return true;
        }

        var qualified = frame.Qualify(name);
        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Type, name, qualified, _scan[at].Line, _scan[_scan.LastOf(end)].EndLine, _scan.Signature(at, value))
        {
            At = (int)_scan[nameAt].Start,
            SubKind = "alias",
            Scope = frame.Scope,
            Parent = frame.Parent,
            Summary = ScanComments.Summary(_scan, at),
        });

        _classes.Add(name);

        if (frame.Depth == 1)
        {
            Top(name);
            _free.Add(name);
        }

        if (frame.Parent is { } holder && _classInfo.TryGetValue(holder, out var info))
        {
            info.Names.Add(name);
        }

        Own(key, types);
        Defer(at, end, frame, () =>
        {
            TypeParameterBounds(types, key, null);
            TypeNames(_scan, value, end, key, null);
        });
        Keep(at, end);
        return true;
    }

    /// <summary>
    /// The type-parameter list written after the name at <paramref name="nameAt"/> - <c>def f[T](...)</c>, <c>class C[T: Base]</c>,
    /// <c>type A[T] = ...</c>, Python 3.12's: its brackets; (-1, -1) where none is written.
    /// </summary>
    private (int Open, int Close) TypeParameters(int nameAt)
        => _scan.IsName(nameAt) && _scan.Is(_scan.Next(nameAt), "[") && _scan.Match(_scan.Next(nameAt)) is var close and > 0 ? (_scan.Next(nameAt), close) : (-1, -1);

    /// <summary>
    /// The names the type-parameter list <paramref name="types"/> declares - <c>T</c>, <c>*Ts</c>, <c>**P</c> - which the code of its
    /// declaration and of every declaration it holds names as its own and no type of the repository's; the list kept to the
    /// declaration. <see langword="null"/> where there is no list.
    /// </summary>
    private HashSet<string>? TypeParameterList((int Open, int Close) types)
    {
        if (types.Open < 0)
        {
            return null;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (from, _) in ScanCalls.Split(_scan, _scan.Next(types.Open), types.Close, null))
        {
            if (TypeParameterAt(from) is var at && _scan.IsName(at))
            {
                names.Add(Text(at));
            }
        }

        Keep(types.Open, _scan.Next(types.Close));
        return names;
    }

    /// <summary>The name a type parameter written from <paramref name="from"/> declares, past its stars.</summary>
    private int TypeParameterAt(int from)
    {
        var at = from;

        while (_scan.Is(at, "*") || _scan.Is(at, "**"))
        {
            at = _scan.Next(at);
        }

        return at;
    }

    /// <summary>Says the declaration of <paramref name="key"/> declares the type parameters <paramref name="types"/> writes, its own and its code's (<see cref="TypeParametersOf"/>).</summary>
    private void Own(QualifiedName key, (int Open, int Close) types)
    {
        if (TypeParameterList(types) is { } names)
        {
            _typeParameters[key] = names;
        }
    }

    /// <summary>
    /// Each bound, constraint and default the type-parameter list <paramref name="types"/> writes: the types it names, references of
    /// the node of <paramref name="key"/> (<see cref="TypeNames"/>), a parameter of the list naming none - those <paramref name="own"/>
    /// holds besides, of a declaration that is no node.
    /// </summary>
    private void TypeParameterBounds((int Open, int Close) types, QualifiedName key, HashSet<string>? own)
    {
        if (types.Open < 0)
        {
            return;
        }

        foreach (var (from, end) in ScanCalls.Split(_scan, _scan.Next(types.Open), types.Close, null))
        {
            var at = TypeParameterAt(from);

            if (_scan.IsName(at) && (_scan.Is(_scan.Next(at), ":") || _scan.Is(_scan.Next(at), "=")) && _scan.Next(_scan.Next(at)) < end)
            {
                TypeNames(_scan, _scan.Next(_scan.Next(at)), end, key, own);
            }
        }
    }

    /// <summary>
    /// The type parameters the code of the node of <paramref name="key"/> sees: its own and those of every declaration around it - a
    /// method's class's, a nested function's function's - as Python's annotation scopes give them to all a declaration holds. Found
    /// once a node, each from the one around it: a node with none of its own shares its holder's.
    /// </summary>
    private ImmutableHashSet<string> TypeParametersOf(QualifiedName key)
    {
        if (_typeParameters.Count == 0)
        {
            return [];
        }

        var path = new List<QualifiedName>();
        var seen = ImmutableHashSet.Create<string>(StringComparer.Ordinal);

        for (QualifiedName? at = _codeOf.GetValueOrDefault(key, key); at is not null; at = _extract.Node(at).Parent)
        {
            if (_typeScopes.TryGetValue(at, out var known))
            {
                seen = known;
                break;
            }

            path.Add(at);
        }

        for (var index = path.Count - 1; index >= 0; index--)
        {
            seen = _typeScopes[path[index]] = _typeParameters.TryGetValue(path[index], out var own) ? seen.Union(own) : seen;
        }

        return seen;
    }

    /// <summary>
    /// Reads what a statement of <paramref name="frame"/> writes from <paramref name="from"/> to <paramref name="to"/> by
    /// <paramref name="read"/> where the code runs it: at the module's top now, as Python runs the module in the order the text writes
    /// it; in a declaration, by the run of the declaration's code when it reaches <paramref name="from"/> (<see cref="_deferred"/>), once
    /// every name of the file is bound and the functions around it are open, so a name imported or declared below the statement - at the
    /// module's top, in a function around it - is the one it reads. Nothing where the statement writes no token there - an annotation
    /// a text ends before, <c>x:</c> - since no run reaches a token that is not written.
    /// </summary>
    private void Defer(int from, int to, ScanFrame frame, Action read)
    {
        if (from >= to)
        {
            return;
        }

        if (frame.Depth == 1)
        {
            read();
            return;
        }

        _deferred[_scan[from].Start] = new Deferred(to, (_, _) => read());
    }

    /// <summary>Marks the tokens from <paramref name="from"/> to <paramref name="to"/>: each kept to the reading that declares it, read by no run of the body it stands in.</summary>
    private void Keep(int from, int to)
    {
        for (var at = Math.Max(from, 0); at < to && at < _scan.Count; at++)
        {
            _kept.Add(_scan[at].Start);
        }
    }

    /// <summary>Says the module's <c>__all__</c> is not a list of string literals the code leaves alone: marked dynamic, and the module's public names published instead (<see cref="Published"/>).</summary>
    private void ChangedAll(int line)
    {
        _allLiteral = false;
        _all.Clear();
        _extract.Dynamic(line, "a module's __all__ the code computes or changes", ComputedExports);
    }

    /// <summary>
    /// The names a <c>*</c> import of the module binds: <c>__all__</c>'s entries where it is a list of string literals the code leaves
    /// alone (<see cref="ComputedExports"/>); else every name bound at the module's top that is not written with a
    /// leading underscore - what it declares and what it imports alike - in the order the file first binds it (<see cref="Top"/>).
    /// </summary>
    private IReadOnlyList<string> Published()
        => _allLiteral
            ? [.. _all]
            : [.. _top.Where(name => !name.StartsWith('_')).Distinct(StringComparer.Ordinal)];

    /// <summary>Says the module's top binds <paramref name="name"/>, once.</summary>
    private void Top(string name)
    {
        if (_bound.Add(name))
        {
            _top.Add(name);
        }
    }

    /// <summary>
    /// Whether the tokens from <paramref name="from"/> to <paramref name="to"/> are a list or a tuple of string literals alone: string
    /// literals one after another with a comma between them and a trailing comma allowed - nothing else, no name, no call, no
    /// concatenation - in a bracket or in parentheses that are the whole of the range, or bare with a comma among them, as Python
    /// writes a tuple; one string in parentheses or alone is a string and no tuple.
    /// </summary>
    private bool IsLiteralList(int from, int to)
    {
        var end = Math.Min(to, _scan.Count);
        var grouped = _scan.Is(from, "[") || _scan.Is(from, "(");
        var close = grouped ? _scan.Match(from) : end;

        if (grouped && (close < 0 || _scan.Next(close) != end))
        {
            return false;
        }

        var strings = 0;
        var commas = 0;

        for (var at = grouped ? _scan.Next(from) : from; at < close;)
        {
            if (_scan[at].Kind != ScanTokenKind.Text)
            {
                return false;
            }

            strings++;
            at = _scan.Next(at);

            if (at >= close)
            {
                break;
            }

            if (!_scan.Is(at, ","))
            {
                return false;
            }

            commas++;
            at = _scan.Next(at);
        }

        return _scan.Is(from, "[") || commas > 0 || (grouped && strings == 0);
    }

    /// <summary>Whether the name at <paramref name="at"/> is the word <paramref name="word"/>.</summary>
    private bool Is(int at, string word) => _scan.IsName(at) && string.Equals(_scan.Text(at), word, StringComparison.Ordinal);

    private string Text(int at) => _scan.Text(at);

    // ---- Functions ----

    /// <summary>
    /// A <c>def</c> at <paramref name="at"/>, with the <paramref name="decorators"/> above it: a member node over its decorators, its head and
    /// its suite - a function at the top or inside another declaration, a method in a class, <c>__init__</c> a constructor - with how many
    /// arguments it takes positionally, a receiver taken off a method's but a static method's, each parameter's annotation and its return
    /// annotation the types they name, its type parameters its own, each decorator's expression and each parameter's default its code -
    /// each of them made around the function, where the function is defined (<see cref="ExtractReference.Around"/>); its body a scope of
    /// its own, closed, whose parent is the function or the module around it and never a class, its suite's statements read in it, and its
    /// head and its code read once every declaration of the file is made (<see cref="Bodies"/>). A test file's <c>test*</c> function and a test class's <c>test*</c>
    /// method are tests, and one of a class that may be a test class by a base another file declares a test by its type; each, and a
    /// <c>test*</c> method of any other class, which a test class may be built on, says what a runner lists it by
    /// (<see cref="ExtractNode.Listed"/>); each parameter one requires names, as a fixture does, the fixture that provides it, but one
    /// a parameter set of pytest's gives it - asked for alone, where nothing says its class is a test class; a function
    /// pytest's or pytest-asyncio's fixture decorator decorates is a fixture named by the decorator's <c>name=</c> where one is given,
    /// never a test. A special method, a set-up, a hook of pytest's and a fixture used for every test run with what holds them
    /// (<see cref="ExtractNode.WithHolder"/>). A <c>def</c> whose head cannot be read is marked so, its lines the code around it.
    /// </summary>
    private void Function(int at, int to, ScanFrame frame, List<(int From, int To)> decorators)
    {
        var asynchronous = Is(at, "async");
        var def = asynchronous ? _scan.Next(at) : at;
        var nameAt = _scan.Next(def);
        var types = TypeParameters(nameAt);
        var open = types.Close >= 0 ? _scan.Next(types.Close) : _scan.Next(nameAt);
        var close = _scan.Is(open, "(") ? _scan.Match(open) : -1;
        var colon = close >= 0 ? HeaderColon(close, to) : -1;

        if (!_scan.IsName(nameAt) || close < 0 || colon < 0)
        {
            _extract.Dynamic(_scan[def].Line, "a def whose head the reader cannot read: its lines read as the code around it", UnreadHead, unread: true);
            return;
        }

        var parameters = Parameters(open, close);
        var returns = _scan.Is(_scan.Next(close), "->") ? _scan.Next(_scan.Next(close)) : -1;
        var first = decorators.Count > 0 ? decorators[0].From - 1 : at;
        _headerColons.Add(colon);
        var (suite, end) = Suite(colon, to, Column(first));
        var defined = Text(nameAt);
        var method = frame.Owner is not null;
        var holder = frame.Parent!;
        var receives = method && !decorators.Any(decorator => Builtin(decorator, "staticmethod", holder));

        // pytest's fixture, told by what binds its decorator's head where the function is defined - a fixture pytest finds is one of a
        // module or a class - and named as pytest names it: by its name= where one is given, else by the function's.
        var fixture = decorators.Select(decorator => FixtureOf(decorator, holder)).FirstOrDefault(found => found is not null);
        var name = fixture is { Name.Length: > 0 } ? fixture.Name : defined;
        var qualified = frame.Qualify(name);
        var body = suite.Count > 0 ? suite[0].From : colon + 1;
        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, name, qualified, _scan[first].Line, _scan[_scan.LastOf(end)].EndLine, _scan.Signature(first, colon))
        {
            At = (int)_scan[nameAt].Start,
            SubKind = fixture is not null ? CodeSubKinds.Fixture : method && name == "__init__" ? "constructor" : method ? "method" : "function",
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = suite.Count > 0 ? _scan[suite[0].From].Line : null,
            Summary = ScanComments.Summary(_scan, first) ?? Docstring(suite),
            Modifiers = [.. (asynchronous ? ["async"] : Array.Empty<string>()), .. decorators.Select(DecoratorName)],
            Skips = defined.StartsWith("test", StringComparison.Ordinal) && ScanCalls.MaySkip(_scan, first, end, marks: false),
            MinArity = Math.Max(0, parameters.Least - (receives ? 1 : 0)),
            MaxArity = parameters.Most is { } most ? Math.Max(0, most - (receives ? 1 : 0)) : null,
            WithHolder = fixture is not null ? fixture.Autouse
                : RunsWithHolder(defined, method, frame.Depth == 1) || decorators.Any(decorator => Packaged(decorator, holder) == "pytest.hookimpl"),
        });

        // The module binds the function by its own name, whatever pytest names a fixture.
        _functions.Add(defined);
        _declared[first] = end;
        Own(key, types);

        if (!method)
        {
            _free.Add(defined);
        }

        if (frame.Depth == 1)
        {
            Top(defined);
        }

        if (receives && _classInfo.TryGetValue(frame.Parent!, out var owner))
        {
            _methods[key] = owner;
        }

        if (method && fixture is not null)
        {
            _typeFixtures[(holder, name)] = key;
        }

        if (fixture is { Autouse: true })
        {
            _shared.Add(name);
        }

        if (method && decorators.Any(decorator => Packaged(decorator, holder) is "abc.abstractmethod" or "abc.abstractproperty"))
        {
            _abstract.Add(holder);
        }

        _generates |= defined == "pytest_generate_tests";

        // A method is bound by its name alone: where a base of its type declares one of that name, along the chain, the method
        // overrides it - looked for among the bases and never in the type itself, as every reader looks for an override. No word of
        // the language says a method overrides, so the reference asks rather than names: a base declaring none is no doubt.
        if (method)
        {
            Reference(key, CodeEdgeKinds.Overrides, defined, _scan[nameAt].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.Base), probe: true, at: _scan[nameAt].Start);
        }

        // The function's body is a scope of its own, closed - what it declares is its own and seen from no other file - whose parent is
        // the function or the module around it and never a class: Python looks a name a body reads up through the functions around it to
        // the module, and reaches a class's names through self, cls or the class's name alone. What it declares is held by the function
        // (<see cref="ScanFrame.Parent"/>) and named under it.
        var outer = Enclosing(frame.Scope)!;
        _extract.Scope(qualified, open: false, parent: outer);
        _enclosing[qualified] = qualified;

        // Read once every declaration of the file is made, before what it holds (<see cref="_bodies"/>): first whether it is a test, which
        // its class's bases decide, read before it; then its head, where the function is defined, as Python runs it - its decorators,
        // its type parameters' bounds, its annotations and defaults, the fixtures its parameters name, each made around the function -
        // then its body, whose locals and parameters are its own and the functions' it holds.
        _bodies.Add(new Body(outer, qualified, key,
            () =>
            {
                // A test is what a runner collects: a function at a pytest file's top pytest's naming names, and a method of a
                // test class a run of the file runs on it (RunsOwn) - pytest's python_functions of a class pytest alone runs,
                // unittest's test* of a TestCase and of a class that may be one by a base another file declares, a test by its
                // type; a fixture never. A runner lists a method of any class wherever a test class is built on that one where
                // either names it - and so, of a class the file does not know is a TestCase, where the naming of a run of any
                // file names it (NamesMember), for a class built on it in a file that run collects runs it: by none of its own
                // runs, of one that may be a TestCase, so no test by its type.
                var own = fixture is null && (method ? RunsOwn(holder, defined) : _naming.CollectsFunction(defined));
                var named = own || (fixture is null && method && NamesMember(holder, defined));
                var test = own && (method ? _testTypes.Contains(holder) : _pytestFile && frame.Depth == 1);
                var byType = own && !test && method && _maybeTestTypes.Contains(holder);
                var listed = named && (test || method);

                // The names the parameter sets of pytest's give a test in place of a fixture of each name: its own decorators', read
                // where it is defined, and those of each class it is written in and of the module. A fixture is given none: pytest
                // parametrizes the tests alone.
                var parametrized = listed
                    ? Parametrized(decorators, holder, _parameterNames.GetValueOrDefault(holder) ?? ParameterNames.None)
                    : ParameterNames.None;

                if (listed)
                {
                    // pytest runs unittest's classes as unittest does, and a class that is neither's may be built on by either's.
                    IReadOnlyList<string> frameworks = method && !_pytestTypes.Contains(holder) ? [CodeTestFrameworks.Pytest, CodeTestFrameworks.Unittest] : [CodeTestFrameworks.Pytest];
                    var cases = parametrized.Cases || decorators.Any(decorator => Packaged(decorator, holder) is { } dotted && CaseDecorators.Contains(dotted));

                    // A class a function makes is run by whatever name its caller binds it to - a group code makes - however
                    // many times it is made.
                    // One no run of the file names - a method of a test class another file's run names alone - is run by a
                    // class built on it alone, never by its own.
                    var listedBy = method && MadeInFunction(holder)
                        ? TitledGroup.Test(frameworks, TitledGroup.InCaller(null), defined, cases, []) with { ByType = true, BuiltOn = !own }
                        : new ExtractTest(frameworks) { Name = defined, Cases = cases, ByType = method, BuiltOn = method && !own };

                    _extract.Change(key, node => node with
                    {
                        Test = test,
                        TestByType = byType,
                        Listed = listedBy,
                    });
                }

                var needs = new List<string>();
                _extract.Around = true;

                try
                {
                    foreach (var decorator in decorators)
                    {
                        Decorator(decorator, key, frame.Owner);
                    }

                    TypeParameterBounds(types, key, null);

                    if (returns >= 0)
                    {
                        TypeNames(_scan, returns, colon, key, null);
                    }

                    foreach (var (from, endOf) in parameters.Annotations)
                    {
                        TypeNames(_scan, from, endOf, key, null);
                    }

                    foreach (var (from, endOf) in parameters.Defaults)
                    {
                        Calls(_text, from, endOf, key, Bind(from, endOf), frame.Owner);
                    }

                    if (listed || fixture is not null)
                    {
                        // Each parameter a test or a fixture requires names the fixture that provides it - but one a parameter set gives
                        // in its place, which no fixture does. A method no class says is a test may be no test at all: its parameters
                        // ask whether there is a fixture of their names, and none is missed where there is not.
                        foreach (var (needed, line) in parameters.Required.Where(required => required.Name is not ("self" or "cls") && !parametrized.Instead(required.Name)))
                        {
                            needs.Add(needed);
                            NeedsFixture(key, needed, line, probe: listed && !test && !byType);
                        }
                    }
                }
                finally
                {
                    _extract.Around = false;
                }

                if (fixture is not null)
                {
                    _fixtures.Add((name, fixture.Cases, needs));
                }
                else if (listed)
                {
                    _tests.Add((key, needs));
                }

                Give(key, holder, needs, parameters.Names);
            },
            () =>
            {
                var bound = Bind(body, end);

                // A parameter the body gives another value is not what it was given.
                if (_given.TryGetValue(key, out var served))
                {
                    served.ExceptWith(bound);
                }

                bound.UnionWith(parameters.Names);
                Calls(_text, body, end, key, bound, frame.Owner);
                return bound;
            }));

        var inside = frame.Inside(qualified, qualified, key, null);
        _walks.Walk(0, 1, _ =>
        {
            Walk(suite, inside);
            return 1;
        });
    }

    /// <summary>
    /// Whether the function named <paramref name="name"/> runs with what holds it, and never by its name (<see cref="ExtractNode.WithHolder"/>):
    /// of a class (<paramref name="method"/>) or the module's top (<paramref name="top"/>) alone, a special one - the language's own for a value
    /// made, an operator, a <c>with</c>, a name a module has not - what a runner runs around tests or asks for them, or a hook of pytest's.
    /// </summary>
    private bool RunsWithHolder(string name, bool method, bool top)
        => (method || top)
            && (IsSpecial(name)
                || name.StartsWith("pytest_", StringComparison.Ordinal)
                || (method ? ClassSetUps : ModuleSetUps).Contains(name)
                || (_pytestFile && name is "setup" or "teardown"));

    /// <summary>Whether <paramref name="name"/> is one Python keeps for what it calls itself: <c>__init__</c>, <c>__enter__</c>, <c>__getitem__</c>.</summary>
    private static bool IsSpecial(string name) => name.Length > 4 && name.StartsWith("__", StringComparison.Ordinal) && name.EndsWith("__", StringComparison.Ordinal);

    /// <summary>Whether Python itself calls <paramref name="node"/>, where code that has it do so writes no name of it: a special method of a class, or function of a module (<see cref="IsSpecial"/>).</summary>
    internal static bool RunsUnnamed(ExtractNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.SubKind is "constructor" or "method" or "function" && IsSpecial(node.Name);
    }

    /// <summary>
    /// Says what of <see cref="Served"/> the function of <paramref name="key"/> is given, for its code to ask of it by that name: what
    /// the fixtures it <paramref name="needs"/> are, and what the function of <paramref name="holder"/>, around it, is given - but for a
    /// name one of its own <paramref name="parameters"/> has.
    /// </summary>
    private void Give(QualifiedName key, QualifiedName holder, List<string> needs, IReadOnlyList<string> parameters)
    {
        HashSet<string> given = [.. needs.Where(Served.ContainsKey)];

        if (_given.TryGetValue(holder, out var around))
        {
            given.UnionWith(around.Where(name => !parameters.Contains(name, StringComparer.Ordinal)));
        }

        if (given.Count > 0)
        {
            _given[key] = given;
        }
    }

    /// <summary>
    /// A reference from the node of <paramref name="key"/> to the fixture <paramref name="name"/> it needs, made around it: which one
    /// that is, the project's pytest says (<see cref="PythonFixtures"/>) and nothing here; a <paramref name="probe"/> where the node may
    /// need none.
    /// Where the fixture is a plugin's that reads a folder by the file's name (<see cref="FoldersOf"/>), each such folder is a path
    /// the node's code makes.
    /// </summary>
    private void NeedsFixture(QualifiedName key, string name, int line, bool probe = false)
    {
        var around = _extract.Around;
        _extract.Around = true;

        if (_typeFixtures.TryGetValue((key, name), out var own))
        {
            Reference(key, CodeEdgeKinds.References, name, line, qualifier: new ExtractQualifier(CodeQualifierKinds.Own, own));
        }
        else
        {
            Reference(key, CodeEdgeKinds.References, name, line, qualifier: new ExtractQualifier(CodeQualifierKinds.Fixture), probe: probe);
        }

        _extract.Around = around;

        foreach (var folder in _pytestFile ? FoldersOf(name) : [])
        {
            if (PathText.Of(PathText.Join(PathText.Here, folder), line, Holder(key)) is { } path)
            {
                _extract.Path(path);
            }
        }
    }

    /// <summary>
    /// The folders beside a test's file the fixture <paramref name="name"/> reads, where it is one of a plugin that finds them by the
    /// file's name, as its documentation says: pytest-datadir's, and pytest-regressions', which keeps its files in pytest-datadir's;
    /// and <c>snapshot</c> - syrupy's, pytest-snapshot's or snapshottest's, each with a place of its own. None of any other fixture.
    /// </summary>
    private string[] FoldersOf(string name)
    {
        var stem = CodeGraphIds.FileName(_path)[..^3];

        return name switch
        {
            "datadir" or "original_datadir" or "lazy_datadir"
                or "data_regression" or "file_regression" or "num_regression" or "ndarrays_regression" or "dataframe_regression" or "image_regression" => [stem],
            "shared_datadir" or "lazy_shared_datadir" => ["data"],
            "snapshot" => [$"__snapshots__/{stem}.ambr", $"__snapshots__/{stem}", $"snapshots/{stem}", $"snapshots/snap_{stem}.py"],
            _ => [],
        };
    }

    /// <summary>
    /// Says a runner makes several cases of each test whose fixtures make them, once every fixture of the file and what each needs is
    /// read: a fixture with <c>params</c> makes a case of each, of every test that needs it - itself, through another fixture of the
    /// file, or as every test does - and a <c>pytest_generate_tests</c> of the file may make them of each test. Fixtures are told by
    /// their names, each reached once from those it needs.
    /// </summary>
    private void CaseFixtures()
    {
        var neededBy = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var cases = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();

        foreach (var (name, own, needs) in _fixtures)
        {
            foreach (var need in needs)
            {
                (neededBy.TryGetValue(need, out var by) ? by : neededBy[need] = []).Add(name);
            }

            if (own && cases.Add(name))
            {
                pending.Push(name);
            }
        }

        while (pending.TryPop(out var name))
        {
            foreach (var by in neededBy.GetValueOrDefault(name) ?? [])
            {
                if (cases.Add(by))
                {
                    pending.Push(by);
                }
            }
        }

        var every = _generates || _shared.Overlaps(cases);

        foreach (var (key, needs) in _tests)
        {
            if (every || needs.Exists(cases.Contains))
            {
                _extract.Change(key, node => node with { Listed = node.Listed! with { Cases = true } });
            }
        }
    }

    /// <summary>The scope a function declared in the scope <paramref name="scope"/> finds the names its body reads in after its own (<see cref="_enclosing"/>): a class's the one around it.</summary>
    private QualifiedName? Enclosing(QualifiedName? scope) => scope is not null && _enclosing.TryGetValue(scope, out var enclosing) ? enclosing : scope;

    /// <summary>The name a decorator is said by, as a modifier: an <c>@</c> and the dotted name it is written with - <c>@dataclass</c>, <c>@pytest.fixture</c>, <c>@app.route</c> - without its arguments.</summary>
    private string DecoratorName((int From, int To) decorator)
        => _scan.IsName(decorator.From)
            ? "@" + string.Join('.', Chain(_scan, decorator.From).TakeWhile(index => index < decorator.To).Select(Text))
            : "@...";

    /// <summary>
    /// The name a <paramref name="decorator"/> calls with the function it decorates: the last of the dotted name it is written with,
    /// where it is that name alone - <c>@task</c>, <c>@pytest.fixture</c> - or that name called once - <c>@app.route("/x")</c>, whose
    /// answer is called with the function; -1 where it is any other expression, whose calls are the ones it writes.
    /// </summary>
    private int Callee((int From, int To) decorator)
    {
        if (!_scan.IsName(decorator.From))
        {
            return -1;
        }

        var last = Chain(_scan, decorator.From).TakeWhile(index => index < decorator.To).Last();
        var after = _scan.Next(last);

        return after >= decorator.To || (_scan.Is(after, "(") && _scan.Match(after) is var close and > 0 && _scan.Next(close) >= decorator.To) ? last : -1;
    }

    /// <summary>
    /// The dotted name a <paramref name="decorator"/>'s name stands for where an import of a package binds its head for the code of
    /// the node of <paramref name="holder"/>, where the decorated declaration is defined - <c>pytest.fixture</c> for
    /// <c>@pytest.fixture</c> of <c>import pytest</c>, and for <c>@fixture</c> of <c>from pytest import fixture</c> - the module's
    /// dotted path and the names after it; <see langword="null"/> where no such import binds it, its head one the file declares, a
    /// relative import's or none.
    /// </summary>
    private string? Packaged((int From, int To) decorator, QualifiedName holder)
    {
        var last = Callee(decorator);

        return last < 0 ? null : Dotted([.. Chain(_scan, decorator.From).TakeWhile(index => index <= last).Select(Text)], holder);
    }

    /// <summary>
    /// The dotted name the chain <paramref name="names"/> stands for where an import of a package binds its head for the code of the
    /// node of <paramref name="key"/>, whatever name the file gives it: the module's dotted path, the name the import takes of it
    /// where it takes one, and the names after the head; <see langword="null"/> where no such import binds it.
    /// </summary>
    private string? Dotted(IReadOnlyList<string> names, QualifiedName key)
    {
        if (BindingOf(names[0], key) is not { Bare: true } through)
        {
            return null;
        }

        var module = through.Path.Replace('/', '.');

        return string.Join('.', [through.Kind == BindingKind.Module ? module : $"{module}.{through.Name}", .. names.Skip(1)]);
    }

    /// <summary>
    /// The dotted name of what the chain <paramref name="names"/> is where the code of <paramref name="run"/> reads it, whatever the
    /// file calls it: what an import of a package binds its head to (<see cref="Dotted"/>); what pytest gives the code by a
    /// parameter's name (<see cref="Served"/>); a name the language answers to, after <c>builtins.</c>, where nothing of the file's has
    /// that name. <see langword="null"/> where the head is anything else: a local, a declaration of the file's, a name nothing says.
    /// </summary>
    private string? Named(IReadOnlyList<string> names, CodeRun run)
    {
        var head = names[0];

        if (Local(head, run.Locals))
        {
            return !_inner.ContainsKey(head) && _given.TryGetValue(run.Key, out var given) && given.Contains(head)
                ? string.Join('.', [Served[head], .. names.Skip(1)])
                : null;
        }

        return run.Own?.Contains(head) == true ? null
            : Dotted(names, run.Key) ?? (Builtins.Contains(head) && !Shadows(head, run.Locals, run.Key) ? $"builtins.{string.Join('.', names)}" : null);
    }

    /// <summary>
    /// Whether <paramref name="decorator"/> is the language's own <paramref name="builtin"/> - <c>@staticmethod</c> - written alone,
    /// a name the code of the node of <paramref name="holder"/> binds to nothing of its own.
    /// </summary>
    private bool Builtin((int From, int To) decorator, string builtin, QualifiedName holder)
        => Is(decorator.From, builtin) && _scan.Next(decorator.From) >= decorator.To && !Shadows(builtin, null, holder);

    /// <summary>
    /// The fixture a decorator makes of its function: the name pytest gives it, empty where that is the function's own; whether it is
    /// used for every test that may be given it; and whether it makes a case of each of its parameters.
    /// </summary>
    private sealed record FixtureMark(string Name, bool Autouse, bool Cases);

    /// <summary>
    /// The fixture <paramref name="decorator"/> makes of the function it decorates (<see cref="FixtureDecorators"/>), read where the
    /// function is defined: named by the string its <c>name=</c> gives, where one does; used for every test by an <c>autouse=</c> that
    /// is anything but <c>False</c>, and making cases by a <c>params=</c> that is anything but <c>None</c>; <see langword="null"/>
    /// where the decorator makes no fixture.
    /// </summary>
    private FixtureMark? FixtureOf((int From, int To) decorator, QualifiedName holder)
    {
        if (Packaged(decorator, holder) is not { } dotted || !FixtureDecorators.Contains(dotted))
        {
            return null;
        }

        var open = _scan.Next(Callee(decorator));
        var arguments = _scan.Is(open, "(") ? ScanCalls.Split(_scan, _scan.Next(open), _scan.Match(open), null) : [];

        bool Says(string keyword, string none)
            => Argument(arguments, keyword, arguments.Count) is { } said && !(said.To - said.From == 1 && Is(said.From, none));

        return new FixtureMark(
            Constant(_scan, Argument(arguments, "name", arguments.Count)) is { } named && IsIdentifier(named) ? named : string.Empty,
            Says("autouse", "False"),
            Says("params", "None"));
    }

    /// <summary>
    /// Whether the class of <paramref name="type"/> is made by a function: declared in one, or in a class that is - each
    /// class walked once, whatever nests in it, its answer kept for those declared in it.
    /// </summary>
    private bool MadeInFunction(QualifiedName type)
    {
        var walked = new List<QualifiedName>();
        var at = type;
        bool made;

        while (!_madeInFunction.TryGetValue(at, out made))
        {
            walked.Add(at);
            var kind = _extract.Node(at).Parent is { } parent ? _extract.Node(parent).Kind : null;

            if (kind != CodeNodeKinds.Type)
            {
                made = kind == CodeNodeKinds.Member;
                break;
            }

            at = _extract.Node(at).Parent!;
        }

        foreach (var each in walked)
        {
            _madeInFunction[each] = made;
        }

        return made;
    }

    /// <summary>
    /// What the parameter sets among <paramref name="marks"/> give a test (<see cref="ParameterSets"/>), on top of what
    /// <paramref name="around"/> gives - the marks of the node it is written in, read in the code of the node of <paramref name="code"/>,
    /// where pytest's import binds them: a decorator's where its declaration is defined, a <c>pytestmark</c>'s where it is assigned. The one
    /// reader of a parameter set, as pytest reads a test's marks and those of each class and the module it is collected under: each names
    /// by its first argument - or its <c>argnames=</c> - a string of names a comma parts, or a list or a tuple of strings; a test's parameter
    /// of one of those names is given its values, and no fixture - but one its <c>indirect=</c> routes to the fixture of that name, as
    /// <c>request.param</c>, whose fixture it still requires: those a list or a tuple of strings names, where it is one, and else every
    /// name of the set where it is anything but <c>False</c> - <c>True</c>, or a value the code computes. Each makes cases of the test,
    /// whatever its names are.
    /// </summary>
    private ParameterNames Parametrized(IEnumerable<(int From, int To)> marks, QualifiedName code, ParameterNames around)
    {
        var given = around.Given;
        var routed = around.Routed;
        var cases = around.Cases;

        foreach (var mark in marks)
        {
            if (Packaged(mark, code) != ParameterSets || _scan.Next(Callee(mark)) is var open && !_scan.Is(open, "("))
            {
                continue;
            }

            var arguments = ScanCalls.Split(_scan, _scan.Next(open), _scan.Match(open), null);
            var names = Strings(Argument(arguments, "argnames", 0)).SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
            given = given.Union(names);
            cases = true;

            if (Argument(arguments, "indirect", 2) is { } indirect && !(indirect.To - indirect.From == 1 && Is(indirect.From, "False")))
            {
                routed = routed.Union(IsStringList(indirect) ? Strings(indirect) : names);
            }
        }

        return new ParameterNames(given, routed, cases);
    }

    /// <summary>
    /// The argument of a call's <paramref name="arguments"/> given by the keyword <paramref name="keyword"/>, its value's tokens; else the
    /// one at <paramref name="position"/> where it and each before it is given by its place; <see langword="null"/> where none is.
    /// </summary>
    private (int From, int To)? Argument(List<(int Start, int End)> arguments, string keyword, int position)
    {
        bool Keyword((int Start, int End) argument) => _scan.IsName(argument.Start) && _scan.Is(_scan.Next(argument.Start), "=");

        if (arguments.FindIndex(argument => Is(argument.Start, keyword) && Keyword(argument)) is var at and >= 0)
        {
            return (_scan.Next(_scan.Next(arguments[at].Start)), arguments[at].End);
        }

        return position < arguments.Count && !arguments.Take(position + 1).Any(Keyword) ? arguments[position] : null;
    }

    /// <summary>The value of the string <paramref name="argument"/> of <paramref name="scan"/> is, where it is one literal with no code in it and nothing more; <see langword="null"/> where it is anything else, or none.</summary>
    private static string? Constant(ScannedText scan, (int From, int To)? argument)
        => argument is { } held && held.From < held.To && held.From < scan.Count && scan[held.From].Kind == ScanTokenKind.Text && scan.Next(held.From) >= held.To
            ? scan.Value(held.From)
            : null;

    /// <summary>The values of the string literals the tokens of <paramref name="argument"/> hold, in order: none where it is none.</summary>
    private IEnumerable<string> Strings((int From, int To)? argument)
    {
        for (var at = argument?.From ?? 0; argument is { } held && at < held.To && at < _scan.Count; at = _scan.Next(at))
        {
            if (_scan[at].Kind == ScanTokenKind.Text && _scan.Value(at) is { } value)
            {
                yield return value;
            }
        }
    }

    /// <summary>Whether the tokens of <paramref name="argument"/> are a list or a tuple of string literals alone, in their brackets: <c>["user"]</c>, <c>("a", "b")</c>.</summary>
    private bool IsStringList((int From, int To) argument)
        => (_scan.Is(argument.From, "[") || _scan.Is(argument.From, "(")) && _scan.Match(argument.From) is var close && close > argument.From && _scan.Next(close) >= argument.To
            && ScanCalls.Split(_scan, _scan.Next(argument.From), close, null).All(piece => _scan.Next(piece.Start) >= piece.End && piece.Start < _scan.Count && _scan[piece.Start].Kind == ScanTokenKind.Text);

    /// <summary>
    /// The names the parameter sets that apply to a test give it (<see cref="Parametrized"/>): each given its values in place of a
    /// fixture of its name, but those routed to that fixture (<see cref="Routed"/>), which it still requires; and whether there is a
    /// set at all, which makes cases of the test.
    /// </summary>
    private sealed record ParameterNames(ImmutableHashSet<string> Given, ImmutableHashSet<string> Routed, bool Cases)
    {
        public static ParameterNames None { get; } = new(ImmutableHashSet.Create<string>(StringComparer.Ordinal), ImmutableHashSet.Create<string>(StringComparer.Ordinal), Cases: false);

        /// <summary>Whether a parameter named <paramref name="name"/> is given values in place of the fixture of its name.</summary>
        public bool Instead(string name) => Given.Contains(name) && !Routed.Contains(name);
    }

    /// <summary>Whether <paramref name="text"/> is a name Python may give a function: a letter or an underscore, then letters, digits and underscores.</summary>
    private static bool IsIdentifier(string text)
        => text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') && text.All(character => char.IsLetterOrDigit(character) || character == '_');

    /// <summary>
    /// The expression of a <paramref name="decorator"/>, the code of the node of <paramref name="key"/>, read whole: what it calls, reads
    /// and holds - the route path or the task name among its literals - and the name it calls with the function it decorates
    /// (<see cref="Callee"/>) a call of what that name binds, of one argument where it is written alone. A name the language answers to
    /// - <c>@property</c>, <c>@staticmethod</c> - names nothing of the repository's; one an import of a package binds - a framework's, a
    /// decorator library's, <c>@pytest.fixture</c>, <c>@functools.wraps(f)</c> - asks whether the repository declares it
    /// (<see cref="ExtractReference.Probe"/>), as no other decorator does: no decorator is told by the name it is written with.
    /// </summary>
    private void Decorator((int From, int To) decorator, QualifiedName key, string? owner)
    {
        var (from, to) = decorator;
        Calls(_text, from, to, key, Bind(from, to), owner, callee: Callee(decorator));
        Keep(from, to);
    }

    // ---- Classes ----

    /// <summary>
    /// A <c>class</c> at <paramref name="at"/>, with the <paramref name="decorators"/> above it: a type node over its decorators, its head and
    /// its suite; its type parameters its own; each base its parentheses name - a name, or a dotted one through an import, a subscript
    /// after it its types' references - an <c>inherits</c> edge to the first and <c>mixesIn</c> to the others, a base the code computes or a
    /// keyword of the class its code; its suite's statements read in its own frame, the names it declares found first so an attribute a
    /// method assigns is told from them, and what the suite holds outside its declarations the class's code. Its head - its decorators,
    /// its type parameters' bounds, its bases - is read where the class is defined, once every name of the file is bound, and its bases
    /// say whether it is a test class (<see cref="Tested"/>). A class another's body holds - a model's <c>Meta</c>, a settings class's <c>Config</c> - is used by
    /// that one, which what it is built on reads it from by no name the code writes. A <c>class</c> whose head cannot be read is
    /// marked so, its lines the code around it.
    /// </summary>
    private void Class(int at, int to, ScanFrame frame, List<(int From, int To)> decorators)
    {
        var nameAt = _scan.Next(at);
        var types = TypeParameters(nameAt);
        var head = types.Close >= 0 ? _scan.Next(types.Close) : _scan.Next(nameAt);
        var colon = _scan.IsName(nameAt) ? HeaderColon(head, to) : -1;

        if (colon < 0)
        {
            _extract.Dynamic(_scan[at].Line, "a class whose head the reader cannot read: its lines read as the code around it", UnreadHead, unread: true);
            return;
        }

        var first = decorators.Count > 0 ? decorators[0].From - 1 : at;
        var (suite, end) = Suite(colon, to, Column(first));
        var name = Text(nameAt);
        var qualified = frame.Qualify(name);
        var body = suite.Count > 0 ? suite[0].From : colon + 1;
        _headerColons.Add(colon);
        var key = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Type, name, qualified, _scan[first].Line, _scan[_scan.LastOf(end)].EndLine, _scan.Signature(first, colon))
        {
            At = (int)_scan[nameAt].Start,
            SubKind = "class",
            Scope = frame.Scope,
            Parent = frame.Parent,
            BodyStart = suite.Count > 0 ? _scan[suite[0].From].Line : null,
            Summary = ScanComments.Summary(_scan, first) ?? Docstring(suite),
            Modifiers = [.. decorators.Select(DecoratorName)],
            Skips = decorators.Count > 0 && ScanCalls.MaySkip(_scan, first, colon, marks: false),
        });

        _classes.Add(name);
        _declared[first] = end;
        Own(key, types);

        if (frame.Owner is null)
        {
            _free.Add(name);
        }

        if (frame.Depth == 1)
        {
            Top(name);
        }

        var pieces = _scan.Is(head, "(") && _scan.Match(head) is var close && close > 0 ? ScanCalls.Split(_scan, _scan.Next(head), close, null) : [];

        // The class's names are found before any of its methods is read, so an attribute a method assigns is told from a name the
        // class declares below the method. A function declared in the class finds the names its body reads in the scope around the
        // class, which a class does not enclose.
        var declared = ClassNames(suite);
        var outer = Enclosing(frame.Scope)!;
        _classInfo[key] = new ClassInfo(key, qualified, [.. declared]);
        _enclosing[qualified] = outer;

        // Read once every declaration of the file is made, before what it holds (<see cref="_bodies"/>): first what its head runs
        // where it is defined - its decorators, its type parameters' bounds, its bases, each made around it, so an import of its own
        // binds none of it - and, by its bases, whether it is a test class; then what its suite holds outside its declarations, the
        // class's own code. A name the suite declares is what the class declares: a read of it in that code is a use of the class's own,
        // as the body sees its own names and none of its bases'.
        _bodies.Add(new Body(outer, null, key,
            () =>
            {
                var cases = Cases.None;
                var abstracted = false;

                // What the class's parameter sets give every test it holds, on top of what the node it is written in gives: its
                // decorators', read where it is defined, and its pytestmark's, its own code.
                var around = _parameterNames.GetValueOrDefault(frame.Parent!) ?? ParameterNames.None;
                var own = Parametrized(_pytestmarks.GetValueOrDefault(key) ?? [], key, Parametrized(decorators, frame.Parent!, ParameterNames.None));
                _parameterNames[key] = new ParameterNames(around.Given.Union(own.Given), around.Routed.Union(own.Routed), around.Cases || own.Cases);

                _extract.Around = true;

                try
                {
                    foreach (var decorator in decorators)
                    {
                        Decorator(decorator, key, frame.Owner);
                    }

                    TypeParameterBounds(types, key, null);
                    var bases = 0;

                    if (decorators.Any(decorator => Packaged(decorator, frame.Parent!) is { } decorated && ByPlace.Contains(decorated)))
                    {
                        _byPlace.Add(key);
                    }

                    foreach (var (from, endOf) in pieces)
                    {
                        abstracted |= IsAbstract(from, endOf, key);

                        if (BaseName(from, endOf, key) is { } named)
                        {
                            Reference(key, bases++ == 0 ? CodeEdgeKinds.Inherits : CodeEdgeKinds.MixesIn, Simple(named.Written), _scan[from].Line, qualifier: named.Qualifier, at: named.At);
                            cases = (Cases)Math.Max((int)cases, (int)CasesOf(named));

                            if (named.Whole is "typing.NamedTuple" or "typing_extensions.NamedTuple")
                            {
                                _byPlace.Add(key);
                            }

                            if (named.Whole is "enum.Enum" or "enum.IntEnum" or "enum.StrEnum" or "enum.Flag" or "enum.IntFlag" or "enum.ReprEnum")
                            {
                                _enums.Add(key);
                            }

                            if (named.Whole is "typing.Protocol" or "typing_extensions.Protocol")
                            {
                                _protocols.Add(key);
                            }

                            // Repository[User]: the base is Repository, the types its subscript names references of the class.
                            if (named.Subscript >= 0)
                            {
                                TypeNames(_scan, _scan.Next(named.Subscript), _scan.Match(named.Subscript), key, null);
                            }
                        }
                        else
                        {
                            // A base the code computes - a call - or a keyword of the class, metaclass=: the code around the class, in
                            // its type parameters' scope.
                            _typed = true;
                            Calls(_text, from, endOf, key, Bind(from, endOf), frame.Owner);
                            _typed = false;
                        }
                    }
                }
                finally
                {
                    _extract.Around = false;
                    _typed = false;
                }

                if (frame.Owner is not null)
                {
                    Reference(frame.Parent!, CodeEdgeKinds.Uses, name, _scan[nameAt].Line, qualifier: new ExtractQualifier(CodeQualifierKinds.Own, key));
                }

                Tested(key, name, cases, abstracted && _abstract.Contains(key));
            },
            () =>
            {
                var bound = Bind(body, end);
                bound.ExceptWith(declared);
                Calls(_text, body, end, key, bound, name, declared);
                return null;
            }));

        var inside = frame.Inside(qualified, qualified, key, name);
        _walks.Walk(0, 1, _ =>
        {
            Walk(suite, inside);
            return 1;
        });
    }

    /// <summary>
    /// The names a class's <paramref name="suite"/> declares in its own statements: each function's and class's, each name assigned or
    /// annotated, each type alias's, and those its compound statements' headers and suites bind - a <c>for</c>'s targets, the names
    /// <c>as</c> gives, what an <c>if</c>'s or a <c>try</c>'s suite assigns - what is the class's whatever line declares it, found before
    /// any of its statements is read. A compound statement's header is read alone and its suite's statements each in their turn, on a
    /// stack, a declaration passed over by its name: each token of the class's own statements is read once, however deep they nest.
    /// </summary>
    private HashSet<string> ClassNames(List<(int From, int To)> suite)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<(int From, int To, bool Clause)>();

        void Push(List<(int From, int To)> statements, bool clauses)
        {
            for (var index = statements.Count - 1; index >= 0; index--)
            {
                pending.Push((statements[index].From, statements[index].To, clauses));
            }
        }

        Push(suite, clauses: false);

        while (pending.TryPop(out var statement))
        {
            var (from, to, clause) = statement;
            var at = from;

            while (_scan.Is(at, "@") && LineEnd(_scan.Next(at), to) is var next && next > at && next < to)
            {
                at = next;
            }

            var keyword = Is(at, "async") ? _scan.Next(at) : at;

            if ((Is(keyword, "def") || Is(keyword, "class") || Is(keyword, "type")) && _scan.IsName(_scan.Next(keyword)))
            {
                names.Add(Text(_scan.Next(keyword)));
                continue;
            }

            // A compound statement: what its header binds, then its suite's statements - a match's, its case clauses.
            var colon = CompoundAt(at, to) is { } compound ? compound.Colon
                : (clause && Is(at, "case")) || Compound.Contains(Text(at)) ? HeaderColon(at, to)
                : -1;

            if (colon > at)
            {
                names.UnionWith(Bind(at, colon));
                Push(Suite(colon, to, Column(at)).Statements, clauses: Is(at, "match"));
                continue;
            }

            foreach (var (start, end) in Simple(at, Math.Min(to, _scan.Count)))
            {
                for (var target = start; target < end && TargetsAt(target, end, attributes: false) is { } targets; target = targets.Value)
                {
                    names.UnionWith(targets.Names.Select(name => Text(name.At)));

                    if (targets.Value < 0)
                    {
                        break;
                    }
                }
            }
        }

        return names;
    }

    /// <summary>
    /// The base the tokens from <paramref name="from"/> to <paramref name="to"/> name, where they are a name or a dotted one, alone or with
    /// one subscript after it (<c>Repository[User]</c>), read in the code of the node of <paramref name="key"/>: written out in dots, a
    /// name an import binds read as what it reaches and a dotted one through the import its head is (<see cref="Receivers"/>), a
    /// class the file declares named as a type, and the subscript's bracket; <see langword="null"/> where they are anything else.
    /// </summary>
    private BaseNamed? BaseName(int from, int to, QualifiedName key)
    {
        var chain = Chain(_scan, from);
        var after = _scan.Next(chain[^1]);
        var subscript = _scan.Is(after, "[") && _scan.Match(after) is var close && close > after && _scan.Next(close) >= to ? after : -1;

        if (!_scan.IsName(from) || Words.Contains(Text(from)) || (subscript < 0 && chain[^1] != _scan.Previous(to)) || chain.Any(index => Words.Contains(Text(index))))
        {
            return null;
        }

        var written = string.Join('.', chain.Select(Text));
        var through = BindingOf(Text(from), key);
        var at = _scan[chain[^1]].Start;

        if (chain.Count == 1 && through is not null)
        {
            // A base an import binds: from m import A as B; class C(B) is built on A, through B.
            return through.Kind == BindingKind.Module ? null : new BaseNamed(through.Name, Itself(through), subscript, through, at) { Whole = Dotted([written], key) };
        }

        if (chain.Count > 1 && through is not null)
        {
            return new BaseNamed(written, Receivers(_scan, chain, null, null, through, chain.Count - 1)[0], subscript, through, at) { Whole = Dotted([.. chain.Select(Text)], key) };
        }

        return new BaseNamed(written, chain.Count > 1 && _classes.Contains(Text(chain[0])) ? new ExtractQualifier(CodeQualifierKinds.Type, QualifiedName.Of(Text(chain[0]))) : null, subscript, null, at);
    }

    /// <summary>The decorators that make a class take its fields by place, in the order they are written in.</summary>
    private static readonly HashSet<string> ByPlace = new(StringComparer.Ordinal)
    {
        "dataclasses.dataclass", "pydantic.dataclasses.dataclass", "attrs.define", "attrs.frozen", "attrs.mutable", "attr.define", "attr.frozen", "attr.mutable", "attr.dataclass",
    };

    /// <summary>The classes made of values given by place - a dataclass (<see cref="ByPlace"/>), a <c>NamedTuple</c> - by key.</summary>
    private readonly HashSet<QualifiedName> _byPlace = [];

    /// <summary>Each name a class annotates, in the order they are written in: the class, the name's key, and where its annotation begins.</summary>
    private readonly List<(QualifiedName Class, QualifiedName Key, int Annotation)> _fields = [];

    /// <summary>The classes built on one of the <c>enum</c> module's, by key.</summary>
    private readonly HashSet<QualifiedName> _enums = [];

    /// <summary>Each name a class's body gives a value, in the order they are written in: the class, and the name's key.</summary>
    private readonly List<(QualifiedName Class, QualifiedName Key)> _valued = [];

    /// <summary>
    /// Says the order of the fields of each class made of values given by place, which no name says: a <c>ClassVar</c> is none of them. And that of the values of each enum, which it is gone
    /// through in, and which <c>auto()</c> counts them by.
    /// </summary>
    private void FieldsByPlace()
    {
        foreach (var (holder, key) in _valued.Where(value => _enums.Contains(value.Class)))
        {
            _extract.Ordered(holder, CodeOrder.Listed, key);
        }

        foreach (var (holder, key, annotation) in _fields.Where(field => _byPlace.Contains(field.Class)))
        {
            if (!_scan.IsName(annotation) || Dotted([.. Chain(_scan, annotation).Select(Text)], holder) is not ("typing.ClassVar" or "typing_extensions.ClassVar"))
            {
                _extract.Ordered(holder, CodeOrder.Making, key);
            }
        }
    }

    /// <summary>The classes that name <c>Protocol</c> a base, by key: a class that gives each member of one meets it, whatever it names.</summary>
    private readonly HashSet<QualifiedName> _protocols = [];

    /// <summary>
    /// Marks each member the file's protocols declare as one a class meets by its shape (<see cref="CodeGraphLimit.MetByShape"/>), but
    /// what makes an object of a class, which no checker asks of one that stands in a protocol's place.
    /// </summary>
    private void ProtocolMembers()
    {
        if (_protocols.Count == 0)
        {
            return;
        }

        foreach (var node in _extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member && node.Parent is { } parent && _protocols.Contains(parent) && !PythonOrders.Makers.Contains(node.Name)).ToList())
        {
            _extract.Dynamic(new ExtractDynamic(node.Start, $"a member of the Protocol {_extract.Node(node.Parent!).Name}, which a class that gives its members meets without naming it", CodeGraphLimit.MetByShape) { Unbound = node.Name, Node = node.Id });
        }
    }

    /// <summary>
    /// Whether what the tokens from <paramref name="from"/> to <paramref name="to"/> give the class of <paramref name="key"/> keeps it
    /// from being made while a method of it is abstract: the base <c>abc.ABC</c>, or <c>metaclass=</c> <c>abc.ABCMeta</c>.
    /// </summary>
    private bool IsAbstract(int from, int to, QualifiedName key)
    {
        var at = Is(from, "metaclass") && _scan.Is(_scan.Next(from), "=") ? _scan.Next(_scan.Next(from)) : from;

        return at < to && _scan.IsName(at) && Dotted([.. Chain(_scan, at).Select(Text)], key) is "abc.ABC" or "abc.ABCMeta";
    }

    /// <summary>A base a class names (<see cref="BaseName"/>): written out in dots, what it is qualified by, its subscript's bracket or -1, the binding of the import its head is, where one is, and where its last name begins in the file's text.</summary>
    private sealed record BaseNamed(string Written, ExtractQualifier? Qualifier, int Subscript, Binding? Through, long At)
    {
        /// <summary>The whole dotted name an import of a package binds it to (<see cref="Dotted"/>); null of any other.</summary>
        public string? Whole { get; init; }
    }

    /// <summary>
    /// The classes of the libraries themselves that are <c>TestCase</c> subclasses, by their whole names: one an import binds to such a
    /// name is one whether or not the checker finds the library's types. Every other is one where the checker says so.
    /// </summary>
    private static readonly FrozenSet<string> LibraryCases = new[]
    {
        "unittest.TestCase", "unittest.IsolatedAsyncioTestCase", "unittest.case.TestCase", "unittest.async_case.IsolatedAsyncioTestCase",
        "django.test.SimpleTestCase", "django.test.TransactionTestCase", "django.test.TestCase", "django.test.LiveServerTestCase",
        "django.test.testcases.SimpleTestCase", "django.test.testcases.TransactionTestCase", "django.test.testcases.TestCase", "django.test.testcases.LiveServerTestCase",
        "django.contrib.staticfiles.testing.StaticLiveServerTestCase",
        "rest_framework.test.APISimpleTestCase", "rest_framework.test.APITransactionTestCase", "rest_framework.test.APITestCase", "rest_framework.test.APILiveServerTestCase",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// What the base <paramref name="named"/> makes a class built on it by its type, as unittest runs one: a <c>TestCase</c> subclass
    /// where an import binds it to one of the libraries' own (<see cref="LibraryCases"/>) - <c>unittest.TestCase</c>,
    /// <c>from django.test import TestCase</c> - or it names a class of the file that is one; neither
    /// where it names a class of the file that is neither, or a name the language answers to; and one that may be one where it names
    /// anything else - a class an import reaches, a class of the file that may be, a name a <c>*</c> import may bind, which binds no name
    /// the file can read - for the project's type checker to say, whatever its name.
    /// </summary>
    private Cases CasesOf(BaseNamed named)
    {
        var last = Simple(named.Written);

        if (named.Through is not null)
        {
            return named.Whole is { } whole && LibraryCases.Contains(whole) ? Cases.Case : Cases.Maybe;
        }

        return _cases.TryGetValue(last, out var cases) ? cases
            : Builtins.Contains(named.Written) ? Cases.None
            : Cases.Maybe;
    }

    /// <summary>
    /// Says what the class of <paramref name="key"/>, named <paramref name="name"/>, is by its bases' <paramref name="cases"/>: a
    /// <c>TestCase</c> subclass is a test class wherever it is declared, as unittest runs it by its type, and a type every class built on
    /// it is a test class by (<see cref="ExtractNode.TestBase"/>); a pytest file's <c>Test*</c> class is a test class whatever its bases
    /// are, and so is one that says <c>__test__ = True</c>, as pytest collects one there alone; any other class, of any file, that may
    /// be one by a base another file declares says so (<see cref="ExtractNode.TestByType"/>), for the project's checker to say. Its methods named <c>test*</c> are tests, or tests by their type, as it is. No runner runs its own tests
    /// (<see cref="ExtractNode.RunsNone"/>) where it cannot be made, an <paramref name="abstracted"/> method of its own left to the
    /// classes built on it - nor - of a class pytest
    /// alone runs - where it says <c>__test__ = False</c> or makes itself, by an <c>__init__</c> or a <c>__new__</c> of its own.
    /// </summary>
    private void Tested(QualifiedName key, string name, Cases cases, bool abstracted)
    {
        _cases[name] = cases;
        bool? collects = _collects.TryGetValue(key, out var said) ? said : null;
        var testBase = cases == Cases.Case;
        var test = testBase || (_pytestFile && (collects == true || _naming.CollectsClass(name)));
        var byType = !test && cases == Cases.Maybe;

        if (test)
        {
            _testTypes.Add(key);
        }
        else if (byType)
        {
            _maybeTestTypes.Add(key);
        }

        if (test && cases == Cases.None)
        {
            _pytestTypes.Add(key);
        }

        if (test || byType)
        {
            var none = abstracted || (cases == Cases.None && (collects == false || _extract.Holds(key, "__init__") || _extract.Holds(key, "__new__")));
            _extract.Change(key, node => node with { Test = test, TestBase = testBase, TestByType = byType, RunsNone = none });
        }
    }

    // ---- Imports ----

    /// <summary>
    /// The file's imports, each the import of the frame it is written in: <c>import a.b.c</c> - the package <c>a</c> by the name the code
    /// gives it, and the module <c>a.b.c</c> reached by the dotted names to it, as Python binds <c>a</c> and reaches each module through
    /// it, a step between them - <c>a.b</c> - a module of its own where the code reaches it (<see cref="Receivers"/>);
    /// <c>import a.b.c as m</c> - the module, reached by <c>m</c>; <c>from a.b import c, d as e</c> - the module, showing each name it
    /// binds, and each name where it is a module of its own, else the name the module binds by it (<see cref="ExtractImport.Binds"/>),
    /// reached by the name the code gives it, so <c>c.f()</c> finds <c>f</c> in either; <c>from a.b import *</c> - the names the module
    /// publishes. One at the module's top - in its conditional blocks too - binds names of the module, its importers' too
    /// (<see cref="ExtractImport.Reexports"/>), and what a <c>*</c> import of the module binds; one in a function or a class binds for
    /// the code of that declaration alone, and is reached by a prefix no other code of the file writes. A module by a bare name is looked
    /// for from the file's own directory up to the tree's root, the nearest first, then under the roots of the layout
    /// (<see cref="Places"/>); one by a relative path, beside the file.
    /// </summary>
    private void Import(int at, int to, ScanFrame frame)
    {
        Keep(at, to);
        var line = _scan[at].Line;
        var top = frame.Depth == 1;
        var holder = frame.Parent!;

        // What a declaration imports is reached by a prefix of its own: its id, a colon after it, which no name of the language writes.
        var own = top ? string.Empty : $"{holder.Whole()}:";

        if (Is(at, "import"))
        {
            foreach (var (from, _) in ScanCalls.Split(_scan, _scan.Next(at), to, null))
            {
                var chain = Chain(_scan, from);
                var alias = _scan.Is(_scan.Next(chain[^1]), "as") && _scan.IsName(_scan.Next(_scan.Next(chain[^1]))) ? Text(_scan.Next(_scan.Next(chain[^1]))) : null;

                // import a.b.c as m: m is the module a.b.c.
                if (alias is not null)
                {
                    var path = string.Join('/', chain.Select(Text));
                    Imports(Reaching(0, path, line), own + alias, top);
                    Bind(holder, new Binding(BindingKind.Module, alias, path, own + alias, null, path) { Bare = true }, frame);
                    continue;
                }

                // import a.b.c: a is the package a, and the module a.b.c is reached by a.b.c.
                var head = Text(from);
                var binding = Bind(holder, new Binding(BindingKind.Module, head, head, own + head, null, head) { Bare = true }, frame);
                Imports(Reaching(0, head, line), own + head, top);

                if (chain.Count > 1)
                {
                    var step = binding.Head;

                    foreach (var name in chain.Skip(1))
                    {
                        step = step.Next.TryGetValue(Text(name), out var next) ? next : step.Next[Text(name)] = new ImportStep(step, Text(name), line);
                    }

                    Reached(step, binding);
                }
            }

            return;
        }

        // from [.]*module import names: the dots a relative path, the module a bare name or a path beside the file.
        var cursor = _scan.Next(at);
        var dots = 0;

        while (_scan.Is(cursor, ".") || _scan.Is(cursor, "..."))
        {
            dots += _scan.Is(cursor, "...") ? 3 : 1;
            cursor = _scan.Next(cursor);
        }

        var module = new List<string>();

        while (_scan.IsName(cursor) && !Is(cursor, "import"))
        {
            module.Add(Text(cursor));
            cursor = _scan.Is(_scan.Next(cursor), ".") && _scan.IsName(_scan.Next(_scan.Next(cursor))) ? _scan.Next(_scan.Next(cursor)) : _scan.Next(cursor);
        }

        if (!Is(cursor, "import"))
        {
            return;
        }

        var names = _scan.Next(cursor);

        if (_scan.Is(names, "("))
        {
            names = _scan.Next(names);
        }

        var modulePath = string.Join('/', module);

        // from m import *: the names the module publishes, alone - at the module's top names of the module's too.
        if (_scan.Is(names, "*"))
        {
            foreach (var imported in Reaching(dots, modulePath, line))
            {
                _extract.Import(imported with { Published = true, Reexports = top });
            }

            if (top)
            {
                _starred = true;
            }

            return;
        }

        var importedNames = new List<(string Name, string? Alias)>();

        foreach (var (from, _) in ScanCalls.Split(_scan, names, to, null))
        {
            if (_scan.IsName(from))
            {
                importedNames.Add((Text(from), _scan.Is(_scan.Next(from), "as") && _scan.IsName(_scan.Next(_scan.Next(from))) ? Text(_scan.Next(_scan.Next(from))) : null));
            }
        }

        var plain = importedNames.Where(item => item.Alias is null).Select(item => item.Name).ToList();

        if (plain.Count > 0)
        {
            Imports(Reaching(dots, modulePath, line), top ? null : own, top, plain);
        }

        foreach (var (name, alias) in importedNames)
        {
            var local = alias ?? name;
            var prefix = own + local;

            // A renamed name is shown by the module under the name the code gives it.
            if (alias is not null)
            {
                Imports(Reaching(dots, modulePath, line), prefix, top, [name]);
            }

            // The name where it is a module of its own, else the name the module binds by it: reached through the name the code gives
            // it, so x.f() finds f in either - the module's f, or the member f of the class the module binds as x.
            foreach (var imported in ReachingName(dots, modulePath, name, line))
            {
                _extract.Import(imported with { Prefix = prefix, Reexports = top });
            }

            Bind(holder, new Binding(alias is null ? BindingKind.Shown : BindingKind.Renamed, local, name, prefix, alias is null ? (top ? null : own) : prefix, modulePath) { Bare = dots == 0 }, frame);
        }
    }

    /// <summary>
    /// Makes the module the string <paramref name="named"/> names an import of the file, once, reached by a prefix no code writes: a
    /// module by its dotted name, or - where the call is given the file's own package besides (<paramref name="beside"/>) - one named
    /// as a relative import names it. Whether it names one; never where it is <see langword="null"/>, a name the code computes.
    /// </summary>
    private bool Asked(string? named, bool beside, int line)
    {
        var path = named?.TrimStart('.') ?? string.Empty;
        var dots = (named?.Length ?? 0) - path.Length;

        if (!path.Split('.').All(IsIdentifier) || (dots > 0 && !beside))
        {
            return false;
        }

        var prefix = $"import {named}";

        if (_asked.Add(prefix))
        {
            Imports(Reaching(dots, path.Replace('.', '/'), line), prefix, reexports: false);
        }

        return true;
    }

    /// <summary>
    /// A use, from the node of <paramref name="key"/>, of the declaration the string <paramref name="dotted"/> names by its module's
    /// dotted path and its own name after it, as a mock finds what it takes the place of: the name of what the names before it stand
    /// for - a module, or a class the module before it holds - an import of the file, made once, reached by a prefix no code writes.
    /// Nothing where the string is no such name.
    /// </summary>
    private void UseNamed(string dotted, int line, QualifiedName key)
    {
        var names = dotted.Split('.', ':');

        if (names.Length < 2 || !names.All(IsIdentifier))
        {
            return;
        }

        var path = string.Join('/', names[..^1]);
        var prefix = $"\"{path}\"";

        if (_asked.Add(prefix))
        {
            Imports(names.Length == 2 ? Reaching(0, path, line) : [], prefix, reexports: false);

            foreach (var imported in names.Length > 2 ? ReachingName(0, string.Join('/', names[..^2]), names[^2], line) : [])
            {
                _extract.Import(imported with { Prefix = prefix });
            }
        }

        Reference(key, CodeEdgeKinds.Uses, names[^1], line, qualifier: new ExtractQualifier(CodeQualifierKinds.Prefix, QualifiedName.Of(prefix)));
    }

    /// <summary>Makes each of <paramref name="places"/> an import of the file: reached by <paramref name="prefix"/>, showing <paramref name="show"/>, and - where <paramref name="reexports"/> - the file's importers' too.</summary>
    private void Imports(IEnumerable<ExtractImport> places, string? prefix, bool reexports, IReadOnlyList<string>? show = null)
    {
        foreach (var place in places)
        {
            _extract.Import(place with { Prefix = prefix, Show = show, Reexports = reexports });
        }
    }

    /// <summary>
    /// Says the import that binds <paramref name="binding"/> binds it for the code of the node of <paramref name="holder"/> - the
    /// module's for one at its top, which is a name of the module too (<see cref="Top"/>), and a class's for its own code alone where
    /// <paramref name="frame"/> is a class's body - and answers the binding the code reaches it by: <c>import a.b</c> and
    /// <c>import a.c</c> bind <c>a</c> once, the steps of both reached through it.
    /// </summary>
    private Binding Bind(QualifiedName holder, Binding binding, ScanFrame frame)
    {
        var top = frame.Depth == 1;
        var bindings = top ? _bindings : _local.TryGetValue(holder, out var held) ? held.Names : (_local[holder] = new LocalBindings(frame.Owner is not null)).Names;

        if (top)
        {
            Top(binding.Local);
        }

        if (binding.Kind == BindingKind.Module && bindings.TryGetValue(binding.Local, out var was) && was.Kind == BindingKind.Module && was.Prefix == binding.Prefix && was.Path == binding.Path)
        {
            return was;
        }

        return bindings[binding.Local] = binding;
    }

    /// <summary>
    /// The binding an import makes of <paramref name="name"/> for the code of the node of <paramref name="key"/> - the one place a name
    /// the code reads is bound to an import, in whatever text the file's code is, a string annotation's and an f-string's field among it:
    /// the declaration's own the code is of - a method's for the annotation of an attribute it assigns (<see cref="_codeOf"/>) - a
    /// class's for the class's own code alone - its body's and its fields' values - then the
    /// nearest function's around it that imports it, as Python looks a name up through the functions around a body and passes a class
    /// over (<see cref="_enclosed"/>), else the module's top's; none where no import binds it. What a declaration's head runs, made around
    /// it (<see cref="ScanExtract.Around"/>) - its decorators, bases, annotations and defaults - is the code of the node that holds the
    /// declaration, as Python runs it where the declaration is defined: its names are bound there, never by the declaration's own
    /// imports. Each name is looked for in two declarations' imports and the functions open at most, never by a walk up the file's nodes.
    /// </summary>
    private Binding? BindingOf(string name, QualifiedName key)
    {
        if (_local.Count > 0 && (_extract.Around ? _extract.Node(key).Parent : _codeOf.GetValueOrDefault(key, key)) is { } code)
        {
            if (_local.TryGetValue(code, out var own) && own.Names.TryGetValue(name, out var local))
            {
                return local;
            }

            // A field's or a constant's value in a class's body is the class's own code, whose imports bind it.
            if (OfClassBody(code) && _extract.Node(code).Parent is { } holder && _local.TryGetValue(holder, out var held) && held.Class
                && held.Names.TryGetValue(name, out var classLocal))
            {
                return classLocal;
            }
        }

        if (_enclosed.TryGetValue(name, out var enclosed))
        {
            return enclosed[^1];
        }

        return _bindings.TryGetValue(name, out var atTop) ? atTop : null;
    }

    /// <summary>Whether the node of <paramref name="key"/> is a name a class's body assigns - a field or a constant - whose value is the class's own code.</summary>
    private bool OfClassBody(QualifiedName key) => _extract.Node(key) is { Kind: CodeNodeKinds.Member, SubKind: "field" or "constant" };

    /// <summary>
    /// What a reference to the name an import binds is qualified by: the prefix of the import that shows it, where one has a prefix -
    /// a renamed one, one a declaration makes - and none where an import shows it by the name itself.
    /// </summary>
    private static ExtractQualifier? Itself(Binding binding) => binding.Shows is { } shows ? new ExtractQualifier(CodeQualifierKinds.Prefix, QualifiedName.Of(shows)) : null;

    /// <summary>
    /// The module path of <paramref name="chain"/> of <paramref name="scan"/>, whose head <paramref name="binding"/> binds: the steps of the
    /// binding's dotted import the longest run of the chain's names before its last reaches - its head, then each name a step past the one
    /// before it - one for each name of that run, the head among them. The chain's names past it are what the module holds.
    /// </summary>
    private static List<ImportStep> StepsOf(ScannedText scan, List<int> chain, Binding binding)
    {
        var steps = new List<ImportStep> { binding.Head };

        while (steps.Count < chain.Count - 1 && steps[^1].Next.TryGetValue(scan.Text(chain[steps.Count]), out var next))
        {
            steps.Add(next);
        }

        return steps;
    }

    /// <summary>
    /// The prefix the module of <paramref name="step"/>, a step of <paramref name="binding"/>'s dotted import, is reached by: the binding's,
    /// with each name from its head to the step - each step's found once, from the one before it (<see cref="ImportStep.Reach"/>) - and an
    /// import of the module made where none is yet, the import of the binding's head being made with the binding.
    /// </summary>
    private string Reached(ImportStep step, Binding binding)
    {
        var unknown = new Stack<ImportStep>();
        var at = step;

        while (at.Reach is null)
        {
            unknown.Push(at);
            at = at.Before!;
        }

        var prefix = at.Reach;

        while (unknown.TryPop(out var next))
        {
            prefix = next.Reach = $"{prefix}.{next.Name}";
        }

        if (!step.Imported)
        {
            step.Imported = true;
            var names = new List<string>();

            for (var on = step; on.Before is not null; on = on.Before)
            {
                names.Add(on.Name);
            }

            names.Reverse();
            Imports(Reaching(0, $"{binding.Path}/{string.Join('/', names)}", step.Line), prefix, reexports: false);
        }

        return prefix;
    }

    /// <summary>
    /// The imports that reach the module whose path in the tree's layout is <paramref name="path"/> - its dotted name with a slash for
    /// each dot - at each place it is looked for (<see cref="Places"/>): a package's <c>__init__.py</c> and else the module's <c>.py</c>,
    /// each place standing in for the one before it (<see cref="ExtractImport.Fallback"/>), so the linker takes the first that names a
    /// file of the tree - whichever it is, one import.
    /// </summary>
    private IEnumerable<ExtractImport> Reaching(int dots, string path, int line)
        => dots == 0 && path.Length == 0 ? [] : Run(Places(dots).SelectMany(place => Module(place, path, line)));

    /// <summary>
    /// The imports that reach what <c>from m import name</c> binds by <paramref name="name"/>, <paramref name="path"/> being <c>m</c>'s: at
    /// each place, the module <c>m.name</c> where it is one, else the name <c>m</c> binds by it (<see cref="ExtractImport.Binds"/>) - so the
    /// name is taken from the module Python finds at the nearest place.
    /// </summary>
    private IEnumerable<ExtractImport> ReachingName(int dots, string path, string name, int line)
        => dots == 0 && path.Length == 0 ? [] : Run(Places(dots).SelectMany(place => Module(place, path.Length == 0 ? name : $"{path}/{name}", line)
            .Concat(Module(place, path, line).Select(import => import with { Show = [name], Binds = true }))));

    /// <summary><paramref name="places"/>, each after the first standing in for the one before it: one run, one import.</summary>
    private static IEnumerable<ExtractImport> Run(IEnumerable<ExtractImport> places)
        => places.Select((place, at) => at == 0 ? place : place with { Fallback = true });

    /// <summary>The module <paramref name="path"/> at <paramref name="place"/>: its package's <c>__init__.py</c>, then its <c>.py</c>; a relative import's own package where it names none.</summary>
    private static IEnumerable<ExtractImport> Module(Place place, string path, int line)
        => path.Length == 0
            ? [new ExtractImport(place.Form, $"{place.Beside}__init__.py", line) { Layout = place.Layout, Either = place.Either }]
            : [
                new ExtractImport(place.Form, $"{place.Beside}{path}/__init__.py", line) { Layout = place.Layout, Either = place.Either },
                new ExtractImport(place.Form, $"{place.Beside}{path}.py", line) { Layout = place.Layout, Either = place.Either },
            ];

    /// <summary>
    /// The places a module is looked for from this file, in order. Where <paramref name="dots"/> is none - a bare name - the file's own
    /// directory and each one above it to the tree's root, the nearest first: each a place of the layout (<see cref="ExtractImport.Layout"/>),
    /// which the linker passes over where its directory is a unit of the layout around the file (<see cref="FileExtract.FolderUnit"/>), so
    /// the first directory above the file's package is tried first, as a Python import is searched from above its package - the file's
    /// own directory, where it is no package and not the tree's root, one of two places the name may stand at
    /// (<see cref="ExtractImport.Either"/>), the module the file's own directory holds when it is run as a script and the one above when
    /// it is imported as a module of a namespace package; then under the roots of the layout (<see cref="CodeImportForms.Rooted"/>), the
    /// directory a package's top stands in, as <c>src/</c> of a project's packages is. Where the import is relative, beside the file, its
    /// directory once for each dot past the first.
    /// </summary>
    private IEnumerable<Place> Places(int dots)
    {
        if (dots > 0)
        {
            yield return new Place(CodeImportForms.Relative, string.Concat(Enumerable.Repeat("../", dots - 1)), Layout: false, Either: false);
            yield break;
        }

        var depth = _path.Count(character => character == '/');

        for (var level = 0; level <= depth; level++)
        {
            yield return new Place(CodeImportForms.Relative, string.Concat(Enumerable.Repeat("../", level)), Layout: true, Either: level == 0 && depth > 0);
        }

        yield return new Place(CodeImportForms.Rooted, string.Empty, Layout: false, Either: false);
    }

    /// <summary>One place a module is looked for: the form of its import, what its path is written after, whether it is a place of the layout, and whether it is one of two places the name may stand at.</summary>
    private sealed record Place(string Form, string Beside, bool Layout, bool Either);

    /// <summary>What a name an import binds reaches: a name the module shows, a name renamed, or a module.</summary>
    private enum BindingKind { Shown, Renamed, Module }

    /// <summary>
    /// A name an import binds: what it reaches, the name the code gives it, the name the module binds - or the module's path, for a
    /// module - the prefix the code reaches through it by, the prefix of the import that shows the name itself where one has a prefix,
    /// and the path of the module it is reached in.
    /// </summary>
    private sealed record Binding(BindingKind Kind, string Local, string Name, string Prefix, string? Shows, string Path)
    {
        /// <summary>The head of the names reached through it, its own: the steps of a dotted import past it, each a module.</summary>
        public ImportStep Head { get; } = new(null, Local, 0) { Imported = true, Reach = Prefix };

        /// <summary>
        /// Whether the import that binds it names its module by a bare name - <c>import pytest</c>, <c>from flask import Flask</c> -
        /// which a package installed beside the repository may answer as well as a module of its own; never one a relative import
        /// binds, which is a module beside the file.
        /// </summary>
        public bool Bare { get; init; }
    }

    /// <summary>The names the imports of one function or class bind for its code: whether it is a class, whose names are its own code's alone.</summary>
    private sealed class LocalBindings(bool @class)
    {
        /// <summary>Whether the declaration is a class.</summary>
        public bool Class { get; } = @class;

        /// <summary>The names, by the name the code reaches them by.</summary>
        public Dictionary<string, Binding> Names { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>One name of a dotted import past its head - <c>b</c> and <c>c</c> of <c>import a.b.c</c> - a module reached through the names to it.</summary>
    private sealed class ImportStep(ImportStep? before, string name, int line)
    {
        /// <summary>The step it is a name past; none for a binding's head.</summary>
        public ImportStep? Before { get; } = before;

        /// <summary>Its name.</summary>
        public string Name { get; } = name;

        /// <summary>The line of the import that names it.</summary>
        public int Line { get; } = line;

        /// <summary>The steps past it, by name.</summary>
        public Dictionary<string, ImportStep> Next { get; } = new(StringComparer.Ordinal);

        /// <summary>Whether the file's extract holds an import of its module.</summary>
        public bool Imported { get; set; }

        /// <summary>The prefix its module is reached by, once found (<see cref="Reached"/>): the binding's for its head, and each step's the one before it with its name.</summary>
        public string? Reach { get; set; }
    }

    // ---- What a body binds and calls ----

    /// <summary>
    /// Each name the tokens from <paramref name="from"/> to <paramref name="to"/> bind as locals, as Python binds them: each name of the
    /// target lists a statement assigns or annotates (<see cref="TargetsAt"/>: <c>x = ...</c>, <c>x: int</c>, <c>a, *b = ...</c>,
    /// <c>(a, b) = ...</c>), a name before an <c>=</c> or an assigning operator at no group's depth, a walrus's name at any depth, a
    /// <c>for</c>'s targets, the names <c>as</c> gives, a <c>case</c>'s captures (<see cref="_captures"/>) - and the names a
    /// <c>global</c> or a <c>nonlocal</c> declares bound nowhere here, wherever they are written. What binds names of its own is passed
    /// over: a declaration the tokens hold, whole and at once (<see cref="_declared"/>); an import, whose names the code is bound to
    /// through it (<see cref="BindingOf"/>); and a lambda's parameters and a comprehension's targets, which the run of its own code binds
    /// (<see cref="CallAt"/>). Each token is looked at once.
    /// </summary>
    private HashSet<string> Bind(int from, int to)
    {
        var bound = new HashSet<string>(StringComparer.Ordinal);
        var outer = new HashSet<string>(StringComparer.Ordinal);
        var comprehensions = ComprehensionsOf(_scan);
        var depth = 0;

        for (var at = from; at < to && at < _scan.Count; at = _scan.Next(at))
        {
            if (_declared.TryGetValue(at, out var past))
            {
                at = past - 1;
                continue;
            }

            if (_captures.Contains(_scan[at].Start))
            {
                bound.Add(Text(at));
                continue;
            }

            // A statement's target lists: each name bound, and the reading goes on from the value, past what the targets and an
            // annotation write - no name of an annotation is bound by the = after it.
            if (depth == 0 && StatementHead(at) && AssignedFrom(at, to, bound) is var value && value > at)
            {
                at = value - 1;
                continue;
            }

            if (_scan.Opens(at))
            {
                depth++;
                continue;
            }

            if (_scan.Is(at, ")") || _scan.Is(at, "]") || _scan.Is(at, "}"))
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }

            if (!_scan.IsName(at))
            {
                continue;
            }

            var word = Text(at);

            if (Words.Contains(word))
            {
                if (word == "lambda")
                {
                    // A lambda's parameters are its own: passed over to its colon.
                    at = Math.Min(ScanCalls.TopLevel(_scan, _scan.Next(at), to, ":", null), to) - 1;
                }
                else if ((word == "for" && !comprehensions.Fors.Contains(at)) || word == "as")
                {
                    at = BindTargets(at, to, bound);
                }
                else if (word == "import")
                {
                    at = StatementStop(at, to) - 1;
                }
                else if (word is "global" or "nonlocal")
                {
                    for (var index = _scan.Next(at); index < to && index < _scan.Count && (_scan.IsName(index) || _scan.Is(index, ",")); index = _scan.Next(index))
                    {
                        if (_scan.IsName(index))
                        {
                            outer.Add(Text(index));
                        }
                    }
                }

                continue;
            }

            // An attribute - self.x = ... - binds no local; a keyword argument's name, or a default's, inside a group binds nothing; and
            // the type an annotation of any other target names - T of self.x: T = ... - is the annotation's, no target.
            var next = _scan.Next(at);
            var before = _scan.Previous(at);

            if (next >= _scan.Count || _scan.Is(before, ".") || (_scan.Is(before, ":") && !_headerColons.Contains(before)))
            {
                continue;
            }

            if (_scan.Is(next, ":=") || (depth == 0 && (_scan.Is(next, "=") || (_scan[next].Kind == ScanTokenKind.Punctuation && Augments.Contains(Text(next))))))
            {
                bound.Add(word);
            }
        }

        bound.ExceptWith(outer);
        return bound;
    }

    /// <summary>
    /// Where the value of the statement whose first token is at <paramref name="at"/> begins, where the statement assigns or annotates
    /// target lists before <paramref name="to"/> - each name of them added to <paramref name="bound"/>; the statement's end where it
    /// annotates and gives no value; <paramref name="at"/> where it assigns none.
    /// </summary>
    private int AssignedFrom(int at, int to, HashSet<string> bound)
    {
        var stop = StatementStop(at, to);
        var value = at;

        for (var target = at; target < stop && TargetsAt(target, stop, attributes: false) is { } targets; target = targets.Value)
        {
            foreach (var name in targets.Names)
            {
                bound.Add(Text(name.At));
            }

            value = targets.Value < 0 ? stop : targets.Value;

            if (targets.Value < 0)
            {
                break;
            }
        }

        return value;
    }

    /// <summary>
    /// Whether the token at <paramref name="at"/> begins a statement: a logical line's first, or the first after a <c>;</c> or a header's
    /// colon (<see cref="_headerColons"/>) - never the first after an annotation's colon, which is the annotation's.
    /// </summary>
    private bool StatementHead(int at)
        => _lineStarts[_lineOf[at]] == at || _scan.Is(_scan.Previous(at), ";") || _headerColons.Contains(_scan.Previous(at));

    /// <summary>Where the simple statement the token at <paramref name="at"/> is in ends: at the next <c>;</c> at its own depth or where its logical line does; never past <paramref name="to"/>.</summary>
    private int StatementStop(int at, int to)
    {
        for (var index = _scan.Next(at); index < to && index < _scan.Count; index = _scan.Opens(index) ? _scan.Past(index) : _scan.Next(index))
        {
            if (_scan.Is(index, ";") || _lineOf[index] != _lineOf[at])
            {
                return index;
            }
        }

        return Math.Min(to, _scan.Count);
    }

    /// <summary>
    /// The names a <c>for</c>'s targets or an <c>as</c> bind from the keyword at <paramref name="at"/> - a target in parentheses or
    /// brackets among them, <c>for (a, b) in</c>, <c>as (x, y)</c> - added to <paramref name="bound"/>; answers the index the reading goes
    /// on from.
    /// </summary>
    private int BindTargets(int at, int to, HashSet<string> bound)
    {
        var next = _scan.Next(at);

        if (Is(at, "as"))
        {
            if (_scan.IsName(next))
            {
                // as kept.at, and as kept[0], bind none.
                if (!_scan.Is(_scan.Next(next), ".") && !_scan.Is(_scan.Next(next), "["))
                {
                    bound.Add(Text(next));
                    return next;
                }

                return at;
            }

            if ((_scan.Is(next, "(") || _scan.Is(next, "[")) && _scan.Match(next) is var close and > 0)
            {
                BindNames(_scan.Next(next), close, bound);
                return close;
            }

            return at;
        }

        // for: its targets to the in, at any depth.
        var stop = Math.Min(ScanCalls.TopLevel(_scan, next, to, "in", null), to);

        BindNames(next, stop, bound);
        return stop - 1;
    }

    /// <summary>
    /// The names the targets from <paramref name="from"/> to <paramref name="to"/> bind, at any depth, added to
    /// <paramref name="bound"/>: each written alone, and none an element or a member is given of, as in <c>for kept[0], at in</c>,
    /// nor what says which that is.
    /// </summary>
    private void BindNames(int from, int to, HashSet<string> bound)
    {
        for (var index = from; index < to && index < _scan.Count; index = _scan.Next(index))
        {
            if (!_scan.IsName(index) || Words.Contains(Text(index)))
            {
                continue;
            }

            var past = _scan.Next(index);

            if (!_scan.Is(past, "[") && !_scan.Is(past, ".") && !_scan.Is(past, "("))
            {
                bound.Add(Text(index));
                continue;
            }

            for (; past < to && (_scan.Is(past, "[") || _scan.Is(past, ".") || _scan.Is(past, "(")); past = _scan.Next(index))
            {
                index = _scan.Is(past, ".") ? _scan.Next(past) : Math.Max(_scan.Past(past) - 1, past);
            }
        }
    }

    /// <summary>
    /// The comprehensions of <paramref name="scan"/>: each bracket that opens one - a group a <c>for</c> stands in directly, as only a
    /// comprehension's can - and each such <c>for</c>, by index; found once a text, in one pass with a stack of the groups open.
    /// </summary>
    private Comprehensions ComprehensionsOf(ScannedText scan)
    {
        if (_comprehensions.TryGetValue(scan, out var found))
        {
            return found;
        }

        found = new Comprehensions([], []);
        var open = new Stack<int>();

        for (var at = 0; at < scan.Count; at++)
        {
            if (scan.Opens(at))
            {
                if (scan.Match(at) > at)
                {
                    open.Push(at);
                }

                continue;
            }

            if (open.TryPeek(out var top) && scan.Match(top) == at)
            {
                open.Pop();
                continue;
            }

            if (scan.Is(at, "for") && open.TryPeek(out var holder))
            {
                found.Openers.Add(holder);
                found.Fors.Add(at);
            }
        }

        return _comprehensions[scan] = found;
    }

    /// <summary>The brackets of a text that open a comprehension, and the <c>for</c>s of them, by index.</summary>
    private sealed record Comprehensions(HashSet<int> Openers, HashSet<int> Fors);

    /// <summary>The names the comprehension the bracket at <paramref name="open"/> opens binds: each of its own <c>for</c>s' targets, to its <c>in</c>.</summary>
    private static List<string> ComprehensionTargets(ScannedText scan, int open, int close)
    {
        var names = new List<string>();

        for (var at = scan.Next(open); at < close && at < scan.Count;)
        {
            if (scan.Is(at, "for"))
            {
                var stop = Math.Min(ScanCalls.TopLevel(scan, scan.Next(at), close, "in", null), close);

                for (var index = scan.Next(at); index < stop; index = scan.Next(index))
                {
                    if (scan.IsName(index) && !Words.Contains(scan.Text(index)))
                    {
                        names.Add(scan.Text(index));
                    }
                }

                at = stop;
                continue;
            }

            at = scan.Opens(at) ? Math.Min(scan.Past(at), close) : scan.Next(at);
        }

        return names;
    }

    /// <summary>The names a lambda's <paramref name="parameters"/> bind: each parameter's, starred or not, and none its default reads.</summary>
    private static List<string> LambdaParameters(ScannedText scan, List<(int Start, int End)> parameters)
    {
        var names = new List<string>();

        foreach (var (start, _) in parameters)
        {
            var name = start;

            while (scan.Is(name, "*") || scan.Is(name, "**"))
            {
                name = scan.Next(name);
            }

            if (scan.IsName(name))
            {
                names.Add(scan.Text(name));
            }
        }

        return names;
    }

    /// <summary>
    /// Where the body of the lambda whose colon is at <paramref name="colon"/> ends: at the first comma, <c>;</c>, closing bracket or
    /// comprehension's <c>for</c> at its own depth, or where its logical line does - every group within passed over; never past
    /// <paramref name="to"/>.
    /// </summary>
    private int LambdaEnd(ScannedText scan, int colon, int to)
    {
        var own = ReferenceEquals(scan, _scan);

        for (var at = scan.Next(colon); at < to && at < scan.Count;)
        {
            if (scan.Is(at, ",") || scan.Is(at, ";") || scan.Is(at, ")") || scan.Is(at, "]") || scan.Is(at, "}") || scan.Is(at, "for")
                || (scan.Is(at, "async") && scan.Is(scan.Next(at), "for")) || (own && _lineOf[at] != _lineOf[colon]))
            {
                return at;
            }

            at = scan.Opens(at) ? scan.Past(at) : scan.Next(at);
        }

        return Math.Min(to, scan.Count);
    }

    /// <summary>
    /// Each call the tokens of <paramref name="text"/> from <paramref name="from"/> to <paramref name="to"/> make, from the node of
    /// <paramref name="key"/>: a reference by its name and arity, qualified by its receiver where the code says, a class a call makes
    /// where the code writes a capitalized name, a type an <c>isinstance</c> or a bare name names, each attribute and name the code reads
    /// without calling it, each member of a chain on its way, and what it cannot bind marked dynamic. A string's fields, a lambda's body
    /// and a comprehension are read as runs of their own, the first on top, before the run they stand in goes on - a lambda's and a
    /// comprehension's with the names they bind bound while they are read (<see cref="_inner"/>). A decorator's run is given the name it
    /// calls with the function it decorates (<paramref name="callee"/>, <see cref="Callee"/>), a call of what that name binds.
    /// </summary>
    private void Calls(InterpolatedText text, int from, int to, QualifiedName key, HashSet<string> bound, string? owner, IReadOnlySet<string>? own = null, int callee = -1)
    {
        var runs = new Stack<CodeRun>();
        runs.Push(new CodeRun(text, from, to, key, bound) { Own = own, Callee = callee });

        while (runs.TryPeek(out var run))
        {
            if (!run.Entered)
            {
                run.Entered = true;

                foreach (var name in run.Binds ?? [])
                {
                    _inner[name] = _inner.GetValueOrDefault(name) + 1;
                }
            }

            if (run.At >= run.To || run.At >= run.Text.Scan.Count)
            {
                runs.Pop();

                foreach (var name in run.Binds ?? [])
                {
                    if (--_inner[name] == 0)
                    {
                        _inner.Remove(name);
                    }
                }

                continue;
            }

            _extract.Here = run.Text.Scan[run.At].Start;
            run.At = CallAt(run, owner, runs) + 1;
        }
    }

    /// <summary>One run of code <see cref="Calls"/> reads (<see cref="ScanRun{TKey, TLocals}"/>), and the names it binds of its own - a lambda's parameters, a comprehension's targets - while it is read.</summary>
    private sealed class CodeRun : ScanRun<QualifiedName, HashSet<string>>
    {
        public CodeRun(InterpolatedText text, int from, int to, QualifiedName key, HashSet<string> bound)
            : base(text, from, to, key, bound)
        {
        }

        public CodeRun(Func<InterpolatedText> scanned, QualifiedName key, HashSet<string> bound)
            : base(scanned, key, bound)
        {
        }

        /// <summary>The names it binds of its own while it is read; none where it binds none.</summary>
        public IReadOnlyList<string>? Binds { get; init; }

        /// <summary>
        /// The names the class whose own code it is declares - a class's body outside its declarations, and a string's field or a
        /// call's argument there - read as the class's own; none for any other code, a lambda's and a comprehension's in a class
        /// among it, which see no name of the class, as Python reads them.
        /// </summary>
        public IReadOnlySet<string>? Own { get; init; }

        /// <summary>
        /// Where it is a decorator's code, the index of the name the decorator calls with the function it decorates: a call of what it
        /// binds, of one argument where it is written alone; -1 for any other code.
        /// </summary>
        public int Callee { get; init; } = -1;

        /// <summary>Whether it was reached, and its names bound.</summary>
        public bool Entered { get; set; }
    }

    /// <summary>Reads the token where <paramref name="run"/> stands, as <see cref="Calls"/> reads each, stacking on <paramref name="runs"/> the code it holds that is read as code of its own; answers the index of the last token it read.</summary>
    private int CallAt(CodeRun run, string? owner, Stack<CodeRun> runs)
    {
        var text = run.Text;
        var scan = text.Scan;
        var at = run.At;
        var key = run.Key;
        var bound = run.Locals;
        var token = scan[at];

        if (ReferenceEquals(scan, _scan))
        {
            // A declaration the code holds - a nested function's or class's, with its decorators - is read by its own reading: passed
            // over whole, at once.
            if (_declared.TryGetValue(at, out var past))
            {
                return past - 1;
            }

            // What a statement leaves to the run of the code it stands in - an except's types, an annotation, a class's value - read
            // where the run reaches it, once every name of the file is bound (<see cref="Defer"/>).
            if (_deferred.Remove(token.Start, out var deferred))
            {
                deferred.Read(runs, run);
                return deferred.To - 1;
            }

            // What a declaration keeps to itself: read by its own reading, by no run of the body it stands in.
            if (_kept.Contains(token.Start))
            {
                return at;
            }
        }

        if (token.Kind == ScanTokenKind.Text)
        {
            // The literal's constant parts - an f-string's fields are code, read as code - are its data, but where it is part of a path
            // the code makes, read once for all of them; a line an escape Python refuses stands on is marked.
            _reading = run;
            var joined = _paths.Joins(scan, at, Holder(key), text.Interpolations);

            foreach (var value in scan.LiteralValues(token))
            {
                _extract.Literal(value.Value, value.Line, Holder(key), joined);
                MarkRefusedIn(value, null);
            }

            if (text.Interpolations.TryGetValue(token.Start, out var spans))
            {
                for (var index = spans.Count - 1; index >= 0; index--)
                {
                    var (start, end) = spans[index];
                    runs.Push(new CodeRun(() => PythonLexer.Scan(scan.Source, start, end, text.Lines, text.Closes), key, bound) { Own = run.Own });
                }
            }

            return at;
        }

        // A comprehension - [f(x) for x in xs], a generator a call's parentheses hold - binds its targets of its own: read as a run of
        // its own, its targets bound while it is.
        if (ComprehensionsOf(scan).Openers.Contains(at) && scan.Match(at) is var close and > 0)
        {
            runs.Push(new CodeRun(text, scan.Next(at), close, key, bound) { Binds = ComprehensionTargets(scan, at, close) });
            return close;
        }

        if (token.Kind != ScanTokenKind.Name)
        {
            return at;
        }

        _reading = run;
        _paths.Begins(scan, at, Holder(key), text.Interpolations);

        var word = scan.Text(at);
        var line = token.Line;
        var previous = scan.Previous(at);
        var next = scan.Next(at);
        var before = scan.Is(previous, ".") ? scan.Previous(previous) : -1;
        var reaches = scan.Is(before, ")") || scan.Is(before, "]");

        // A member of a chain is read when the chain's head is, but one a call's or a subscript's result reaches, whose chain it begins.
        if (scan.Is(previous, ".") && !reaches)
        {
            return at;
        }

        var chain = Chain(scan, at);
        var last = chain[^1];
        var after = scan.Next(last);
        var called = scan.Is(after, "(");

        // What the code asks for by a string, and what it finds or makes as it runs (<see cref="Asks"/>) - and the classes built on one,
        // whatever it is reached by.
        if (called && scan.Text(last) == "__subclasses__")
        {
            _extract.Dynamic(line, "declarations found by __subclasses__: the classes built on one", FoundDeclarations);
        }

        // A function's or a frame's globals - f.__globals__, sys._getframe().f_globals - hold the names of its module's top.
        if (chain.Select(index => scan.Text(index)).FirstOrDefault(GlobalsMembers.Contains) is { } globals)
        {
            Unsays(line, $"{globals}, which holds the names of a module's top");
        }

        if (!reaches && (called || scan.Is(after, "[")) && Named([.. chain.Select(index => scan.Text(index))], run) is { } named)
        {
            Asks(run, named, after, line);
        }

        // A module's __all__ changed through a method of its own - __all__.append("x"), .extend, .sort, in an f-string's field as
        // anywhere: no list of literals names what a * import of the module binds. What only reads it, len(__all__), is no change.
        if (word == "__all__" && chain.Count > 1 && called)
        {
            ChangedAll(line);
        }
        // super(...).member: the member is reached through the base (<see cref="Receivers"/>); the arguments are the enclosing code's.
        if (word == "super" && !scan.Is(previous, "."))
        {
            return scan.Is(next, "(") ? scan.CloseOf(next) - 1 : at;
        }

        // mode = ..., and mode, count = ..., of a variable of the module the function's global names: given a value, as the reference made of it says (<see cref="ExtractReference.Gives"/>).
        var given = scan == _scan && _givenGlobal.Contains(at);

        if (given && (Local(word, bound) || key == _module || _extract.Around))
        {
            return at;
        }

        // The name of a keyword argument - f(owner=x) - names no declaration: the value is the code's.
        if (!given && scan.Is(next, "=") && !Words.Contains(word))
        {
            return at;
        }

        // A chain a call's or a subscript's result reaches - f().a.b, x[0].a - each name of it read, the first through a value by no
        // name the file types, and through the base where super(...) reached it; each after it a value.
        if (reaches)
        {
            var reached = scan.Is(before, ")") && scan.Match(before) is var group && group >= 0 && scan.Is(scan.Previous(group), "super")
                ? new ExtractQualifier(CodeQualifierKinds.Base)
                : new ExtractQualifier(CodeQualifierKinds.Value);

            for (var index = 0; index < chain.Count; index++)
            {
                Member(scan, chain[index], key, index == 0 ? reached : new ExtractQualifier(CodeQualifierKinds.Value));
            }

            return last;
        }

        if (Words.Contains(word))
        {
            return word == "lambda" ? Lambda(run, at, runs) : at;
        }

        // A name the language answers to that the file binds nowhere of its own (<see cref="Shadows"/>) names no declaration of the
        // repository's; the types isinstance and issubclass are given are named.
        if (Builtins.Contains(word) && !Shadows(word, bound, key))
        {
            if (scan.Is(next, "("))
            {
                _extract.BuiltIn(new ExtractBuiltInCall($"builtins.{word}", line) { Node = Holder(key) });
            }

            // type(self)(...): the class the method's receiver is, made again (<see cref="Remade"/>); what the call is given, the code's.
            if (word == "type" && scan.Is(next, "(") && scan.Next(next) is var taken && scan.IsName(taken) && scan.Text(taken) == "self"
                && scan.Next(taken) == scan.CloseOf(next) && scan.Is(scan.Next(scan.CloseOf(next)), "(") && Remade(key, owner, line))
            {
                return scan.CloseOf(next);
            }

            return (word == "isinstance" || word == "issubclass") && scan.Is(next, "(") ? InstanceOf(run, at, runs) : at;
        }

        // A name the language keeps to itself - __name__, __doc__: no value the code reads.
        if (word.StartsWith("__", StringComparison.Ordinal))
        {
            return at;
        }

        // The name a decorator calls with the function it decorates (<see cref="Callee"/>): a call of what it binds, of one argument where
        // it is written alone.
        var decorates = run.Callee == last && ReferenceEquals(scan, _scan);
        var calls = called || decorates;

        // cls(...) in a method that takes its class: the class the method's receiver is, made again (<see cref="Remade"/>), never a call
        // through a function value.
        if (chain.Count == 1 && called && word == "cls" && Remade(key, owner, line))
        {
            return at;
        }

        // A name a body binds - a local, a parameter, a lambda's or a comprehension's own - is the body's, nearer than any import or
        // declaration of its name: a call through its value is dynamic, and a read of it is no use of a declaration.
        if (chain.Count == 1 && Local(word, bound))
        {
            if (calls)
            {
                _extract.Dynamic(line, $"a call through the function value {word}", FunctionValue);
            }

            return at;
        }

        // A type parameter of the declaration the code is of, or of one around it - T of def first[T](...) - is the code's own, nearer
        // than any import or declaration of its name, and no type of the repository's (<see cref="TypeParametersOf"/>). What a head runs
        // around its declaration - a decorator, a default - runs outside the declaration's own, as Python evaluates it; a class's bases
        // inside its own (<see cref="_typed"/>).
        var parameter = TypeParametersOf(_extract.Around && !_typed ? _extract.Node(key).Parent ?? key : key).Contains(word);

        if (chain.Count == 1 && parameter)
        {
            return at;
        }

        // A name the class declares, read by the class's own code, is the class's own, nearer than an import of its name (<see cref="CodeRun.Own"/>).
        var mine = run.Own?.Contains(word) == true;
        var through = mine || parameter ? null : BindingOf(word, key);

        // A module's name alone names no declaration.
        if (chain.Count == 1 && through is { Kind: BindingKind.Module })
        {
            return at;
        }

        // importlib.import_module("x"): read by what it names (<see cref="Asks"/>), and no call of the repository's.
        if (chain.Count == 2 && word == "importlib" && scan.Text(last) == "import_module" && called)
        {
            return last;
        }

        // A name an import binds is read as what it reaches, never as itself. What each member of a chain is reached through is found
        // once for the chain, each from the one before it (<see cref="Receivers"/>).
        // The names of a module path an import reaches are no members (<see cref="StepsOf"/>): what the chain passes begins after them.
        var target = chain.Count == 1 && through is { Kind: not BindingKind.Module } ? through.Name : scan.Text(last);
        var passed = chain.Count > 1 && through is not null && !Local(word, bound) ? StepsOf(scan, chain, through).Count : 1;
        var receivers = chain.Count > 1 ? Receivers(scan, chain, owner, bound, through, passed, linked: true) : [];

        // The head of a chain a member is reached through - CONFIG of CONFIG.get(), Cart of Cart.parse() - is read as a name alone is;
        // a local, a type parameter, a receiver - self, cls - and a module's name are none.
        if (chain.Count > 1 && word is not ("self" or "cls") && !parameter && !Local(word, bound) && through is not { Kind: BindingKind.Module })
        {
            ReadAlone(word, through, mine, token, key);
        }

        // Each member the chain passes on its way to its last - items of self.items.append(x) - is read, a use of it, qualified as the
        // chain to it is (<see cref="Receivers"/>): the first as its head says, each after it a value by no name the file types; the
        // first past a module path reached through the module, and each after it through what the names before it stand for there - a
        // type linked to the use of the member before it (<see cref="Linked"/>).
        int? used = null;

        for (var index = passed; index < chain.Count - 1; index++)
        {
            used = Member(scan, chain[index], key, Linked(receivers[index - passed], used));
        }

        var qualifier = chain.Count > 1 ? Linked(receivers[^1], used) : AloneQualifier(through, mine);

        // A decorator's name is called with the function it decorates: of one argument where it is written alone. One an import of a
        // package binds asks whether the repository declares it (<see cref="ExtractReference.Probe"/>) - a framework's, a decorator
        // library's - as a name the repository's own code binds names it.
        // Through a class - Cart.total(cart) - the value a method is of is one of the arguments written, where a class's own method or a
        // static one takes none: how many the call gives is not known by them.
        if (calls)
        {
            var makes = Capital(target) && !_functions.Contains(target);
            var classed = called && (qualifier is { Kind: CodeQualifierKinds.Type } || (qualifier is { Kind: CodeQualifierKinds.Prefix } && through is { Kind: not BindingKind.Module }));
            Reference(key, makes ? CodeEdgeKinds.Instantiates : CodeEdgeKinds.Calls, target, line, makes || classed ? null : called ? ScanCalls.CallArity(scan, after, scan.CloseOf(after), PythonMemberCalls) : 1, qualifier,
                probe: decorates && through is { Bare: true }, at: scan[last].Start);

        }
        else if (chain.Count == 1)
        {
            ReadAlone(word, through, mine, token, key);
        }
        else
        {
            Reference(key, CodeEdgeKinds.Uses, target, line, qualifier: qualifier, at: scan[last].Start);
        }

        return last;
    }

    /// <summary>
    /// Adds a reference the code of the node of <paramref name="key"/> makes, as <see cref="ScanExtract.Reference"/> does, which
    /// answers its place: the module's own code is that of the node its top's code has (<see cref="TopCode"/>).
    /// </summary>
    private int Reference(QualifiedName key, string kind, string name, int line, int? arity = null, ExtractQualifier? qualifier = null, bool probe = false, long? at = null)
        => _extract.Reference(Holder(key) ?? TopCode(), kind, name, line, arity, qualifier, probe, at);

    /// <summary>The node a string or a path of the code of the node of <paramref name="key"/> is held by: none for the module's own code, whose node the extract gives it where there is one (<see cref="ScanExtract.Top"/>).</summary>
    private QualifiedName? Holder(QualifiedName key) => key == _module ? null : key;

    /// <summary>
    /// The key of the node of what the file's top does outside its declarations, over the file's lines, made the first time a
    /// reference needs it: declared in the module's scope, where the code it stands for is looked up, and held by nothing, so the
    /// module's own node stays the scope its names are found in and nothing more.
    /// </summary>
    private QualifiedName TopCode()
    {
        if (_topCode is not null)
        {
            return _topCode;
        }

        var qualified = QualifiedName.Of(_path).Under("(module)");

        _topCode = _extract.Add(new ExtractNode(Id(qualified), CodeNodeKinds.Member, "(module)", qualified, 1, Math.Max(1, _text.Lines.Starts.Count), "(module)")
        {
            SubKind = "module",
            Scope = _extract.Node(_module!).Scope,
        });

        _extract.Top(_topCode);
        return _topCode;
    }

    /// <summary>
    /// Reads what the code of <paramref name="run"/> asks of what <paramref name="name"/> names (<see cref="Named"/>), called or
    /// subscripted by the bracket at <paramref name="open"/> on <paramref name="line"/>. What a string it gives names is what the code
    /// itself would name so: a fixture, which is needed (<see cref="NeedsFixture"/>), a module, an import (<see cref="Asked"/>), the
    /// declaration a mock takes the place of (<see cref="UseNamed"/>) and an attribute, each a use. A name the code computes in its
    /// place, and a call that finds or makes declarations as it runs (<see cref="Finders"/>), is marked dynamic, with the kind that
    /// tells the limit it shows (<see cref="CodeGraphLimit.Signs"/>). Reads the arguments of those calls alone, each group in them
    /// passed over.
    /// </summary>
    private void Asks(CodeRun run, string name, int open, int line)
    {
        var scan = run.Text.Scan;
        var key = run.Key;

        if (!scan.Is(open, "("))
        {
            // sys.modules["shop.cart"]: a module by its name - sys.modules[__name__] is the file's own, whose attributes are its
            // names.
            if (name == "sys.modules" && scan.Match(open) is var close && close > open)
            {
                if (IsOwnName(scan, (scan.Next(open), close)))
                {
                    Unsays(line, "its own module reached through sys.modules, whose attributes are its names");
                }
                else if (!Asked(Constant(scan, (scan.Next(open), close)), beside: false, line))
                {
                    _extract.Dynamic(line, ComputedModule, DynamicImport);
                }
            }

            return;
        }

        if (TopWriters.TryGetValue(name, out var writes))
        {
            Unsays(line, writes);
        }

        if (NamesHere.TryGetValue(name, out var here) && scan.Next(open) == scan.CloseOf(open))
        {
            Unsays(line, here);
        }

        if (Finders.TryGetValue(name, out var found))
        {
            _extract.Dynamic(line, found.Why, found.Kind);
            return;
        }

        var targets = TargetCalls.TryGetValue(name, out var finds);
        var attributes = AttributeCalls.TryGetValue(name, out var position);

        if (!targets && !attributes && !FixtureCalls.Contains(name) && !ModuleCalls.Contains(name) && name != "builtins.type")
        {
            return;
        }

        var arguments = ScanCalls.Split(scan, scan.Next(open), scan.CloseOf(open), null).Select(argument => Given(scan, argument)).ToList();
        var first = arguments.Count > 0 ? Constant(scan, arguments[0]) : null;

        if (name == "builtins.type")
        {
            // type("Cart", (Base,), {}) makes a class; type(cart) is what cart's is.
            if (arguments.Count > 1)
            {
                _extract.Dynamic(line, "a class made by type", FoundDeclarations);
            }
        }
        else if (FixtureCalls.Contains(name))
        {
            foreach (var argument in arguments)
            {
                if (Constant(scan, argument) is { } fixture && IsIdentifier(fixture))
                {
                    _shared.Add(fixture);
                    NeedsFixture(key, fixture, line);
                }
                else
                {
                    _extract.Dynamic(line, "a fixture the code asks for by a computed name", FoundDeclarations);
                }
            }
        }
        else if (ModuleCalls.Contains(name))
        {
            // Its own module, by its name, whose attributes are its names.
            if (arguments.Exists(argument => IsOwnName(scan, argument)))
            {
                Unsays(line, "its own module imported by its name, whose attributes are its names");
            }

            if (!Asked(first, arguments.Exists(argument => IsOwnName(scan, argument)), line))
            {
                _extract.Dynamic(line, ComputedModule, DynamicImport);
            }
            else if (name == RunModule)
            {
                Asked($"{first}.__main__", beside: false, line);
            }
        }
        else if (targets && first is not null)
        {
            UseNamed(first, line, key);
        }
        else if (finds)
        {
            _extract.Dynamic(line, ComputedModule, DynamicImport);
        }
        else if (attributes)
        {
            var written = name == AttributeGetter ? arguments : arguments.Skip(position).Take(1).ToList();
            var strings = written.Select(argument => Constant(scan, argument)).OfType<string>().ToList();

            // What the attribute is of, where the code says it as it would itself: a module or a class an import binds -
            // patch.object(shop.cart, "TAX") - its member of that name, as shop.cart.TAX names it; else a value whose type the
            // file does not say, of which it may name any member of the name, a doubt.
            var of = position == 1 && arguments.Count > 1 && DottedNames(scan, arguments[0]) is { } chain && Named(chain, run) is { } dotted
                && !dotted.StartsWith("builtins.", StringComparison.Ordinal) ? dotted : null;

            // A name the language keeps to itself - __name__, __class__ - is no declaration's (<see cref="Member"/>).
            foreach (var attribute in strings.SelectMany(chained => chained.Split('.')).Where(attribute => IsIdentifier(attribute) && !attribute.StartsWith("__", StringComparison.Ordinal)))
            {
                if (of is not null)
                {
                    UseNamed($"{of}.{attribute}", line, key);
                }
                else
                {
                    Reference(key, CodeEdgeKinds.Uses, attribute, line, qualifier: new ExtractQualifier(CodeQualifierKinds.Value));
                }
            }

            if ((strings.Count == 0 || strings.Count < written.Count) && ComputedAttributes.TryGetValue(name, out var reads))
            {
                _extract.Dynamic(line, $"an attribute reached by {Simple(name)}: a name the code computes", ComputedAttribute);
            }
        }
    }

    /// <summary>What <paramref name="argument"/> of a call in <paramref name="scan"/> gives: its value, past the keyword it is given by where one is written.</summary>
    private static (int From, int To) Given(ScannedText scan, (int Start, int End) argument)
        => scan.IsName(argument.Start) && scan.Is(scan.Next(argument.Start), "=") ? (scan.Next(scan.Next(argument.Start)), argument.End) : argument;

    /// <summary>Whether <paramref name="argument"/> of <paramref name="scan"/> is <c>__name__</c> or <c>__package__</c> alone: the name of the file's own module, or of its package.</summary>
    private static bool IsOwnName(ScannedText scan, (int From, int To) argument)
        => scan.IsName(argument.From) && scan.Next(argument.From) >= argument.To && scan.Text(argument.From) is "__name__" or "__package__";

    /// <summary>
    /// Makes, from the node of <paramref name="key"/>, an instantiates of the class the receiver of the method it is is -
    /// <c>cls(...)</c> in a class method, <c>type(self)(...)</c> in any - where the code is the body of a method of the class
    /// <paramref name="owner"/> names that takes its receiver: a reference to that class's own node, by its id
    /// (<see cref="CodeQualifierKinds.Own"/>), as <c>self.f()</c> calls a member of the class through <c>this</c>. A <c>this</c>
    /// qualifier reaches the members of the type and of its bases, never the type itself, so the class is named by its node. Whether
    /// it made one.
    /// </summary>
    private bool Remade(QualifiedName key, string? owner, int line)
    {
        if (owner is null || _extract.Around || !_methods.TryGetValue(key, out var info))
        {
            return false;
        }

        Reference(key, CodeEdgeKinds.Instantiates, Simple(info.Qualified.Whole()), line, qualifier: new ExtractQualifier(CodeQualifierKinds.Own, info.Key));
        return true;
    }

    /// <summary>
    /// The name <paramref name="word"/> the code reads alone at <paramref name="token"/>, without calling it, from the node of <paramref name="key"/>: a reference
    /// where it is written as a class's and the file declares it as a type, nothing binding it of another module's - it names a type of
    /// this one - and a use otherwise, which reaches a type as well as a function, a constant or a member: a name an import binds is
    /// read as what it reaches (<paramref name="through"/>), whatever it is, <c>CONFIG</c> and <c>MAX_RETRIES</c> as much as a class,
    /// qualified as <see cref="AloneQualifier"/> says.
    /// </summary>
    private int ReadAlone(string word, Binding? through, bool mine, ScanToken token, QualifiedName key)
    {
        var target = through is { Kind: not BindingKind.Module } ? through.Name : word;
        var type = through is null && Capital(target) && _classes.Contains(target);
        return Reference(key, type ? CodeEdgeKinds.References : CodeEdgeKinds.Uses, target, token.Line, qualifier: AloneQualifier(through, mine), at: token.Start);
    }

    /// <summary>
    /// What a name written alone is qualified by: the class's own where the class's own code reads a name it declares
    /// (<paramref name="mine"/>), as a class's body sees its own names and none of its bases'; where an import binds it
    /// (<paramref name="through"/>), the prefix of the import that shows it, where one has a prefix (<see cref="Itself"/>); none
    /// otherwise, looked for in the scopes it is written in.
    /// </summary>
    private static ExtractQualifier? AloneQualifier(Binding? through, bool mine)
        => mine ? new ExtractQualifier(CodeQualifierKinds.This) : through is not null ? Itself(through) : null;

    /// <summary>
    /// Whether the code binds <paramref name="name"/>, a name the language answers to, of its own, so the name is the code's and no
    /// builtin: a local of the body - <paramref name="bound"/>'s - a lambda's or a comprehension's own, a name the module's top binds,
    /// a function or a class the file declares outside every class, a name an import binds for the code of the node of
    /// <paramref name="key"/> (<see cref="BindingOf"/>).
    /// </summary>
    private bool Shadows(string name, HashSet<string>? bound, QualifiedName key)
        => Local(name, bound) || _bound.Contains(name) || _free.Contains(name) || BindingOf(name, key) is not null;

    /// <summary>
    /// Whether <paramref name="name"/> is a local of the code under way: one its body binds - <paramref name="bound"/>'s, a parameter
    /// among them - one a lambda or a comprehension it is inside binds (<see cref="_inner"/>), or one a function around it binds
    /// (<see cref="_closure"/>), as Python looks a name up through the functions around a body before the module.
    /// </summary>
    private bool Local(string name, HashSet<string>? bound)
        => bound?.Contains(name) == true || _inner.ContainsKey(name) || _closure.ContainsKey(name);

    /// <summary>
    /// The lambda at <paramref name="at"/> of <paramref name="run"/>'s code: its body a run of its own, its parameters bound while it
    /// is read, and each parameter's default a run of the code around it, read before the body as Python evaluates it - each on top,
    /// in the order the text writes them. Answers the index of the last token of its body, where the code around it goes on.
    /// </summary>
    private int Lambda(CodeRun run, int at, Stack<CodeRun> runs)
    {
        var scan = run.Text.Scan;
        var colon = ScanCalls.TopLevel(scan, scan.Next(at), run.To, ":", null);

        if (colon >= run.To || colon >= scan.Count)
        {
            return at;
        }

        var end = LambdaEnd(scan, colon, run.To);
        var parameters = ScanCalls.Split(scan, scan.Next(at), colon, null);
        runs.Push(new CodeRun(run.Text, scan.Next(colon), end, run.Key, run.Locals) { Binds = LambdaParameters(scan, parameters) });

        for (var index = parameters.Count - 1; index >= 0; index--)
        {
            var (start, stop) = parameters[index];

            if (ScanCalls.TopLevel(scan, start, stop, "=", null) is var equal && equal < stop)
            {
                runs.Push(new CodeRun(run.Text, scan.Next(equal), stop, run.Key, run.Locals) { Own = run.Own });
            }
        }

        return end - 1;
    }

    /// <summary>
    /// The <c>isinstance</c> or <c>issubclass</c> at <paramref name="at"/> of <paramref name="run"/>'s code: the value it tests a run of
    /// code of its own, read on top; what it tests against the types it names (<see cref="TypeNames"/>) where it is written as types -
    /// names, dotted or not, a tuple or a union of them - and code like any other where it is not, a call that answers the types among
    /// it. Answers the index of its closing parenthesis; where it is given one argument alone, of its name, the code around reading it.
    /// </summary>
    private int InstanceOf(CodeRun run, int at, Stack<CodeRun> runs)
    {
        var scan = run.Text.Scan;
        var open = scan.Next(at);
        var close = scan.CloseOf(open);
        var comma = ScanCalls.TopLevel(scan, scan.Next(open), close, ",", null);

        if (comma >= close)
        {
            return at;
        }

        var types = scan.Next(comma);

        if (IsTypeList(scan, types, close))
        {
            TypeNames(scan, types, close, run.Key, null);
        }
        else
        {
            runs.Push(new CodeRun(run.Text, types, close, run.Key, run.Locals) { Own = run.Own });
        }

        runs.Push(new CodeRun(run.Text, scan.Next(open), comma, run.Key, run.Locals) { Own = run.Own });
        return close;
    }

    /// <summary>
    /// Whether the tokens of <paramref name="scan"/> from <paramref name="from"/> to <paramref name="to"/> are written as types alone:
    /// names that are no word of the language, dots, commas, parentheses and <c>|</c> - <c>Cart</c>, <c>models.Cart</c>,
    /// <c>(A, B)</c>, <c>A | B</c> - and nothing else, no call, subscript or literal, and at least one name.
    /// </summary>
    private static bool IsTypeList(ScannedText scan, int from, int to)
    {
        var named = false;

        for (var at = from; at < to && at < scan.Count; at = scan.Next(at))
        {
            if (scan.IsName(at) && !Words.Contains(scan.Text(at)))
            {
                named = true;

                if (scan.Is(scan.Next(at), "("))
                {
                    return false;
                }

                continue;
            }

            if (!(scan.Is(at, ".") || scan.Is(at, ",") || scan.Is(at, "(") || scan.Is(at, ")") || scan.Is(at, "|")))
            {
                return false;
            }
        }

        return named;
    }

    /// <summary>
    /// The names of <paramref name="argument"/> of <paramref name="scan"/> where it is names joined by dots and nothing else -
    /// <c>shop.cart.Cart</c> - its head first; <see langword="null"/> where it is anything else.
    /// </summary>
    private static List<string>? DottedNames(ScannedText scan, (int From, int To) argument)
    {
        if (!scan.IsName(argument.From))
        {
            return null;
        }

        var chain = Chain(scan, argument.From);
        return scan.Next(chain[^1]) >= argument.To ? [.. chain.Select(index => scan.Text(index))] : null;
    }

    /// <summary>
    /// The names joined by dots that begin at <paramref name="at"/> in <paramref name="scan"/>, each the token after a dot: the chain a member
    /// is reached through, its head first and the member last.
    /// </summary>
    private static List<int> Chain(ScannedText scan, int at)
    {
        var names = new List<int> { at };

        while (scan.Is(scan.Next(names[^1]), ".") && scan.IsName(scan.Next(scan.Next(names[^1]))))
        {
            names.Add(scan.Next(scan.Next(names[^1])));
        }

        return names;
    }

    /// <summary>
    /// What each member reached through the chain <paramref name="chain"/> of <paramref name="scan"/> from the one at
    /// <paramref name="first"/> to its last is qualified by, in order - each found from the one before it, so a chain of any length is
    /// read once. Where the head <paramref name="through"/> - a name an import binds, and no local of the body - is, one
    /// rule for every name an import binds, a call's, a use's, an annotation's and a base's: the prefix of the import of the module the
    /// longest run of the names before the member reaches - <c>import a.b.c</c>, then <c>a.b.c.f()</c> - where that run is all of them;
    /// else the type or scope that module's names past that run stand for, written with them - <c>a.Cart.parse()</c>, or
    /// <c>shape.Shape</c> of <c>from pkg import shape</c> - or, where <paramref name="linked"/>, the caller making a use of every member
    /// from <paramref name="first"/> in order, left to it (<see cref="TypeStep"/>): it links the type to the use of the member before, whose
    /// qualifier writes the names before that one (<see cref="Linked"/>), so a chain of any length writes each of its names once and never
    /// the names before each again. A step of a dotted import the code reaches through, <c>a.b</c> of
    /// <c>import a.b.c</c>, is made an import of its own the first time it is reached, so what the extract holds of a dotted import grows
    /// with the chains the code writes and never with the square of the import's names. Else the first member is qualified by its head
    /// - <c>self</c> and <c>cls</c> in a class the type's own, <c>super()</c> its base's, a local of the body - <paramref name="bound"/>'s,
    /// a lambda's, a comprehension's or a closure's - a value by no name the file types, nearer than any import or class of its name, a
    /// class the file declares named as a type, and any other a value by no name the file types - and each after it is reached through
    /// the member before it, a value by no name the file types.
    /// </summary>
    private ExtractQualifier[] Receivers(ScannedText scan, List<int> chain, string? owner, HashSet<string>? bound, Binding? through, int first = 1, bool linked = false)
    {
        var qualifiers = new ExtractQualifier[chain.Count - first];
        var head = scan.Text(chain[0]);
        Work += chain.Count;
        var local = bound is not null && Local(head, bound);

        if (through is not null && !local)
        {
            var steps = StepsOf(scan, chain, through);
            string? named = null;

            for (var member = first; member < chain.Count; member++)
            {
                if (member <= steps.Count)
                {
                    qualifiers[member - first] = new ExtractQualifier(CodeQualifierKinds.Prefix, QualifiedName.Of(Reached(steps[member - 1], through)));
                    continue;
                }

                if (linked)
                {
                    qualifiers[member - first] = TypeStep;
                    continue;
                }

                // The module's names the run of steps does not reach, to the member: written once, each member's the one before it with its name.
                named = named is null
                    ? string.Join('.', [Reached(steps[^1], through), .. chain.Skip(steps.Count).Take(member - steps.Count).Select(index => scan.Text(index))])
                    : $"{named}.{scan.Text(chain[member - 1])}";
                qualifiers[member - first] = new ExtractQualifier(CodeQualifierKinds.Type, QualifiedName.Of(named));
            }

            return qualifiers;
        }

        // self.lines.append(): what a member past the first is reached through is the member before it, a value by no name the file
        // types; the type's own and a base's are reached by one name alone.
        for (var member = first; member < chain.Count; member++)
        {
            qualifiers[member - first] = member > 1 ? new ExtractQualifier(CodeQualifierKinds.Value)
                : (head == "self" || head == "cls") && owner is not null ? new ExtractQualifier(CodeQualifierKinds.This)
                : head == "super" ? new ExtractQualifier(CodeQualifierKinds.Base)
                : !local && _classes.Contains(head) ? new ExtractQualifier(CodeQualifierKinds.Type, QualifiedName.Of(head))
                : new ExtractQualifier(CodeQualifierKinds.Value);
        }

        return qualifiers;
    }

    /// <summary>
    /// What <see cref="Receivers"/> leaves to a caller that makes a use of every member of a chain in order: the type the names before a
    /// member stand for past an import's module, which the caller links to the use of the member before (<see cref="Linked"/>). Never a
    /// qualifier of a reference itself.
    /// </summary>
    private static readonly ExtractQualifier TypeStep = new(CodeQualifierKinds.Type);

    /// <summary>
    /// <paramref name="qualifier"/>, of a member of a chain: where it is the type step <see cref="Receivers"/> leaves to its caller
    /// (<see cref="TypeStep"/>), the type the use of the member before - at <paramref name="before"/>, which every member a type step
    /// follows is made (<see cref="Member"/>) - names, linked to it, whose qualifier writes the names before that member in turn
    /// (<see cref="ExtractQualifier.Link"/>). Any other as it is.
    /// </summary>
    private static ExtractQualifier Linked(ExtractQualifier qualifier, int? before)
        => !ReferenceEquals(qualifier, TypeStep) ? qualifier : new ExtractQualifier(CodeQualifierKinds.Type) { Link = before!.Value };

    /// <summary>
    /// The member named at <paramref name="at"/> of <paramref name="scan"/>, at the end of a chain a value reaches - <c>x.f()</c>, <c>x.f</c> -
    /// read or called by its name with how many arguments it is given, qualified by <paramref name="qualifier"/>; a name the language keeps to itself none, or a probe. Answers the
    /// place of the reference made, <see langword="null"/> where none is.
    /// </summary>
    private int? Member(ScannedText scan, int at, QualifiedName key, ExtractQualifier qualifier)
    {
        var (name, next, line, start) = (scan.Text(at), scan.Next(at), scan[at].Line, scan[at].Start);

        // A name the language keeps to itself - __init__, __name__ - reached through a value the file does not type: none; through
        // super(), the base's own, a call of it the one way a constructor reaches its base's; through an import or a type - a module's
        // __version__, a class's __init__ - what that module or type declares so, a probe (<see cref="ExtractReference.Probe"/>): where it
        // declares none, which the language's own is, no doubt is counted, and the chain past it is read on through it.
        var own = name.StartsWith("__", StringComparison.Ordinal);

        if (own && qualifier.Kind is not (CodeQualifierKinds.Base or CodeQualifierKinds.Prefix or CodeQualifierKinds.Type))
        {
            return null;
        }

        var probe = own && qualifier.Kind is CodeQualifierKinds.Prefix or CodeQualifierKinds.Type;
        var makes = scan.Is(next, "(") && Capital(name);
        var place = !scan.Is(next, "(") ? Reference(key, CodeEdgeKinds.Uses, name, line, qualifier: qualifier, probe: probe, at: start)
            : Reference(key, makes ? CodeEdgeKinds.Instantiates : CodeEdgeKinds.Calls, name, line, makes ? null : ScanCalls.CallArity(scan, next, scan.CloseOf(next), PythonMemberCalls), qualifier, probe, start);

        return place >= 0 ? place : null;
    }

    /// <summary>
    /// A reference of <paramref name="kind"/> from the node of <paramref name="key"/> to the member the chain <paramref name="chain"/> of
    /// <paramref name="scan"/> ends in, read as the code reaches it - through what the import its head is binds, in any text the file's
    /// code is - on <paramref name="line"/> where it is given, else the chain's own. The text begins at <paramref name="origin"/> of the
    /// file's: 0 for the file's own; null where a place of it is none of the file's, as where a string's escapes part the two.
    /// </summary>
    private void Mention(ScannedText scan, List<int> chain, QualifiedName key, string kind, int? line = null, long? origin = 0)
    {
        var target = scan.Text(chain[^1]);
        var through = BindingOf(scan.Text(chain[0]), key);

        // A module's name alone names no declaration, as a call's reading says (<see cref="CallAt"/>).
        if (chain.Count == 1 && through is { Kind: BindingKind.Module })
        {
            return;
        }

        var written = chain.Count == 1 && through is not null ? through.Name : target;
        var qualifier = chain.Count > 1 ? Receivers(scan, chain, null, null, through, chain.Count - 1)[0] : through is not null ? Itself(through) : null;

        // What a function imports for its own code no record of a module's names holds, so its place is said to nobody who would look there.
        var told = through is null || Equals(through, BindingOf(scan.Text(chain[0]), _module!)) ? origin : null;
        Reference(key, kind, written, line ?? scan[chain[^1]].Line, qualifier: qualifier, at: told + scan[chain[^1]].Start);
    }

    /// <summary>
    /// Each type the tokens of <paramref name="scan"/> from <paramref name="from"/> to <paramref name="to"/> name, read as a type
    /// expression for the node of <paramref name="key"/> - an annotation, a return annotation, an <c>except</c>'s types, an
    /// <c>isinstance</c>'s, a class pattern's class, a base's subscript, a type alias's value, a type parameter's bound - the one reading
    /// of a type the code names: each chain not reached through a dot whose last name is written as a class's - <c>Cart</c>,
    /// <c>models.Cart</c> - or one name the file declares as a type or an import binds, a reference to what it names, through the
    /// import its head is (<see cref="Mention"/>); a string in it the type expression it holds - <c>"Cart"</c>, <c>"models.Cart"</c> -
    /// read the same way, with the file's imports, on the string's line; the language's words and builtins, and the names
    /// <paramref name="skip"/> holds - a declaration's own type parameters - naming nothing. The values a type expression holds are no
    /// types: <c>Literal</c>'s arguments and <c>Annotated</c>'s metadata are read as code where the file's own text writes them
    /// (<see cref="Calls"/>) - so a literal there is one of the node's - and a string's text keeps its literals. Read on a stack of the
    /// texts its strings open, never a call into itself; the code a value is read as holds no type expression of its own but an
    /// <c>isinstance</c>'s, whose types are names alone.
    /// </summary>
    private void TypeNames(ScannedText scan, int from, int to, QualifiedName key, HashSet<string>? skip)
    {
        var texts = new Stack<(ScannedText Scan, int From, int To, int? Line, long? Origin)>();
        texts.Push((scan, from, to, null, 0));

        while (texts.TryPop(out var piece))
        {
            var (text, start, end, line, origin) = piece;

            for (var at = start; at < end && at < text.Count;)
            {
                if (text[at].Kind == ScanTokenKind.Text)
                {
                    // Where a string's value is its very text, a place of the one is a place of the other.
                    var starts = (text.StringParts(text[at]) ?? []).Select(part => text.Source.Slice(part.Start, Math.Min(part.Start + part.Value.Length, text.Source.Length)) == part.Value ? origin + part.Start : null).ToList();

                    foreach (var (part, value) in text.LiteralValues(text[at]).Index())
                    {
                        var inner = PythonLexer.Scan(value.Value).Scan;
                        texts.Push((inner, 0, inner.Count, line is { } outer ? outer + value.Line - 1 : value.Line, part < starts.Count ? starts[part] : null));
                        MarkRefusedIn(value, line);
                    }

                    at = text.Next(at);
                    continue;
                }

                if (!text.IsName(at) || text.Is(text.Previous(at), "."))
                {
                    at = text.Next(at);
                    continue;
                }

                var chain = Chain(text, at);

                while (chain.Count > 1 && chain[^1] >= end)
                {
                    chain.RemoveAt(chain.Count - 1);
                }

                var head = text.Text(at);
                var named = text.Text(chain[^1]);
                var after = text.Next(chain[^1]);

                if (!Words.Contains(head) && !(chain.Count == 1 && (skip?.Contains(head) == true || TypeParametersOf(key).Contains(head) || (Builtins.Contains(head) && !Shadows(head, null, key))))
                    && (Capital(named) || (chain.Count == 1 && (_classes.Contains(head) || BindingOf(head, key) is { Kind: not BindingKind.Module }))))
                {
                    Mention(text, chain, key, CodeEdgeKinds.References, line, origin);
                }

                // Literal["paid"], Annotated[int, Field(gt=0)]: the values it holds, past the type Annotated is given first.
                if ((named == "Literal" || named == "Annotated") && text.Is(after, "[") && text.Match(after) is var close && close > after && close < end)
                {
                    var values = text.Next(after);

                    if (named == "Annotated")
                    {
                        var comma = ScanCalls.TopLevel(text, values, close, ",", null);
                        texts.Push((text, values, comma, line, origin));
                        values = comma < close ? text.Next(comma) : close;
                    }

                    Values(text, values, close, key, line);
                    at = text.Next(close);
                    continue;
                }

                at = after;
            }
        }
    }

    /// <summary>
    /// The values a type expression holds from <paramref name="from"/> to <paramref name="to"/> of <paramref name="scan"/>, for the node
    /// of <paramref name="key"/>: code where the file's own text writes them, read as code is (<see cref="Calls"/>); in a string's text,
    /// each string literal's value one of the node's literals, on <paramref name="line"/>.
    /// </summary>
    private void Values(ScannedText scan, int from, int to, QualifiedName key, int? line)
    {
        if (from >= to)
        {
            return;
        }

        if (ReferenceEquals(scan, _scan))
        {
            Calls(_text, from, to, key, Bind(from, to), null);
            return;
        }

        for (var at = from; at < to && at < scan.Count; at = scan.Next(at))
        {
            if (scan[at].Kind == ScanTokenKind.Text)
            {
                foreach (var value in scan.LiteralValues(scan[at]))
                {
                    _extract.Literal(value.Value, line ?? value.Line, Holder(key));
                    MarkRefusedIn(value, line);
                }
            }
        }
    }

    /// <summary>Whether <paramref name="name"/> is written as a class's: its first letter a capital, and more than one character long.</summary>
    private static bool Capital(string name) => name.Length > 1 && char.IsAsciiLetter(name[0]) && char.IsUpper(name[0]);

    /// <summary>
    /// What a docstring says of the declaration whose suite it opens: the first sentence of the string literal that is the suite's
    /// whole first statement, as Python reads its escapes - a module's, a class's, a function's; <see langword="null"/> where the suite
    /// opens with none.
    /// </summary>
    private string? Docstring(List<(int From, int To)> suite)
        => suite.Count > 0 && suite[0].To - suite[0].From == 1 && _scan[suite[0].From].Kind == ScanTokenKind.Text && _scan.Value(suite[0].From) is { Length: > 0 } text
            ? ExtractText.Summary(ExtractText.Flat(text))
            : null;

    // ---- Parameters ----

    /// <summary>
    /// A function's parameters as its signature writes them: how many arguments it takes positionally - those required the least, those with a
    /// default more, <c>*args</c> no most - their names, where each annotation and each default stands, and those a call must give.
    /// </summary>
    private sealed record ParameterList(int Least, int? Most, IReadOnlyList<string> Names, IReadOnlyList<(int From, int To)> Annotations, IReadOnlyList<(int From, int To)> Defaults, IReadOnlyList<(string Name, int Line)> Required);

    /// <summary>Reads the parameters between <paramref name="open"/> and <paramref name="close"/>, each split from the next at the commas of their own depth.</summary>
    private ParameterList Parameters(int open, int close)
    {
        var names = new List<string>();
        var annotations = new List<(int From, int To)>();
        var defaults = new List<(int From, int To)>();
        var required = new List<(string Name, int Line)>();
        var positional = 0;
        var defaulted = 0;
        var starred = false;
        var keywordOnly = false;

        foreach (var (start, end) in ScanCalls.Split(_scan, open + 1, close, null))
        {
            var at = start;

            // / ends the positional-only parameters; * alone opens the keyword-only ones.
            if (_scan.Is(at, "/") || (_scan.Is(at, "*") && _scan.Next(at) >= end))
            {
                keywordOnly |= _scan.Is(at, "*");
                continue;
            }

            var stars = _scan.Is(at, "*") || _scan.Is(at, "**");

            if (stars)
            {
                at = _scan.Next(at);
            }

            if (!_scan.IsName(at))
            {
                continue;
            }

            names.Add(Text(at));
            var next = _scan.Next(at);
            var equals = ScanCalls.TopLevel(_scan, next, end, "=", null);
            var given = equals < end;

            if (_scan.Is(next, ":"))
            {
                annotations.Add((_scan.Next(next), given ? equals : end));
            }

            if (given)
            {
                defaults.Add((_scan.Next(equals), end));
            }

            if (stars)
            {
                starred = true;
                continue;
            }

            if (!keywordOnly)
            {
                positional++;
                defaulted += given ? 1 : 0;
            }

            if (!given)
            {
                required.Add((Text(at), _scan[at].Line));
            }
        }

        return new ParameterList(positional - defaulted, starred ? null : positional, names, annotations, defaults, required);
    }

    // ---- Names ----

    /// <summary>The module's name as the model holds it: the file's path in dots, a package's <c>__init__.py</c> its directory's, a stub's and a <c>.pyw</c>'s its module's alike.</summary>
    private string Module()
    {
        var slash = _path.LastIndexOf('/');
        var directory = slash >= 0 ? _path[..slash] : string.Empty;
        var name = CodeGraphIds.FileName(_path);

        if (_package)
        {
            return directory.Length > 0 ? directory.Replace('/', '.') : "__init__";
        }

        var stem = name.LastIndexOf('.') is var dot && dot > 0 ? name[..dot] : name;

        return (directory.Length > 0 ? directory + "/" + stem : stem).Replace('/', '.');
    }

    private static string Simple(string dotted) => dotted[(dotted.LastIndexOf('.') + 1)..];

    private QualifiedName Id(QualifiedName qualified) => qualified.Prepend(_prefix);
}
