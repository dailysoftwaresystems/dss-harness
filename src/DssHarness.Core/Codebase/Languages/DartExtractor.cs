namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Dart, through the structural scanner C and C++ are read by, with Dart's lexical rules and declarations: every class,
/// mixin, extension, extension type, enum, typedef, function, getter, setter, operator, field, constructor and enum
/// value with its lines, signature and summary; its imports, exports and parts, a library and its parts one scope; each name
/// its code writes with where it stands, for <see cref="DartResolver"/> to bind by the analyzer of the project's own SDK; the
/// paths its code makes; and a test file's <c>test</c>, <c>testWidgets</c> and <c>group</c> calls as tests, with
/// what a runner lists each by and what runs around them.
/// </summary>
public sealed class DartExtractor : ICodeGraphExtractor
{
    /// <summary>The language's name, and what begins each of its ids.</summary>
    internal const string Name = "dart";

    /// <inheritdoc/>
    public string Language => Name;

    /// <inheritdoc/>
    public int Version => 12;

    /// <inheritdoc/>
    public bool GivingMeets(ExtractNode variable) => variable.Modifiers.Contains("late", StringComparer.Ordinal) && variable.Modifiers.Contains("final", StringComparer.Ordinal);

    /// <inheritdoc/>
    public IReadOnlyList<string> RootTypes { get; } = [DartReading.ObjectType];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".dart");

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public bool RunsUnnamed(ExtractNode node) => DartReading.RunsUnnamed(node);

    /// <inheritdoc/>
    public string? UnnamedConstructor => DartReading.Unnamed;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["pubspec"];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Dart (.dart), through the structural scanner C and C++ are read by: every class, mixin, extension, extension type, enum, typedef, function, getter, setter, operator, field and constructor with its signature, summary and body; imports, exports and parts, a library and its parts one scope whose private names no importer sees; each name its code writes - a type, a call, a member read or written, an operator, a base, a constructor, one an import's prefix or an export leads to - bound by the analyzer of the project's own Dart SDK to the declaration it names and to no other of its name; what overrides a member, answers an interface's or is answered by a mixin's, as the analyzer says it; and each string literal the file holds - a raw one's and a triple-quoted one's too, an interpolated one's constant parts each one of its own - by its value as Dart reads its escapes, its line and the node it is written in; each path the code makes of them - joined by +, side by side, a string's holes, package:path's join, absolute, dirname, normalize, canonicalize and relative as the file imports them, dart:io's File, Directory and Link, Uri.file and Uri.directory, and the parent, absolute, path and uri of one, a folder a Directory lists, a pattern package:glob's Glob looks for - as far as the code says it; the test, testWidgets and group calls of test files - under test/, ending _test.dart, or importing a test framework - and those of blocTest and testGoldens where the file imports them, with the titles of the groups around each, its tags and its library's: what a runner lists each test by; main of a test file as the test that is the whole of it, what setUp and the rest do its own or their group's, and the testExecutable of the nearest flutter_test_config.dart above it; and what hands a declaration to code that does not name it - any annotation but those that only describe, and a member that overrides one outside the repository",
        [
            new CodeGraphLimit("unbound-packages", "each file of a package the analyzer is not asked of: one whose Dart or Flutter SDK is not on this machine, one with no .dart_tool/package_config.json that lists it, or that lists a package whose folder is not there - no reference of it linked, the file marked at its first line with why and with what installs the SDK or resolves the packages (dart pub get, flutter pub get, fvm install), which the graph never runs; and a file the analyzer fails on, alone, with its words") { Signs = [CodeGraphResolverMarks.Unbound] },
            new CodeGraphLimit("compile-errors", "a name the analyzer finds in error - one declared nowhere, of a file that is not there: not linked, marked at its line with the analyzer's code and words") { Signs = [CodeGraphResolverMarks.InError] },
            new CodeGraphLimit("unplaced-declarations", "a name the analyzer binds to a declaration the reading passed over: not linked, never counted external, marked at its line naming the file") { Signs = [CodeGraphResolverMarks.Unplaced] },
            new CodeGraphLimit("dynamic-values", "a member, an operator or an index of a value of the type dynamic, which Dart looks up by its name as it runs: not linked, marked at its line; an operator that compares by order on one (<, >, <=, >=), and the operator a relational pattern asks by (case > limit), are not linked and not marked") { Signs = [DartReading.DynamicValue] },
            new CodeGraphLimit("function-values", "a call through a value - a parameter, a local, a field or a getter that holds a function, or an object whose type declares call: which function it runs is not followed, marked at its line; what the value was given is linked where it is given") { Signs = [DartReading.FunctionValue] },
            new CodeGraphLimit("reflection", "what code finds declared while it runs: dart:mirrors (reflect, reflectClass, reflectType and currentMirrorSystem), and the program Isolate.spawnUri runs: marked at its line, and not linked; the reflection another package's builder writes is no mark") { Signs = [DartReading.Reflection] },
            ("configurable-imports", "in a configurable import (if (dart.library.io) ...), which address is taken: its names are bound through each it may take, the analyzer asked with each condition as though it alone held, so a change of the file for the web chooses the tests that run on the machine too; and a name one of them lacks, which is an error only of the address the analyzer takes by itself"),
            ("part-of-name", "a part that names its library by the library's name (part of a.b;): its declarations are named under that name and not under the library's file; one that names it by a package: URI is taken to be under the lib/ directory its own path is under"),
            ("local-functions", "local functions and closures are not nodes: what they call is the calls of the declaration they are written in"),
            ("computed-paths", "a path the code computes from what the reader does not see - a variable, a field, Platform.script, Directory.current, what a function gives, the address a resolve begins at - but for the names written around it; one a list puts together (joinAll, a list's join); and one joined by a context of package:path's that the code makes"),
            ("other-patterns", "a pattern given to any call but package:glob's Glob - a regular expression, a name the code asks of each file a Directory lists - the root a Glob is listed from, and what one made recursive matches below; and the folders and files of another package's file system (package:file's directory, childFile and the rest): each name is looked for by itself"),
            ("package-files", "a file a string names by its package - package:shop/data/a.json, which Isolate.resolvePackageUri finds, and packages/shop/assets/a.png, as Flutter names an asset of another package"),
            ("test-names", "in which groups a function that declares tests is called, where it is not main: such a test is listed by the groups written around it there and one code makes, its caller's, so it may be any test of those names of a file whose code calls that function, which it is run with - and one a local function or a closure kept in a variable or handed back declares by the groups one code makes, as it runs where that is called; and a title the code makes, as a type given for one is"),
            ("test-order", "a variable a test file declares that a setUp, a tearDown or a test gives a value: what reads it after, by the order the tests run in, is not followed, so a change of the one chooses no other test by it; what a group's own body gives one as the file is loaded is, and with it what that value is made of. Whatever names the variable there may give it one, but what surely only reads it, so more tests may be chosen than meet another; not followed is a variable that is main's or an outer group's own, one changed through what a call answers or an object that keeps it, nor one a function of another file changes, nor the rarer shapes docs/architecture.md lists"),
            ("test-helpers", "a test a helper makes with no test, testWidgets, group, blocTest or testGoldens call where it is used: the call of the helper is the code of what it is written in, which changes every test of the file where that is main, and where it is a group only the tests written in it; and a test, testWidgets or group call given a closure first, as none of a framework's is, or written in another's description, which declares none, and one the analyzer binds to a function of the project's own that makes no test; one bound to a function that makes a framework's test or group is that test, by its own title where the function hands its first argument on as it is and writes it once, else by none, so its group or its file runs"),
            ("framework-calls", "what the language or a library calls with no name of it written: a member that overrides one outside the repository - a widget's build, a state's dispose, toString, ==, an iterator - is taken to be run by whatever makes its type; toJson as jsonEncode finds it by its name, call as a value is called, and an extension's operator on a dynamic value are linked to nothing"),
            new CodeGraphLimit("generated-files", "a file a generator writes that is not there: what it declares is bound to nothing, the file that names it marked with what writes it (dart run build_runner build, flutter gen-l10n), which the graph never runs. One that is there and that git ignores, or that is kept out, is read by the analyzer and what its code names is followed, but it is no file of the graph: no change of it is seen until it changes what is bound, and a call through a value or on a dynamic one in it is not said") { Signs = [CodeGraphResolverMarks.PartlyBound] },
            ("builder-code", "code a builder writes that is not there, and what it alone uses, but for what an annotation says it finds - one named as an annotation of dart:core's, package:meta's or package:test's that only describes being taken for it, but where its import's prefix, or an import that shows it, is another library's"),
            new CodeGraphLimit("passed-over", "an augmentation (augment ...), and a declaration written in no way this reads: passed over with its body, its line marked dynamic") { Signs = [DartReading.PassedOver], StandsAlone = true },
            new CodeGraphLimit("unclosed", "a bracket that never closes, or a string of three quotes or one gone on past its line that never does, which Dart refuses and a file being edited may hold: what follows it is read as held in the bracket, or as the string's text, and no declaration it takes in as one of its own; marked dynamic") { Signs = [DartReading.Unclosed] },
            new CodeGraphLimit("unclosed-strings", "a string of one line that never closes on it, which Dart refuses and a file being edited may hold: the rest of its line is read as its text, and what follows the line for what it is; marked dynamic") { Signs = [DartReading.UnclosedOnItsLine], StandsAlone = true },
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
        return new DartReading(Language, input.Path, input.Text) { Compared = input.Compared }.Read();
    }
}
