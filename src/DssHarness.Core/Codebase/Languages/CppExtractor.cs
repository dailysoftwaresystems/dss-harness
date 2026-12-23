namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// C++, through the structural scanner C is read by, with C++'s additions: namespaces, classes and their bases,
/// templates' brackets and raw strings - every namespace, type, member, function, prototype, alias, variable and macro
/// with its lines, signature and summary; <c>#include</c>s and <c>using</c>s as imports; each call a body makes by
/// its name and arity, with what its receiver is where the file says; the paths its code makes; and the tests a
/// framework's macros declare (<see cref="CFamilyTests"/>). A <c>.h</c> file is C++'s where its code holds a
/// mark of it (<see cref="CFamilyReading.HasCppMark"/>) and C's otherwise.
/// </summary>
public sealed class CppExtractor : ICodeGraphExtractor
{
    /// <inheritdoc/>
    public string Language => "cpp";

    /// <inheritdoc/>
    public int Version => 7;

    /// <inheritdoc/>
    public IReadOnlyList<string> SharesNamesWith { get; } = ["c"];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new(
        [],
        [
            new(".cc"), new(".cpp"), new(".cxx"), new(".hpp"), new(".hh"), new(".hxx"), new(".ipp"), new(".inl"),
            new(".h", CFamilyReading.HasCppMark),
        ]);

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = [];

    /// <inheritdoc/>
    public bool DefinesByProgram => true;

    /// <inheritdoc/>
    public bool DefinesForItsProgram(ExtractNode node) => CFamilyReading.IsDefinition(node);

    /// <inheritdoc/>
    public bool GivesWay(ExtractNode node) => CFamilyReading.GivesWay(node);

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "C++ (.cc, .cpp, .cxx, .hpp, .hh, .hxx, .ipp, .inl, and .h with a mark of C++), through the structural scanner C is read by: every namespace, class, member, function, prototype, alias, variable and macro with its signature, summary and body; #includes and usings; base lists and overrides; each call with what its receiver is where the file says; each member a member reads or writes without calling it, and each string literal the file holds - a prefixed one's and a raw one's too, a user-defined literal's suffix no name it reads, a character constant none - by its value as the compiler reads its escapes, its line and the node it is written in; the paths its code makes - texts side by side, a macro's name among them, or joined by +, the paths of std::filesystem and Boost joined by / and /= with what their members and calls give of them, __FILE__ and the folders above it, the folder a directory iterator, opendir, scandir, ftw or nftw lists, and the pattern glob, FindFirstFile or _findfirst looks for; what an #embed takes in; each test a macro of GoogleTest, Catch2, doctest or Boost.Test declares or registers, by the suites and the name its runner lists it by, with its body, its fixture and its suites, and - linked by its suite's name, whatever files they are in - what INSTANTIATE_TEST_SUITE_P and its like give it; a class with a pure virtual member of its own, of which no value is made; what runs as a value is made or ends - a constructor, a destructor, what GoogleTest runs around a fixture's tests, and a field its type makes a value of, as a pointer's, a reference's, a smart pointer's, a std::function's and that of a container, an optional or a thread given nothing do not, or whose initializer calls or makes something; the main a program begins at; and what runs as it starts - a function an attribute says is run so, a fixture of the whole program, and a variable of its file's alone, made as such a field is, that nothing else in the file names, a macro's text among it",
        [
            new CodeGraphLimit("macros-templates", "macros expanded and templates instantiated: a declaration a macro writes is not seen; a macro standing in the place of one or between its specifiers and the rest of it, a call of what a macro's parameter stands for, and a call of a function-like macro - one the file defines, or one named in capitals as macros are - are marked dynamic, the last still linked to the macro by its name") { Signs = [CFamilyReading.UnexpandedMacro] },
            new CodeGraphLimit("if-branches", "which branch of an #if is taken: every branch is read, so a function defined under each of two conditions is two nodes of one name, each marked conditional - a function, a type, a namespace or a linkage block whose head is written under each and whose body is one is read by its first head, the heads the other branches write none of its body, and a bracket one branch leaves open and no other does is read as holding nothing, marked dynamic; a test suite begun under each of two conditions is read as one in the other") { Signs = [CFamilyReading.OpenBranch] },
            new CodeGraphLimit("overloads", "overloads chosen by their arguments' types: a call is bound by its name and arity, the type of a receiver where the file declares it - exact where the file's anonymous namespace or its static names hold it, at most unique by name alone; argument-dependent lookup") { Signs = [CodeGraphLimit.Candidates] },
            new CodeGraphLimit("auto-values", "the type of a value auto is given by a call, and a call on it: bound by its name alone") { Signs = [CodeGraphLimit.Candidates] },
            new CodeGraphLimit("pointer-calls", "a call through a function pointer the file shows as one - a variable, a parameter, a field of a type the file defines - a std::function, an element or a pointer to a member: marked dynamic, and not linked; one through a field of a type another file defines is linked to the field") { Signs = [CFamilyReading.PointerCall] },
            new CodeGraphLimit("ambiguous-includes", "which file an #include names where several of the tree end so: beside the including file first, else each of them, as candidates") { Signs = [CodeGraphLimit.CandidateImports] },
            ("header-statics", "which includer's copy a header's static name or anonymous namespace is: a header's, as its macros, are the repository's"),
            ("c-headers", "a header with no mark of C++ is C's: a C++ file's definition of what it declares is a node of its own, which no declares edge reaches from it"),
            ("macro-names", "a macro named outside the code of a node - by a condition (#if, #ifdef, #elif) or an #undef, among a declaration's specifiers, as its type: no edge reaches the macro from there, as one does from where code uses or calls it by its name; what a changed macro may affect is all its file does, and with it all each file that includes it does"),
            ("computed-paths", "a path's names that code computes - that it formats (std::format, snprintf with \"%s/data/%d.json\"), appends with append or replaces with a path's replace_filename, or takes from std::source_location or a macro the file or its build defines: a value that is not seen is any text, so a path is followed by the names beside it, and one no name of which is written whole is not followed; in a larger expression a text in braces (fs::path{\"a\"} / \"b\") is a path of its own"),
            ("folder-words", "a folder named by one word given to any other call - fs::copy(\"data\", target), a constructor's initializer: without a separator a word names a folder only where code joins it to more, lists it, or makes a path of the filesystem library of it"),
            ("other-patterns", "a pattern given to any call but glob, FindFirstFile and _findfirst, and a folder listed by any but a directory iterator of the filesystem library, opendir, scandir, ftw and nftw: each is a string as any other"),
            ("asm-files", "a file inline assembly takes in (.incbin)"),
            ("own-test-macros", "a test a macro of the project's own declares, or of another framework (CppUTest's TEST_GROUP): the macro is one as any other, not expanded - but TEST(suite, name) with a body, which other frameworks write too, is a test whoever has it, and GoogleTest's only where the file includes its header or GoogleMock's, or writes a name that is GoogleTest's alone (TEST_F, EXPECT_EQ); one the file defines itself is none; and a macro of the project's own whose text writes a framework's test - by a framework's macro it calls itself, or through another of the project's that does, any number of macros up - is what its uses are made of: each use of it where a declaration stands, with arguments and a body or without (MY_TEST(Cart, adds) { ... }, STACK_TESTS(VectorTest)), in its own file or another, is a test by names code makes, its body its code, reached by a change of the macro through what the file includes as by one of its own file - not expanded, so which names it runs by is not told - and a macro with no such use the link finds a test itself; any other such use of a macro another file defines is a node of its own, its body its code, marked as not read, for what it declares is not told: a change of it is said so, and a change that only reaches it is not"),
            ("catch2-or-doctest", "whether a TEST_CASE or a SCENARIO is Catch2's or doctest's, in a file that includes the header of neither - one of its own may - that writes no name only one of them has, and that gives the test neither tags nor decorators: both are said, and no name of a SCENARIO, before whose text each prints one of its own"),
            ("made-test-names", "a test's name, a suite's or a tag that code makes - a macro's text, a constant: none is said, nor the suite code adds a test to that Boost registers (BOOST_TEST_CASE), but where that is the master suite, nor what names a case of a test that has several"),
            ("boost-master-suite", "the name of Boost's master suite (BOOST_TEST_MODULE), which its reports may print first: a test's suites begin with the first the code declares, as --run_test takes them"),
            ("suites-of-one-name", "which program's tests what INSTANTIATE_TEST_SUITE_P and its like give is for, where several write a suite of one name: it is linked to every test of a suite of that name"),
            ("mains-given", "a program whose main a library or a macro gives (gtest_main, Catch2's, doctest's, Boost.Test's): it begins at no node of the repository; and a main of the repository's own that runs a framework's tests through a function of its own, or by a runner it names by no scope (using namespace doctest; Context run;): only one that calls RUN_ALL_TESTS, InitGoogleTest, InitGoogleMock or Boost's unit_test_main, or makes a doctest::Context or a Catch::Session, runs every test of its project"),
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
        return new CFamilyReading(Language, input.Path, input.Text, cpp: true).Read();
    }
}
