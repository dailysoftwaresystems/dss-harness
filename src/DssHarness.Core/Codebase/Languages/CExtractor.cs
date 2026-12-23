namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// C, through the structural scanner: every function, prototype, <c>struct</c>, <c>union</c>, <c>enum</c>, <c>typedef</c>,
/// variable and macro with its lines, signature and summary; <c>#include</c>s as imports; each call a body makes by
/// its name and arity; and the paths its code makes. A <c>.h</c> file is C's where its code holds no mark of C++ - C++'s content test says the
/// opposite of this one, so exactly one says yes.
/// </summary>
public sealed class CExtractor : ICodeGraphExtractor
{
    /// <inheritdoc/>
    public string Language => "c";

    /// <inheritdoc/>
    public int Version => 5;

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
    public bool DefinesForItsProgram(ExtractNode node) => CFamilyReading.IsDefinition(node);

    /// <inheritdoc/>
    public bool GivesWay(ExtractNode node) => CFamilyReading.GivesWay(node);

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "C (.c, and .h with no mark of C++), through a structural scanner of the tool's own: every function (one defined in the old style too, its parameters declared after their list), prototype, struct, union, enum, typedef, variable and macro with its signature, summary and body; #includes; each call by its name and arity; each member a member reads or writes without calling it, and each string literal the file holds - a prefixed one's and a raw one's too, as GCC's GNU dialects read one, a character constant none - by its value as the compiler reads its escapes, its line and the node it is written in; the paths its code makes - texts side by side, a macro's name among them, __FILE__ and the dirname of it, what realpath gives, the folder opendir, scandir, ftw or nftw lists, and the pattern glob, FindFirstFile or _findfirst looks for; what an #embed takes in; and the main a program begins at, and a function an attribute has run as it is loaded or unloaded",
        [
            new CodeGraphLimit("macros", "macros expanded: a declaration a macro writes is not seen; a macro standing in the place of one or between its specifiers and the rest of it, a call of what a macro's parameter stands for, and a call of a function-like macro - one the file defines, or one named in capitals as macros are - are marked dynamic, the last still linked to the macro by its name") { Signs = [CFamilyReading.UnexpandedMacro] },
            new CodeGraphLimit("if-branches", "which branch of an #if is taken: every branch is read, so a function defined under each of two conditions is two nodes of one name, each marked conditional - a function or a type whose head is written under each and whose body is one is read by its first head, the heads the other branches write none of its body, and a bracket one branch leaves open and no other does is read as holding nothing, marked dynamic") { Signs = [CFamilyReading.OpenBranch] },
            new CodeGraphLimit("pointer-calls", "a call through a member, which C makes through a function pointer, through an element, and through a function pointer the file shows as one: marked dynamic, and not linked - one whose pointer type a typedef names is linked by its name") { Signs = [CFamilyReading.PointerCall] },
            new CodeGraphLimit("ambiguous-includes", "which file an #include names where several of the tree end so: beside the including file first, else each of them, as candidates") { Signs = [CodeGraphLimit.CandidateImports] },
            new CodeGraphLimit("untyped-calls", "types: a call is bound by its name and arity - exact where its own file declares the name static, at most unique otherwise") { Signs = [CodeGraphLimit.Candidates] },
            ("header-statics", "which includer's copy a header's static name is: a header's static names, as its macros, are the repository's, so two headers' of one name are one"),
            ("c-headers", "a header with no mark of C++ is C's: a C++ file's definition of what it declares is a node of its own, which no declares edge reaches from it"),
            ("macro-names", "a macro named outside the code of a node - by a condition (#if, #ifdef, #elif) or an #undef, among a declaration's specifiers, as its type: no edge reaches the macro from there, as one does from where code uses or calls it by its name; what a changed macro may affect is all its file does, and with it all each file that includes it does"),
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
        return new CFamilyReading(Language, input.Path, input.Text, cpp: false).Read();
    }
}
