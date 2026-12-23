namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Dart, through the structural scanner C and C++ are read by, with Dart's lexical rules and declarations: every class,
/// mixin, extension, extension type, enum, typedef, function, getter, setter, operator, field, constructor and enum
/// value with its lines, signature and summary; its imports, exports and parts, a library and its parts one scope; base
/// lists and <c>@override</c>; each call a body makes by its name and arity, with what its receiver is where the file
/// says; the paths its code makes; and a test file's <c>test</c>, <c>testWidgets</c> and <c>group</c> calls as tests, with
/// what a runner lists each by and what runs around them.
/// </summary>
public sealed class DartExtractor : ICodeGraphExtractor
{
    /// <inheritdoc/>
    public string Language => "dart";

    /// <inheritdoc/>
    public int Version => 7;

    /// <inheritdoc/>
    public IReadOnlyList<string> RootTypes { get; } = [DartReading.ObjectType];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".dart");

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public string? UnnamedConstructor => DartReading.Unnamed;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["pubspec"];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Dart (.dart), through the structural scanner C and C++ are read by: every class, mixin, extension, extension type, enum, typedef, function, getter, setter, operator, field and constructor with its signature, summary and body; imports, exports and parts, a library and its parts one scope whose private names no importer sees; base lists and @override; each call with what its receiver is where the file says; each member a member reads or writes without calling it - one it writes its setter's too - and each string literal the file holds - a raw one's and a triple-quoted one's too, an interpolated one's constant parts each one of its own - by its value as Dart reads its escapes, its line and the node it is written in; each path the code makes of them - joined by +, side by side, a string's holes, package:path's join, absolute, dirname, normalize, canonicalize and relative as the file imports them, dart:io's File, Directory and Link, Uri.file and Uri.directory, and the parent, absolute, path and uri of one, a folder a Directory lists, a pattern package:glob's Glob looks for - as far as the code says it; the test, testWidgets and group calls of test files - under test/, ending _test.dart, or importing a test framework - and those of blocTest and testGoldens where the file imports them, with the titles of the groups around each, its tags and its library's: what a runner lists each test by; main of a test file as the test that is the whole of it, what setUp and the rest do its own or their group's, and the testExecutable of the nearest flutter_test_config.dart above it; and what hands a declaration to code that does not name it - any annotation but those that only describe",
        [
            new CodeGraphLimit("inferred-types", "types inferred: a call on a value whose type the file does not write - a local given a call's result, a closure's parameter, a getter of a type another library declares - is bound by its name alone; one on a value declared dynamic is marked dynamic") { Signs = [CodeGraphLimit.Candidates, DartReading.DynamicValue] },
            new CodeGraphLimit("extension-members", "an extension member chosen by the type of its receiver where the file does not write that type: bound by its name alone; one reached only through a deferred import is taken as applying") { Signs = [CodeGraphLimit.Candidates] },
            new CodeGraphLimit("function-values", "a call through a function value - a parameter, a local or a field of a function type, a value's call, Function.apply: marked dynamic, and not linked") { Signs = [DartReading.FunctionValue] },
            new CodeGraphLimit("reflection", "what code finds declared while it runs: dart:mirrors (reflect, reflectClass, reflectType and currentMirrorSystem, as the file imports them), and the program Isolate.spawnUri runs: marked dynamic, and not linked; the reflection another package's builder writes is no mark") { Signs = [DartReading.Reflection] },
            ("configurable-imports", "which URI a configurable import (if (dart.library.io) ...) takes: the first of them the repository holds"),
            ("part-of-name", "a part that names its library by the library's name (part of a.b;) shares the library's names and not its imports; one that names it by a package: URI is taken to be under the lib/ directory its own path is under"),
            ("local-functions", "local functions and closures are not nodes: what they call is the calls of the declaration they are written in"),
            ("computed-paths", "a path the code computes from what the reader does not see - a variable, a field, Platform.script, Directory.current, what a function gives, the address a resolve begins at - but for the names written around it; one a list puts together (joinAll, a list's join); and one joined by a context of package:path's that the code makes"),
            ("other-patterns", "a pattern given to any call but package:glob's Glob - a regular expression, a name the code asks of each file a Directory lists - the root a Glob is listed from, and what one made recursive matches below; and the folders and files of another package's file system (package:file's directory, childFile and the rest): each name is looked for by itself"),
            ("package-files", "a file a string names by its package - package:shop/data/a.json, which Isolate.resolvePackageUri finds, and packages/shop/assets/a.png, as Flutter names an asset of another package"),
            ("test-names", "in which groups a function that declares tests is called, where it is not main: such a test is listed by the groups written around it there and one code makes, its caller's, so it may be any test of those names of a file whose code calls that function, which it is run with - and one a local function or a closure kept in a variable or handed back declares by the groups one code makes, as it runs where that is called; and a title the code makes, as a type given for one is"),
            ("test-helpers", "a test a helper makes with no test, testWidgets, group, blocTest or testGoldens call where it is used: a statement of main's own code or a group's that calls a function with a text and a closure is taken for one, by no name; any other call of a helper is the code of what it is written in, which changes every test of the file where that is main, and where it is a group only the tests written in it; and a test, testWidgets or group call given a closure first, as none of a framework's is, or written in another's description, which declares none"),
            ("framework-calls", "what is called with no name of it written: an operator, call, toJson, toString, hashCode, noSuchMethod and a member marked @override - a widget's build, a state's initState and dispose - are taken to be run by whatever makes their type, and an extension's by nothing; a member only code outside the tree calls, overriding one of it with no @override, is linked to nothing"),
            ("builder-code", "code a builder writes into a file the repository does not hold, and what it alone uses, but for what an annotation says it finds - one named as an annotation of dart:core's, package:meta's or package:test's that only describes being taken for it, but where its import's prefix, or an import that shows it, is another library's"),
            new CodeGraphLimit("passed-over", "an augmentation (augment ...), and a declaration written in no way this reads: passed over with its body, its line marked dynamic") { Signs = [DartReading.PassedOver] },
            new CodeGraphLimit("unclosed", "a bracket or a string that never closes, which Dart refuses and a file being edited may hold: what follows it is read as held in the bracket, or as the string's text, and no declaration it takes in as one of its own; marked dynamic") { Signs = [DartReading.Unclosed] },
        ]);

    /// <inheritdoc/>
    public bool NamesByPath => true;

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Dart(input.Text);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new DartReading(Language, input.Path, input.Text).Read();
    }
}
