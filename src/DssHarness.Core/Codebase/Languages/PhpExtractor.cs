namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// PHP, through the structural scanner C, C++, Dart and JavaScript are read by, with PHP's lexical rules and declarations:
/// its code between its open and close tags; every namespace, class, interface, trait, enum, function, method,
/// constructor and promoted property, property, constant - a const's or a define's - and enum case with its lines, signature
/// and summary; its <c>use</c> declarations, every name written out to the one it stands for, and the files it includes; base
/// lists and a trait's use; each call a body makes by its name and arity, with what its receiver is where the file says, and
/// each constant it reads - a function's and a constant's name written alone looked for in its namespace and then the global
/// one, never among its class's members; a call reaches a function or a method alone, a read a constant, a case or a property
/// alone, a <c>new</c> a class alone (<see cref="FileExtract.KindsApart"/>), and every class name is found as the whole name
/// it is written out to (<see cref="FileExtract.WrittenWhole"/>); the paths its code makes; and PHPUnit's test methods and
/// Pest's test calls as tests, with what a runner lists each by and what runs around them.
/// </summary>
public sealed class PhpExtractor : ICodeGraphExtractor
{
    /// <inheritdoc/>
    public string Language => "php";

    /// <inheritdoc/>
    public int Version => 9;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".php", ".phtml");

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["composer"];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "PHP (.php, .phtml), through the structural scanner C, C++, Dart and JavaScript are read by: its code between <?php or <?= and ?>; every namespace, class, interface, trait, enum, function, method, constructor and promoted property, property, constant - a const's, and one a define names by a text - and enum case with its signature, summary and body, a namespace App\\Models the scope App.Models; use declarations, each name a reference writes written out to the one it stands for, and the files require and include name, a text alone that is an absolute path the machine's, the tree's file there; extends, implements and a trait's use; each call with what its receiver is where the file says, and each constant the code reads, a function's or a constant's name written alone looked for in its namespace and then the global one - a use function's or a use const's where one names it - and never among the members of the class the code is in, which $this->, self::, static:: and parent:: alone reach - and written in no type, as a Pest test's closure is, $this, self and static any member of the name; a call reaching a function or a method alone, a constant read a constant, an enum case or a property alone, and a new a class alone - PHP's functions, constants and classes never one another's; every class name a reference or a type writes found as the whole name it is written out to; each member a member reads or writes without calling it, and each string literal the file holds - a heredoc's and a nowdoc's too, their closing indentation taken off, an interpolated one's constant parts each one of its own - by its value as PHP reads its escapes, its line and the node it is written in; each path the code makes of them - joined by ., a string's holes, dirname, realpath, SplFileInfo, Symfony's Path and Laravel's path helpers, begun at __DIR__ or __FILE__, a folder scandir, opendir, dir, a directory iterator or Laravel's File lists, a pattern glob, GlobIterator or File::glob looks for - as far as the code says it; PHPUnit's test methods, with their groups, title and data providers, and the methods, attributes and annotations that set them up - those of a class whose test case another file declares, or whose trait, too - and Pest's test, it, todo, arch and describe calls in files under tests/ or test/, with what is chained on them - one a function makes run where that function is called, listed in groups its caller makes, and so is one a closure the file keeps makes - given to a variable, an element or a property, or returned - nearer than the group it is written in, since it runs wherever the closure is called - each dataset, and what Pest.php does for every test below its folder: what a runner lists each test by; and what hands a class or a method to code that does not name it - any attribute, or annotation written as a class's name in its documentation comment, but those that only describe - each attribute and annotation being the class's it names, and told by its last name alone where the file neither writes that class out nor imports it",
        [
            new CodeGraphLimit("inferred-types", "types inferred: a call on a value whose type the file does not write - a local given a call's result, a property a docblock alone types, a method's result - is bound by its name alone") { Signs = [CodeGraphLimit.Candidates] },
            ("string-classes", "a class or a constant a string names - to the autoloader, a container's configuration, class_exists, constant, defined - a callable written as a string or an array, and a member only a magic method answers (__call, __callStatic, __get): not seen as a reference; a define of a name the code computes declares no constant"),
            ("name-case", "PHP's names of classes, functions and methods alike whatever the case of the letters A to Z alone: a name written in another case than its declaration is not linked, but one a use declaration names"),
            new CodeGraphLimit("variable-calls", "a call of a method or a function the code names by a variable ($obj->$name(), $f()), of a value it computes ($handlers['k'](), $obj->{$name}(), make()()), a property it names by a variable or in braces ($obj->$name), a new or a static call of a class the code computes, call_user_func and eval: marked dynamic, and not linked - a static call of a class the code computes ($class::make()) linked to the members of its name, as a value's call is - and, but for a value called ($f(), $handlers['k'](), make()(), call_user_func($f)), as code that finds what it names while it runs; each but a new and call_user_func given texts alone (call_user_func('f'), call_user_func([$this, 'm'])) may reach any function or method, by a name the code computes or a text made anywhere, so it is linked to none") { Signs = [PhpReading.VariableCall] },
            new CodeGraphLimit("reflection", "what code finds declared while it runs: PHP's Reflection classes, the functions that list what is declared (get_declared_classes, get_class_methods and the rest), those that look for it by a name the code computes (class_exists, method_exists, constant and the rest), and Pest's arch tests: marked dynamic, and not linked") { Signs = [PhpReading.Reflection] },
            new CodeGraphLimit("computed-includes", "an inclusion whose path the code computes, past __DIR__, dirname(__FILE__) or dirname(__DIR__) joined to a text, and one whose dirname climbs above the tree's root: marked dynamic, what the code says of the path read as any path it makes") { Signs = [PhpReading.UnfollowedInclude] },
            new CodeGraphLimit("ambiguous-includes", "which file an inclusion of a text alone names, which PHP looks for along its include_path and where it runs: beside the including file first, else each file of the tree whose path ends so, as candidates") { Signs = [CodeGraphLimit.CandidateImports] },
            ("computed-paths", "a path the code computes from what the reader does not see - a variable, a property, a constant, what a function gives - but for the names written around it; and one sprintf, implode or a list puts together"),
            ("folder-helpers", "the folder of the application a Laravel path helper names (storage_path, resource_path and the rest): its arguments are looked for wherever they may stand, so a folder given as one name alone is found only where the code runs"),
            ("other-patterns", "a pattern given to any call but glob, GlobIterator and Laravel's File::glob - a Finder's name, fnmatch, a regular expression - and a folder named to a Finder's in by one word alone; a path joined to others there, or written with a separator, is every file in it"),
            new CodeGraphLimit("unclosed", "a bracket or a string that never closes, which PHP refuses and a file being edited may hold: what follows it is read as held in the bracket, or as the string's text, and no declaration it takes in as one of its own; marked dynamic") { Signs = [PhpReading.Unclosed] },
            ("closures", "closures, arrow functions and anonymous classes are not nodes: what they call and read is the calls and uses of the declaration they are written in, and the classes an anonymous class extends, implements and uses and the types its properties and constants write its references, a property's hooks declared names whose calls and reads are the declaration's own - as are those of a class a function's body declares; in the body of an anonymous class $this, self and static name a member of the anonymous class, which is no node, so that member is linked to nothing"),
            ("test-classes", "a test class is one that extends a class whose name ends with TestCase, or is named for a test (...Test) and extends a class, or has such a class of the tree among its bases: its public methods named test..., and its methods - or a trait's - marked PHPUnit's #[Test], or @test in their documentation comment, are tests; one that extends a class of another name from outside the tree and is not named for a test, a test written through a helper of its own or in the description of another, and the tests of other frameworks - Codeception's Cest classes, phpspec, Behat - are not seen as tests"),
            new CodeGraphLimit("pest-datasets", "a dataset a Pest test names that no file under tests/ or test/ declares by a text of that name; one of that name is taken wherever it is declared, whatever folder Pest keeps it to") { Signs = [CodeGraphLimit.UnprovidedFixture] },
            ("pest-files", "which tests a uses or a pest call of Pest.php is for: what that file - and Helpers.php and Expectations.php beside it, in a folder named tests or test - does at its top is taken for every Pest test below its folder, each a candidate where there are several, and what the files of folders Expectations and Helpers do for none; the groups such a call gives are no tag of a test's, as those of a test file's own uses are none"),
            ("framework-calls", "a method only code outside the tree calls by its name, where no attribute says so - a base class's hook (Laravel's createApplication, a command's handle or execute), an interface's of a library: nothing links a change of it to what runs it, but for PHPUnit's own (setUp and the rest), every method whose name begins with __, those of PHP's own interfaces (count, getIterator, offsetGet, jsonSerialize and the rest) in a trait or a type built on another, and a trait's method named for the trait, as Laravel calls one"),
            ("template-engines", "code a template engine compiles (Blade, Twig): read as PHP's text and code are; and <? before white space opens code, whether or not PHP's short_open_tag is on"),
        ]);

    /// <inheritdoc/>
    public NameCase NameCaseOf(string path, CodeText? text = null) => PhpReading.NameCase;

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Php(input.Text);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new PhpReading(Language, input.Path, input.Text).Read();
    }
}
