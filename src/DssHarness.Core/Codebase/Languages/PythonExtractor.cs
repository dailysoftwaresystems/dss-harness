using DssHarness.Core.Codebase.Pytest;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Python, through the structural scanner C, C++ and Dart are read by, with Python's lexical rules and declarations: its
/// module a namespace named by its dotted path; every class, function, method, constructor and assigned name with its lines,
/// signature and summary; its imports, a bare one bound to files by the package layout and its roots, each name bound for
/// the code of the declaration it is imported in; base lists; each call with what its receiver is where the file says; each
/// type an annotation names; each path its code makes, and each module, declaration, attribute and fixture a call names by a
/// string; the tests runners collect, with what each lists one by, and their fixtures; and what runs with what holds it, or is
/// found by code that does not name it.
/// </summary>
public sealed class PythonExtractor : ICodeGraphExtractor, IPythonModuleTops
{
    /// <inheritdoc/>
    public string Language => "python";

    /// <inheritdoc/>
    public int Version => Reading;

    /// <inheritdoc/>
    public bool BodiesRun => true;

    /// <inheritdoc/>
    public bool GivingMeets(ExtractNode variable) => true;

    /// <summary>What it reads a file as, told from every other reading of one text (<see cref="Version"/>).</summary>
    internal const int Reading = 12;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".py", ".pyi", ".pyw");

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public bool RunsUnnamed(ExtractNode node) => PythonReading.RunsUnnamed(node);

    /// <inheritdoc/>
    public IEnumerable<CodeOutsideNaming> OutsideNamesOf(FileExtract extract, ILookup<int, string> imported)
    {
        ArgumentNullException.ThrowIfNull(extract);
        var imports = new PythonOutsideImports(extract.Imports, imported);

        foreach (var reference in extract.References.Where(reference => !reference.Probe))
        {
            if (imports.NameOf(reference) is { } name)
            {
                yield return new(name, reference.From, reference.Kind, reference.Line);
            }
        }

        foreach (var call in extract.BuiltInCalls ?? [])
        {
            yield return new(call.Name, call.Node, CodeEdgeKinds.Calls, call.Line);
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["pyproject"];

    /// <inheritdoc/>
    public IReadOnlyList<string> Takes { get; } = [PytestNaming.Kind];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Python (.py, .pyi and .pyw), through the structural scanner C, C++ and Dart are read by: the module a namespace named by its path in dots, an __init__.py its directory's package, every name it declares reachable by an importer, and its own imported names with them, as a package re-exports what it imports, and what its top does outside its declarations the code of one node, (module), where that names anything; every class, function, method, constructor and assigned name - a module-level or class-level name in capitals a constant, any other a field, each name of a target list (a, *b = ...) one of its own, an attribute a method first assigns through self or cls a field of its class - and each type alias (type X = ...) a type, with its signature, summary and body, nested classes and functions kept inside the node that holds them, a type parameter (def f[T], class C[T: Base]) its declaration's own and the code's of every declaration it holds, naming no type; a function's body a scope of its own, whose names are looked up in it, then in the functions around it and the module, never in a class around it, as Python looks them up - the names the imports of the functions around it bind among them, as a closure's - and what a function's or a class's head runs - its decorators, bases, annotations and defaults - looked up where it is defined; what a declaration's statements run - an except's types, an annotation, a case's class pattern, a class's values - read once every name of the file is bound, so a name imported or declared below a function is the file's there; async for, async with and match with its case clauses read as the compound statements they are, match, case and type soft keywords a name may be; imports - import a.b.c binding a, the package a, and reaching the module a.b.c by the dotted names to it, a step between them a module of its own where the code reaches it; a bare module looked for by the package layout, from the directory above the file's package and then each directory above it to the tree's root, as a package's __init__.py or the module's .py - a file in a directory that is no package taking its own directory's module and the one above it as candidates, since it is a script's and a namespace package's alike, and what is found through either - a function, a class, a member of the class - a candidate of each, though one alone declares it - and then under each root of the layout, the directory an outermost package stands in, src/ among them, and each a pyproject.toml or a setup.cfg declares; from a.b import c, d as e showing each name and binding it - c a module of its own where one stands so and else the name a.b binds, so c.f() reaches f in either; a relative one a path beside the file; from m import * the names m publishes - its __all__'s where it is a list or a tuple of string literals the code leaves alone, else the names not written with a leading underscore, what its own * imports take among them; an import at the module's top - in its conditional blocks too - binding names of the module, its importers's too, and one in a function binding for its own code and the functions it holds, one in a class for the class's own code alone; base lists, the first base inherits and the others mixesIn, the types a base's subscript names references, and a method that has the name of one its bases declare an overrides edge; each call with what its receiver is where the file says - self and cls the type's own, super() its base's, a name an import binds what the import reaches - a module path however long, a module's or a class's member - the head and each member of a chain on its way a use, one the language keeps to itself reached through an import or a class (a module's __version__, a class's __init__) asked of what the module or the class declares, and a call of a capitalized name an instantiates of the class it names, as a method's cls(...) and type(self)(...) are of the class the method is of; each type an annotation, a return annotation, a string annotation, an isinstance, an issubclass, an except or a case's class pattern names, dotted or not, through the imports the file makes - Literal's values and Annotated's metadata read as code; a case's dotted values uses and its captures bound; each attribute and each name a body reads without calling it and does not bind itself a use - a references where it names a class the file declares - a local, a parameter, a lambda's parameter, a comprehension's target and a name a function around it binds its own, nearer than an import or a builtin of the name, a name a class's own code reads that the class declares the class's, a builtin the file declares or imports the file's; each decorator's expression whole, read as code, the name it calls with what it decorates a call - of one argument where it is written alone, a probe where an import of a package binds it, the language's own naming nothing - and each decorator kept as a modifier by its dotted name; each string literal the file holds - a triple-quoted one's and a raw one's too, an f-string's and a t-string's constant parts each one of its own - a debugging field's text to its = among them, as written - its fields and the fields its formats hold read as code, an __all__'s entries among them - by its value as Python reads its escapes - a character's name, \\N{...}, by Unicode 17.0.0's names and aliases as CPython 3.15 reads one, an escape Python refuses kept as written - a bytes one's as bytes and a formatted one's doubled braces a brace, its line and the node it is written in; each path the code makes, as far as its strings say it, a value the reader does not see standing for any names - strings put end to end by + or written side by side, an f-string's fields, paths joined by /, os.path's calls (join, dirname, abspath and the others that answer the path they are given), os.sep, os.pardir and os.curdir, pathlib's classes and a path's joinpath, parent, parents, resolve, absolute, expanduser and as_posix, each function known by what the file's imports bind, whatever name they give it, and a class of pathlib's by its name, wherever it is imported from; what begins at the file itself, by __file__ or by the path or fspath of the request pytest gives a test file's tests and fixtures; each directory listed (os.listdir, os.scandir, os.walk, a path's iterdir and walk) and each glob looked for (glob.glob, glob.iglob, a path's glob and rglob); and a string % or str.format fills, read by itself; what a call names by a string - an attribute (getattr, setattr, delattr, hasattr, operator's attrgetter and methodcaller, patch.object, mocker.spy, monkeypatch) a use of each member of that name, a module (importlib.import_module, __import__, runpy.run_module, pytest.importorskip, sys.modules) an import of it, and what a mock takes the place of (patch, patch.dict, mocker.patch, monkeypatch.setattr and delattr) or pkgutil.resolve_name and pydoc.locate find, by its dotted path, an import of its module and a use of it; what is run before a file's own top - its package's __init__.py, and of a file a runner collects each conftest.py of its directory and of those above it - an import of it, on its first line; a class another holds (Meta, Config) a use of that one; what runs with what holds it and by no name - each name a class's body gives a value or a type, a class's special methods (__init__, __eq__, __exit__) and a module's, what unittest, Django and pytest run around a class's or a module's tests, a hook of pytest's, a fixture used for every test (autouse), and the names pytest reads, pytestmark and pytest_plugins among them; what a decorator hands to code that does not name it, told by its form: an attribute of a value, not of an imported module (@app.route(...), @cli.command, @admin.register(Cart)) but for one of the declaration's own name (@total.setter), and an expression that is no dotted name called at most once, on what is no test nor a fixture; and the tests the runners collect: a TestCase subclass - built on a class an import reaches by a name ending in TestCase, or on a class of the file that is one - a test class wherever it is declared, and a type every class built on it is a test class by; a pytest file's - one pytest's python_files names, test_*.py or *_test.py where its configuration sets none, so by default neither a testing.py nor a testclient.py - functions and classes its python_functions and python_classes name, test* and Test* where it sets none, each a prefix, case as written, or a pattern fnmatch reads, letters' case as written or not, as pytest reads them on Linux or on Windows, an empty list none, of every configuration of its own above the file a run may take, each whole, for pytest takes the first it finds from where a run starts, and of its defaults where none stands at the tree's root - a module one of those runs collects - a package's __init__.py as any other, where python_files names it - its names one of the runs that collect it names; each method of a test class so named, a TestCase's test* ones, and a method of a class pytest alone runs - or of any class but a TestCase - that the python_functions of a run of any file of the tree names, listed for the test classes built on it, for one may stand in a file such a run collects; a test* name a pytest file's top or a class binds to a value rather than declares (test_x = make()), listed as a function or a method of that name is, which runs what the value is, its code the value's - a call of make reaching it; and a class of a file a runner collects by its name - pytest's, and unittest's and Django's test*.py, tests.py among them - built on a base another file declares, or on one a * import may bind, a test class where the link finds a TestCase subclass among its bases, any number of levels up, with its test* methods; what a runner lists each test by: its name, pytest, and unittest besides where it is a method of any class but one pytest alone runs, and whether it makes cases of it - by a parametrize mark, by parameterized's, ddt's or absl's decorators, by a pytest_generate_tests of the file, or by the params= of a fixture of the file it needs, itself or through others, or every test does - with a test* method of any other class listed for the test classes built on that one, and a test class none of whose own tests is run said so: one that leaves a method of its own abstract, and one pytest alone runs that says __test__ = False or declares an __init__ or a __new__, as a pytest file's class that says __test__ = True is a test class whatever its name; each parameter a test or a fixture requires, and each name usefixtures - in a decorator or a pytestmark - request.getfixturevalue or a lazy fixture gives as a string, a reference to the fixture that provides it, as pytest finds one - the test's own class's or module's, one the module imports, else the conftest.py's of its directory or of the nearest one above it that declares it, imports it by its name or by *, or names its module in pytest_plugins - a name a parametrize mark gives a test none - the test's own mark, each class's around it, a decorator or its pytestmark, and the module's pytestmark, one reader of them all, and a class's own marks given to the tests of each class built on it, any number of levels up, as pytest applies them - but one the mark's indirect= routes to the fixture of that name, every name where it is True and those of a list or a tuple of strings, and a fixture that requires its own name given the one a level out, which it overrides; and a function pytest's or pytest-asyncio's fixture decorator decorates a fixture, named by the decorator's name= where one is given",
        [
            // What a file shows of a limit is said by sites of that file: each sign a mark's kind (<see cref="PythonReading"/>) or what the linker found of its references.
            new CodeGraphLimit("computed-attributes", "computed attribute access: getattr, setattr, delattr, hasattr and operator's attrgetter and methodcaller reach a member by a name the code computes - marked dynamic, no edge") { Signs = [PythonReading.ComputedAttribute] },
            new CodeGraphLimit("dynamic-imports", "dynamic imports: a module that importlib.import_module, __import__, runpy.run_module, pytest.importorskip, sys.modules or pytest_plugins names, and what pkgutil.resolve_name and pydoc.locate find, by a name the code computes; a module loaded from a file by its path (runpy.run_path, importlib's spec_from_file_location and SourceFileLoader), which is linked only as far as the path's own strings name the file; the modules pkgutil.iter_modules and walk_packages find; and what the entry points of installed packages name - marked dynamic") { Signs = [PythonReading.DynamicImport] },
            new CodeGraphLimit("found-declarations", "declarations the code finds or makes as it runs: those __subclasses__, globals and inspect.getmembers find, a class type or types.new_class makes, and a fixture asked for by a name the code computes - marked dynamic, and none of them linked") { Signs = [PythonReading.FoundDeclarations] },
            ("named-by-strings", "a declaration a string names where no call the reader knows is given it - in a framework's settings, a URL or plugin table, a registry's key - but for what the string names as a file or a configuration key; a mock's target the code computes, one deeper than a member of a class of a module, and the names patch.multiple is given; and an attribute a string names of a value - getattr(cart, \"total\") - which no type checker binds"),
            new CodeGraphLimit("unseen-roots", "a root of the path the tree does not show: a bare import is looked for from the directory above the file's package, each directory above it to the tree's root, and the roots of the layout - the directory each outermost package stands in, and each a pyproject.toml or a setup.cfg names in its own words - so a module a project installs from outside the tree, or finds by a PYTHONPATH, a .pth file, a sys.path the code changes or a root a project file computes, binds nothing, and what the file reaches through it is counted external") { Signs = [CodeGraphLimit.OutsideImport] },
            ("monkey-patching", "monkey-patching and decorators that rewrite what they wrap, metaclass effects, and code generated at build time: not read"),
            ("plain-decorators", "whether a decorator written as a name alone or reached through an imported module keeps what it decorates for code that does not name it - a task (@shared_task), a signal's receiver (@receiver(saved)), a command (@click.command()), a registry of the repository's own (@register) - which is read as one that only changes or describes it; nor the classes a metaclass or an __init_subclass__ collects as they are declared"),
            new CodeGraphLimit("bound-tests", "a test* name - or, in a class, one any run's python_functions names, listed for the classes built on it - bound to a value that says nothing of what it runs - an element, a conditional, an and or an or (test_x = cases[0]) - and one whose value's code another name holds - a name of an earlier target list (test_a = test_b = make()), one given a part of a value not taken apart (test_a, test_b = make()): marked dynamic, and what the test runs by it is reached by nothing; a name bound to what is never a callable - a literal, a list, a tuple, a set or a dict written out, a comparison's or another operator's result - is no test, for pytest collects callables alone") { Signs = [PythonReading.BoundTest] },
            new CodeGraphLimit("exec-eval", "exec and eval: code a string holds - marked dynamic, and not linked") { Signs = [PythonReading.ComputedCode] },
            new CodeGraphLimit("untyped-values", "a member reached through a value whose type the project's checker does not know - a parameter with no annotation, what getattr gives, a package it finds no stubs of -, one the type does not declare, a name of an annotation a function's own import gives, and a name behind a condition the checker answers itself, on the version of Python or on TYPE_CHECKING, whose code it does not look at: bound to nothing, never by the name, and marked at its line; a call through a value a body binds - a parameter, a local given a function - is marked dynamic and not linked") { Signs = [MypyBinder.Untyped, PythonReading.FunctionValue] },
            new CodeGraphLimit("unchecked-projects", "a project no type checker is found for, or whose checker fails, and a file its checker cannot parse: no reference of it linked, the file marked at its first line with why") { Signs = [CodeGraphResolverMarks.Unbound] },
            new CodeGraphLimit("unplaced-names", "a name the checker says a file of the repository declares, of which the graph holds no declaration - one a loop or a with binds, one a class is given from outside it: marked at its line, and not linked") { Signs = [CodeGraphResolverMarks.Unplaced] },
            new CodeGraphLimit("computed-all", "a module's __all__ the code computes or changes after assigning it a list - __all__ = [...] + more, __all__.append - which is not read, the file marked dynamic, so from m import * binds the names not written with a leading underscore") { Signs = [PythonReading.ComputedExports] },
            new CodeGraphLimit("unclosed", "a bracket that never closes, or a string of three quotes or one gone on past its line that never does, which Python refuses and a file being edited may hold: what follows it is read as held in the bracket - to the end of the file where no group around it closes - or as the string's text, to where the reading ends it - the end of the file for one of three quotes - and no statement it takes in as one of its own; marked dynamic") { Signs = [PythonReading.Unclosed] },
            new CodeGraphLimit("unclosed-strings", "a string of one line that never closes on it, which Python refuses and a file being edited may hold: the rest of its line is read as its text, and what follows the line for what it is; marked dynamic") { Signs = [PythonReading.UnclosedOnItsLine], StandsAlone = true },
            new CodeGraphLimit("refused-escapes", "an escape of a string Python refuses - a character's name, \\N{...}, that neither a name nor an alias of Unicode 17.0.0 as CPython 3.15's unicodedata holds it gives, in any case and never a named sequence: a name CPython computes - a HANGUL SYLLABLE from its three jamo, any other from a prefix, CJK UNIFIED IDEOGRAPH-, TANGUT IDEOGRAPH-, CJK COMPATIBILITY IDEOGRAPH-, EGYPTIAN HIEROGLYPH-, KHITAN SMALL SCRIPT CHARACTER- or NUSHU CHARACTER-, and four to six hex digits without a leading zero inside that prefix's ranges - refused where it is not so written; a \\N with no name in braces; a \\x, \\u or \\U short of its digits; a \\U past every character: kept as written in the value, the file being one Python does not compile - marked dynamic") { Signs = [PythonReading.RefusedEscape] },
            new CodeGraphLimit("unreadable-heads", "a def or a class whose head the reader cannot read - no name, no closed parameter list or no colon where Python writes one: no node of it, its lines read as the code around it, marked dynamic") { Signs = [PythonReading.UnreadHead] },
            ("module-getattr", "names a module makes by a __getattr__ of its own or by assigning to globals(): not reached through it by its importers; a name it imports under another name is reached through it by that name alone"),
            new CodeGraphLimit("unnamed-fixtures", "a fixture the project's pytest names for no test: of a project whose environment holds no pytest, of a file pytest cannot collect, and one asked for as the test runs (request.getfixturevalue) that nothing else of the test asks for; and a parameter a mark of a class it is built on gives a value, of a test given no fixture - bound to nothing, and marked at its line") { Signs = [PythonFixtures.Unbound] },
            new CodeGraphLimit("protocols", "a class that meets a Protocol without naming it among its bases: what is reached through the protocol leads to the members of the classes that name it alone, for neither checker says which others are given in its place - each member of a Protocol is marked, and an answer of a member another class gives the same name, and what a change of one affects, says the Protocol it may be reached through; of a function of a module given in a Protocol's place, and of a Protocol of a package, nothing is said") { Signs = [CodeGraphLimit.MetByShape] },
            ("lambdas", "lambdas, comprehensions and conditional expressions as nodes of their own: what they call is the calls of the declaration they are written in, the names they bind theirs while they are read"),
            ("test-helpers", "a test written through a helper of its own, and not a function of a pytest file or a method of a test class pytest's naming names - a pytest class's, a TestCase subclass's, or a class's of a file a runner collects by its name built on one any number of bases up - as a test; a class built on one of a library whose types the checker does not find is no test class, but of unittest's, Django's and Django REST framework's own; a doctest; a test function or class a test file imports from another; a TestCase's runTest; tests made by a class's decorator (parameterized_class), and a test class assigned rather than declared (TestX = make_case()), a state machine's TestCase among them; and a __test__ set on a function, for a whole module, or by a base class"),
            ("test-order", "a variable of a test module that a fixture, a set-up or a test gives a value: what reads it after, by the order the tests run in, is not followed, so a change of the one chooses no other test by it; what a class's own body gives one as the module is loaded is, and with it what that value is made of. Whatever names the variable there may give it one, but what surely only reads it, so more tests may be chosen than meet another; not followed is a name a class's body gives itself, one changed through what a call answers or an object that keeps it, nor one a function of another module changes, nor the rarer shapes docs/architecture.md lists"),
            ("test-cases", "the cases of a test that another file makes - by the params= of a fixture it declares, a pytest_generate_tests of a conftest.py, or a mark of a class built on the test's own - of which the test says none"),
            ("lowercase-annotations", "a type an annotation names whose last name is written in lower case - np.ndarray, a dotted name - where it is not one name the file declares or imports: it names nothing; a subscript's own name - Union, Optional - is a reference like the types it is given; a type the code builds at run time names nothing"),
            ("outside-attributes", "an attribute assigned outside its class's methods - obj.x = 1 elsewhere, setattr - or through a receiver of another name than self or cls, as a field of the class: not declared"),
            ("computed-paths", "a path the code computes, beyond the names its own strings say: one held in a variable or an attribute (HERE / \"a.json\" names a.json in any directory, and HERE.glob(\"*.json\") nothing), answered by a function, read from the environment or given by a fixture (tmp_path), or split and put together again - a list's names (os.path.join(*names), os.sep.join(names)), with_name, with_suffix, with_stem, os.path.split, string.Template; one a string % or str.format fills is joined to, as that string is read by itself; one a conftest.py's fixture makes from its test's own file; and one made by a function the code gave another name (join = os.path.join)"),
            ("other-patterns", "a pattern given to anything but glob.glob, glob.iglob and a path's own glob and rglob - fnmatch, re, a path's match, shutil.ignore_patterns - and the directory root_dir= or a working directory changed as the code runs has a glob looked for in, or a path begin at"),
            ("package-files", "a package's files read as a whole - importlib.resources.files(\"shop\") with nothing joined to it, importlib.resources.contents, pkg_resources.resource_listdir - and a directory of them one name alone says; a file they are asked for by its name is found by that name"),
            ("plugin-files", "the files a test's plugin reads by rules of its own, but for the folders beside a test file pytest-datadir, pytest-regressions and a snapshot fixture find by its name: pytester's examples, a recorded cassette, a directory a project's settings name"),
            ("manifests", "a lock file: listed only; and of a requirements.txt the directories it installs projects from, and of a pyproject.toml and a setup.cfg the roots of the layout alone, which the pyproject extractor reads - a project's dependencies, its build backend and its tools' configuration are not in the graph"),
        ])
    {
        Holds = "its tokens, read by position and never one string of the file: a name, a number, a punctuator and a string each by where it begins and ends, a string's value decoded from its pieces, an f-string's fields scanned as texts of their own where they stand",
    };

    /// <inheritdoc/>
    public bool NamesByPath => true;

    /// <inheritdoc/>
    public bool ImportsRun => true;

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Python(input.Text);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new PythonReading(Language, input.Path, input.Text, PytestNaming.Of(input.Settings)).Read();
    }

    /// <summary>
    /// The names the top of the module <paramref name="input"/> binds, as its reading reads it (<see cref="PythonReading.TopNames"/>) -
    /// what it declares and what it imports alike, the names its module holds of its own as it is loaded, and each a <c>global</c>
    /// statement declares - or why they are not read: a part of it the reading cannot read (<see cref="ExtractDynamic.Unread"/>) - a
    /// head, a bracket or a string that never closes - which may bind any; code that may bind a name at its top no statement of it
    /// says (<see cref="PythonReading.Unsaid"/>); a <c>*</c> import at its top, which may bind a name the file does not say; and a
    /// <c>__getattr__</c> or a <c>__dir__</c> of the module's own, by which it answers for or lists names it binds nowhere.
    /// </summary>
    /// <param name="input">The module.</param>
    public (IReadOnlyList<string> Names, string? Unread) TopNames(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var reading = new PythonReading(Language, input.Path, input.Text, PytestNaming.Of(input.Settings));
        var unread = reading.Read().Dynamic.FirstOrDefault(mark => mark.Unread);

        if (unread is not null)
        {
            return ([], $"its line {unread.Line} holds {unread.Why}");
        }

        if (reading.Unsaid is { } unsaid)
        {
            return ([], $"its line {unsaid.Line} holds {unsaid.Why}, by which its code may bind a name at its top that no statement of it says");
        }

        if (reading.TopNames is not { } names)
        {
            return ([], "a * import at its top binds names it does not say");
        }

        return names.FirstOrDefault(name => name is "__getattr__" or "__dir__") is { } answers
            ? ([], $"its top binds {answers}, by which its module answers for names no statement of it binds")
            : (names, null);
    }
}
