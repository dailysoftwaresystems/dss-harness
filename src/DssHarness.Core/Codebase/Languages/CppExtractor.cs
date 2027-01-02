namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// C++, through the structural scanner C is read by, with C++'s additions: namespaces, classes and their bases,
/// templates' brackets and raw strings - every namespace, type, member, function, prototype, alias, variable and macro
/// with its lines, signature and summary; <c>#include</c>s and <c>using</c>s as imports; its strings; the paths its code makes; and the tests a
/// framework's macros declare (<see cref="CFamilyTests"/>). What it calls and names is clang's to say
/// (<see cref="ClangResolver"/>). A <c>.h</c> file is C++'s where its code holds a
/// mark of it (<see cref="CFamilyReading.HasCppMark"/>) and C's otherwise.
/// </summary>
public sealed class CppExtractor : ICodeGraphExtractor
{
    /// <inheritdoc/>
    public string Language => "cpp";

    /// <inheritdoc/>
    public int Version => 12;

    /// <inheritdoc/>
    public IReadOnlyList<string> SharesNamesWith { get; } = ["c"];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new(
        [],
        [
            .. CFamilyReading.CppSources.Concat(CFamilyReading.CppModules).Concat(CFamilyReading.CppHeaders).Select(ending => new CodeGraphClaim(ending)),
            new(".h", CFamilyReading.HasCppMark),
        ]);

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = [];

    /// <inheritdoc/>
    public bool DefinesByProgram => true;

    /// <inheritdoc/>
    public bool IncludesText => true;

    /// <inheritdoc/>
    public bool RunsUnnamed(ExtractNode node) => CFamilyReading.RunsUnnamed(node);

    /// <inheritdoc/>
    public bool SaysEachMaking => true;

    /// <inheritdoc/>
    public bool IsListOfText(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.EndsWith(CFamilyReading.ListEnding, StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc/>
    public bool DefinesForItsProgram(ExtractNode node) => CFamilyReading.IsDefinition(node);

    /// <inheritdoc/>
    public bool GivesWay(ExtractNode node) => CFamilyReading.GivesWay(node);

    /// <summary>Any may be: a bound calls a function, and a field is of the type of what one gives (<c>decltype</c>).</summary>
    /// <param name="named">A declaration.</param>
    public bool LaysOut(ExtractNode named) => true;

    /// <inheritdoc/>
    public bool LiesBy(ExtractNode field, ExtractNode named, bool isBound = false) => CFamilyReading.LiesBy(field, named, isBound);

    /// <inheritdoc/>
    public IReadOnlyList<string> TypesWrittenIn(ExtractNode node) => CFamilyReading.TypesWrittenIn(node);

    /// <inheritdoc/>
    public bool SaysMeasures => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "C++ (.cc, .cpp, .cxx, .c++, a module's .cppm, .ixx, .ccm, .cxxm, .c++m, .mxx and .mpp, .hpp, .hh, .hxx, .h++, .ipp, .inl, .tpp, .tcc, .txx, .def but a linker's module definition, and .h with a mark of C++), through the structural scanner C is read by: every namespace, class, member, function, prototype, alias, variable and macro with its signature, summary and body; #includes and usings; each string literal the file holds - a prefixed one's and a raw one's too, a user-defined literal's suffix no name it reads, a character constant none - by its value as the compiler reads its escapes, its line and the node it is written in; the paths its code makes - texts side by side, a macro's name among them, or joined by +, the paths of std::filesystem and Boost joined by / and /= with what their members and calls give of them, __FILE__ and the folders above it, the folder a directory iterator, opendir, scandir, ftw or nftw lists, and the pattern glob, FindFirstFile or _findfirst looks for; what an #embed takes in; each test a macro of GoogleTest, Catch2, doctest or Boost.Test declares or registers, by the suites and the name its runner lists it by, with its body, its fixture and its suites, and what INSTANTIATE_TEST_SUITE_P and its like give it, by the suite clang says both are of; a class with a pure virtual member of its own, of which no value is made; what runs as a value is made or ends - a constructor, a destructor, what GoogleTest runs around a fixture's tests, and a field its type makes a value of, as a pointer's, a reference's, a smart pointer's, a std::function's and that of a container, an optional or a thread given nothing do not, or whose initializer calls or makes something; the main a program begins at; and what runs as it starts - a function an attribute says is run so, a fixture of the whole program, and a variable of its file's alone, made as such a field is, that nothing else in the file names, a macro's text among it",
        [
            new CodeGraphLimit("macros", "the declarations a macro writes: none is a node, and a macro standing in the place of a declaration or between its specifiers and the rest of it is marked dynamic; what a macro writes calls and names is linked where the macro is used, as clang expands it there, and a macro's own text to the macros it names alone") { Signs = [CFamilyReading.UnexpandedMacro], StandsAlone = true },
            new CodeGraphLimit("unbound-files", "a file no build under the tree compiles, and one clang finds an error in: bound to nothing, marked with why, and where a change comes to one clang refused, every test of each file that includes it runs. One this machine could not have read - one that takes in a C++20 module (import shop; or the bodies of module shop;), of which this tool reads the interface alone, that interface where the clang there knows no modules, as Apple's, an option this tool does not know to be safe to hand clang, headers made for another clang, a clang older than " + ClangLibrary.OldestText + ", a child that gave no answer - is what its project lacks, and every test of it runs") { Signs = [CodeGraphResolverMarks.Unbound] },
            new CodeGraphLimit("partly-bound-files", "a file some compile of which clang refuses while another binds it, and each file while a build does not say how it compiles its own: bound as those that are read bind it, marked with why") { Signs = [CodeGraphResolverMarks.PartlyBound] },
            new CodeGraphLimit("macro-uses", "a macro that may be used where nothing says: one a header outside the graph names, as a system's or a package's reads what a tree defines for it, and one whose name a macro may join of words (LEVEL_##name): marked at its line, linked to the uses that are told, and a change of it chooses every test of what includes its file, as one of a macro no compile uses does") { Signs = [CodeGraphResolverMarks.UsesUntold] },
            new CodeGraphLimit("character-sets", "a file that is neither UTF-8 nor UTF-16 by its mark is read in the one character set the builds of its tree name (/source-charset:, -finput-charset=), and not read where none is named, or several, which it says; one that is UTF-8 though its build names another is read as UTF-8, marked at its first line, for what is not ASCII in it may be other characters to the build") { Signs = [CodeGraphResolverMarks.OtherCharset] },
            new CodeGraphLimit("unplaced-declarations", "a name clang binds to a declaration the structural scanner made no node of - one a macro writes among them: not linked, marked at its line naming the file") { Signs = [CodeGraphResolverMarks.Unplaced] },
            new CodeGraphLimit("dependent-names", "what depends on a template's own parameters, which clang binds in no template - what an instance of it runs of the tree's code is linked where the instance is used, in a library's template too: EXPECT_EQ of two values to their operator== -, and a call through a value - a function pointer, a pointer to a member, an element -, which specialization is made where a template that has some is given another's parameters, and what a loop over a range calls that is no member of the range or its iterator (a begin found by its argument): not linked, marked at its line. What an alias of a library's takes of a type of the tree given to it, as std::iter_value_t does, is neither linked nor marked. Where a header's own function gives a template another type in each source that includes it, by a macro each defines otherwise, a change of either type runs the tests of both sources") { Signs = [ClangMarks.Dependent] },
            ("unsaid-calls", "what clang's library gives no place of: what co_await calls, the get a structured binding of a tuple-like type of the tree calls. A type's own operator new, operator delete and operator co_await are run by whatever makes the type. What making, copying, assigning and ending a value runs of its type's bases and fields is linked where the value is made"),
            ("undeclared-builtins", "a call of a function of the compiler's own that a runtime may define itself (__clear_cache), in a source that sees no declaration of it: it leads out of the repository, unmarked, where another file defines it too"),
            ("reading-time", "what a sync of C++ costs: what each instance of a template runs is gone through, so that no test is missed for it, and reading a source takes between one and a half times and twice the processor time clang itself takes to read it - an ordinary test file about 1.4 seconds against 0.8, one full of GoogleTest's matchers 8 to 10 against 4 to 6. All of GoogleTest, 108 sources, takes about a minute and a half the first time, about 5 seconds after an edit of one small source, and about 75 after one of a header five of its largest sources include. A source is read again only where its text, that of a header it includes, or the way the build compiles it changed"),
            new CodeGraphLimit("several-programs", "which body runs where several programs of the tree define one function, each its own, and a file is built into none of them: each, as candidates") { Signs = [CodeGraphLimit.Candidates] },
            new CodeGraphLimit("if-branches", "which branch of an #if is taken: every branch is read, so a function defined under each of two conditions is two nodes of one name, each marked conditional - a function, a type, a namespace or a linkage block whose head is written under each and whose body is one is read by its first head, the heads the other branches write none of its body, and a bracket one branch leaves open and no other does is read as holding nothing, marked dynamic; a test suite begun under each of two conditions is read as one in the other; what a branch no build takes calls and names is bound to nothing") { Signs = [CFamilyReading.OpenBranch] },
            new CodeGraphLimit("ambiguous-includes", "which file an #include names where several of the tree end so: beside the including file first, else each of them, as candidates") { Signs = [CodeGraphLimit.CandidateImports] },
            ("header-statics", "which includer's copy a header's static name or anonymous namespace is: a header's, as its macros, are the repository's"),
            ("computed-paths", "a path's names that code computes - that it formats (std::format, snprintf with \"%s/data/%d.json\"), appends with append or replaces with a path's replace_filename, or takes from std::source_location or a macro the file or its build defines: a value that is not seen is any text, so a path is followed by the names beside it, and one no name of which is written whole is not followed; in a larger expression a text in braces (fs::path{\"a\"} / \"b\") is a path of its own"),
            ("folder-words", "a folder named by one word given to any other call - fs::copy(\"data\", target), a constructor's initializer: without a separator a word names a folder only where code joins it to more, lists it, or makes a path of the filesystem library of it"),
            ("other-patterns", "a pattern given to any call but glob, FindFirstFile and _findfirst, and a folder listed by any but a directory iterator of the filesystem library, opendir, scandir, ftw and nftw: each is a string as any other"),
            ("asm-files", "a file inline assembly takes in (.incbin)"),
            ("own-test-macros", "a test a macro of the project's own declares, or of another framework (CppUTest's TEST_GROUP): the macro is one as any other, not expanded - but TEST(suite, name) with a body, which other frameworks write too, is a test whoever has it, and GoogleTest's only where the file includes its header or GoogleMock's, or writes a name that is GoogleTest's alone (TEST_F, EXPECT_EQ); one the file defines itself is none; and a macro of the project's own whose text writes a framework's test - by a framework's macro it calls itself, or through another of the project's that does, any number of macros up - is what its uses are made of: each use of it where a declaration stands, with arguments and a body or without (MY_TEST(Cart, adds) { ... }, STACK_TESTS(VectorTest)), in its own file or another, is a test by names code makes, its body its code, reached by a change of the macro as by one of its own file - not expanded, so which names it runs by is not told; a macro alone on its line (ALL_CASES), and one a list is given by name (SIZES(SIZE_TEST)), is taken so too - and a macro with no such use the link finds a test itself; any other such use of a macro another file defines is a node of its own, its body its code, marked as not read, for what it declares is not told: a change of it is said so, and a change that only reaches it is not"),
            ("unseen-test-lists", "tests a list writes that no use of it tells: one under an #if; one whose list, alone on its line, or whose test macro, given to the list by name, another file defines by a name not all in capitals (all_cases, SIZES(size_test)); and another file's list alone on its line (ALL_CASES) before what may be a function it would be the type of, a name in capitals with a body and parentheses that hold nothing, names in capitals alone or more than names (MY_TEST(CART, ADDS) {...}, as UINT32 before CRC32(DATA) {...}), or before a declaration that begins with a word in capitals, a word with an underscore first, or a type of a scope, a template's or a pointer's (std::string name();): a change of what such a test calls does not choose it, unmarked, and what stands there for such a function, a test too, is not chosen either"),
            ("catch2-or-doctest", "whether a TEST_CASE or a SCENARIO is Catch2's or doctest's, in a file that includes the header of neither - one of its own may - that writes no name only one of them has, and that gives the test neither tags nor decorators: both are said, and no name of a SCENARIO, before whose text each prints one of its own"),
            ("made-test-names", "a test's name, a suite's or a tag that code makes - a macro's text, a constant: none is said, nor the suite code adds a test to that Boost registers (BOOST_TEST_CASE), but where that is the master suite, nor what names a case of a test that has several"),
            ("boost-master-suite", "the name of Boost's master suite (BOOST_TEST_MODULE), which its reports may print first: a test's suites begin with the first the code declares, as --run_test takes them"),
            ("mains-given", "a program whose main a library or a macro gives (gtest_main, Catch2's, doctest's, Boost.Test's): it begins at no node of the repository; and a main of the repository's own that runs a framework's tests through a function of its own, or by a runner it names by no scope (using namespace doctest; Context run;): only one that calls RUN_ALL_TESTS, InitGoogleTest, InitGoogleMock or Boost's unit_test_main, or makes a doctest::Context or a Catch::Session, runs every test of its programs"),
            ("whole-programs", "which tests a fixture of a whole program (GoogleTest's Environment, Boost's global fixture) and a main that runs a framework's tests run around, where CMake's file API does not say which programs their file is built into - a build that has a compile_commands.json alone, a file in a shared or a module library, one no program holds, a program with a source clang could not read -, and those of what runs as any program starts: every test of the tree is chosen. Told by it, those of the programs the file is built into are, with those of each file clang does not read"),
            ("made-values", "whether making a value of a type runs code, where the file does not show the type: any type but C++'s own, its standard library's, a template's own parameter and an enumeration the file defines is taken to run it - another file's enumeration, and an alias of a pointer's type, too; and what an initializer runs without a call or a type's name in it - an operator, a conversion - is not seen"),
            ("abstract-classes", "that a class is abstract, where a pure virtual member of a base makes it so, or one a macro writes or an #if holds: it is taken as one values may be made of"),
            ("made-at-start", "what making a variable does as a program starts, where other files may name the variable - one that is neither static nor in an anonymous namespace, a type's static member, a header's: it runs for what names it alone"),
        ]);

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.CFamily(input.Text, cpp: true);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.Path.EndsWith(CFamilyReading.ListEnding, StringComparison.OrdinalIgnoreCase) && CFamilyReading.IsModuleDefinition(input.Text))
        {
            return new FileExtract([]) { Unread = "a module definition" };
        }

        return new CFamilyReading(Language, input.Path, input.Text, cpp: true) { Compared = input.Compared }.Read();
    }
}
