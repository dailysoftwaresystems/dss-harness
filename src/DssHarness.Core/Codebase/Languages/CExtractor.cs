namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// C, through the structural scanner: every function, prototype, <c>struct</c>, <c>union</c>, <c>enum</c>, <c>typedef</c>,
/// variable and macro with its lines, signature and summary; <c>#include</c>s as imports; its strings; and the paths its code
/// makes. What it calls and names is clang's to say (<see cref="ClangResolver"/>). A <c>.h</c> file is C's where its code holds no mark of C++ - C++'s content test says the
/// opposite of this one, so exactly one says yes.
/// </summary>
public sealed class CExtractor : ICodeGraphExtractor
{
    /// <inheritdoc/>
    public string Language => "c";

    /// <inheritdoc/>
    public int Version => 10;

    /// <inheritdoc/>
    public IReadOnlyList<string> SharesNamesWith { get; } = ["cpp"];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new([], [new(".c"), new(".h", probe => !CFamilyReading.HasCppMark(probe))]);

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = [];

    /// <inheritdoc/>
    public bool DefinesByProgram => true;

    /// <inheritdoc/>
    public bool IncludesText => true;

    /// <inheritdoc/>
    public bool SaysEachMaking => true;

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
        "C (.c, and .h with no mark of C++), through a structural scanner of the tool's own: every function (one defined in the old style too, its parameters declared after their list), prototype, struct, union, enum, typedef, variable and macro with its signature, summary and body; #includes; each string literal the file holds - a prefixed one's and a raw one's too, as GCC's GNU dialects read one, a character constant none - by its value as the compiler reads its escapes, its line and the node it is written in; the paths its code makes - texts side by side, a macro's name among them, __FILE__ and the dirname of it, what realpath gives, the folder opendir, scandir, ftw or nftw lists, and the pattern glob, FindFirstFile or _findfirst looks for; what an #embed takes in; and the main a program begins at, and a function an attribute has run as it is loaded or unloaded",
        [
            new CodeGraphLimit("macros", "the declarations a macro writes: none is a node, and a macro standing in the place of a declaration or between its specifiers and the rest of it is marked dynamic; what a macro writes calls and names is linked where the macro is used, as clang expands it there, and a macro's own text to the macros it names alone") { Signs = [CFamilyReading.UnexpandedMacro], StandsAlone = true },
            new CodeGraphLimit("unbound-files", "a file no build under the tree compiles, and one clang finds an error in: bound to nothing, marked with why, and where a change comes to one clang refused, every test of each file that includes it runs. One this machine could not have read - an option this tool does not know to be safe to hand clang, headers made for another clang, a clang older than " + ClangLibrary.OldestText + ", a child that gave no answer - is what its project lacks, and every test of it runs") { Signs = [CodeGraphResolverMarks.Unbound] },
            new CodeGraphLimit("partly-bound-files", "a file some compile of which clang refuses while another binds it, and each file while a build does not say how it compiles its own: bound as those that are read bind it, marked with why") { Signs = [CodeGraphResolverMarks.PartlyBound] },
            new CodeGraphLimit("macro-uses", "a macro that may be used where nothing says: one a header outside the graph names, as a system's or a package's reads what a tree defines for it, and one whose name a macro may join of words (LEVEL_##name): marked at its line, linked to the uses that are told, and a change of it chooses every test of what includes its file, as one of a macro no compile uses does") { Signs = [CodeGraphResolverMarks.UsesUntold] },
            new CodeGraphLimit("character-sets", "a file that is neither UTF-8 nor UTF-16 by its mark is read in the one character set the builds of its tree name (/source-charset:, -finput-charset=), and not read where none is named, or several, which it says; one that is UTF-8 though its build names another is read as UTF-8, marked at its first line, for what is not ASCII in it may be other characters to the build") { Signs = [CodeGraphResolverMarks.OtherCharset] },
            new CodeGraphLimit("unplaced-declarations", "a name clang binds to a declaration the structural scanner made no node of - one a macro writes among them: not linked, marked at its line naming the file") { Signs = [CodeGraphResolverMarks.Unplaced] },
            new CodeGraphLimit("dependent-names", "a call through a value - a function pointer, a member that holds one, an element: not linked, marked at its line") { Signs = [ClangMarks.Dependent] },
            ("undeclared-builtins", "a call of a function of the compiler's own that a runtime may define itself (__clear_cache), in a source that sees no declaration of it: it leads out of the repository, unmarked, where another file defines it too"),
            new CodeGraphLimit("several-programs", "which body runs where several programs of the tree define one function, each its own, and a file is built into none of them: each, as candidates") { Signs = [CodeGraphLimit.Candidates] },
            new CodeGraphLimit("if-branches", "which branch of an #if is taken: every branch is read, so a function defined under each of two conditions is two nodes of one name, each marked conditional - a function or a type whose head is written under each and whose body is one is read by its first head, the heads the other branches write none of its body, and a bracket one branch leaves open and no other does is read as holding nothing, marked dynamic; what a branch no build takes calls and names is bound to nothing") { Signs = [CFamilyReading.OpenBranch] },
            new CodeGraphLimit("ambiguous-includes", "which file an #include names where several of the tree end so: beside the including file first, else each of them, as candidates") { Signs = [CodeGraphLimit.CandidateImports] },
            ("header-statics", "which includer's copy a header's static name is: a header's static names, as its macros, are the repository's, so two headers' of one name are one"),
            ("computed-paths", "a path's names that code computes - that it formats (snprintf with \"%s/data/%d.json\"), copies or appends (strcat), or takes from a macro the file or its build defines: a value that is not seen is any text, so a path is followed by the names beside it, and one no name of which is written whole is not followed"),
            ("folder-words", "a folder named by one word given to any other call: without a separator a word names a folder only where code joins it to more or lists it"),
            ("other-patterns", "a pattern given to any call but glob, FindFirstFile and _findfirst, and a folder listed by any but opendir, scandir, ftw and nftw: each is a string as any other"),
            ("asm-files", "a file inline assembly takes in (.incbin)"),
            ("c-tests", "the tests of C's frameworks - Unity, CMocka, Check, minunit: none is marked as one, and each is part of a program, which its main tells"),
        ]);

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.CFamily(input.Text, cpp: false);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new CFamilyReading(Language, input.Path, input.Text, cpp: false) { Compared = input.Compared }.Read();
    }
}
