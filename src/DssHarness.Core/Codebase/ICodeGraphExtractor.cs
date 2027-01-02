namespace DssHarness.Core.Codebase;

/// <summary>
/// The one contract everything that reads a file's contents for the codebase graph implements: a language, an outline of
/// a kind of file, or the listing of a file no other reads. The rest of the graph - the store, the sync, the linker, the
/// step, help and the validator - knows no language by name, so a new language is one class and its tests.
/// </summary>
/// <remarks>
/// <para>
/// An implementation is registered by being written: <see cref="CodeGraphExtractors.Implementations"/> finds every
/// concrete type of the core that implements this, in one scan, and the registry refuses two that would claim one file
/// without a test to tell them apart (<see cref="CodeGraphExtractors"/>). It is made with no argument, since it reads
/// nothing but what it is given.
/// </para>
/// <para>
/// Its test class derives from the contract's test kit, which holds it to purity and determinism, a sound model,
/// tolerance, its claims, its stored extracts under its version, and the edges its fixtures name through the one linker.
/// </para>
/// </remarks>
public interface ICodeGraphExtractor
{
    /// <summary>
    /// The implementation's name: a node id's prefix, a value <c>codebaseGraph.languages</c> may hold, and the name of its
    /// extracts on disk. Lower-case letters and digits, beginning with a letter; unique in the registry.
    /// </summary>
    string Language { get; }

    /// <summary>
    /// A positive integer, raised whenever what the implementation answers for some file changes: part of every extract's
    /// name, so raising it extracts again the files it reads - and reads again every file a content test decides, and every
    /// one its claimants left ambiguous, since a new version may decide them otherwise - and no other.
    /// </summary>
    int Version { get; }

    /// <summary>What files it reads.</summary>
    CodeGraphClaims Claims { get; }

    /// <summary>
    /// Whether it outlines its files - their parts, for an agent to be served one - rather than reading a language's
    /// declarations: a file it reads is <c>outlined</c>, not <c>parsed</c>.
    /// </summary>
    bool Outlines { get; }

    /// <summary>
    /// Whether the file at <paramref name="path"/> may be generated code (<see cref="FileExtract.Generated"/>), as its name and its text tell with no
    /// reading of what it declares: never false of one whose extract would say it is. A file that may not, of a language whose resolver reads each
    /// itself (<see cref="ICodeGraphResolver.ReadsEach"/>), is read once, by the resolver.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    /// <param name="text">Its text.</param>
    bool MayBeGenerated(string path, CodeText text) => true;

    /// <summary>
    /// Of a file that is a project of its own though it is code - an app of one file its toolchain builds as it stands -, the digest of what of it says how it is built, so its resolver asks of its
    /// build again as that moves and not as its code does; <see langword="null"/> of every other file.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    /// <param name="text">Its text.</param>
    string? AppOf(string path, CodeText text) => null;

    /// <summary>
    /// The implementations, by name, whose projects build its files by standing above them: of each, the nearest above a
    /// file is the file's. Empty where no implementation reads what builds its files, which are then of the projects that
    /// take them in alone; <see langword="null"/> where a file it reads may be any project's, as data may.
    /// </summary>
    IReadOnlyList<string>? BuiltBy => null;

    /// <summary>
    /// The test framework (<see cref="CodeTestFrameworks"/>) a project of its files has by naming the package
    /// <paramref name="package"/> among those it is built on, for a test its own file does not say the framework of;
    /// <see langword="null"/> where it is none's.
    /// </summary>
    /// <param name="package">The package, as a project names it.</param>
    string? FrameworkOf(string package) => null;

    /// <summary>
    /// What every spelling of a project's name comes to in a kind of project it reads, so two that are one name to its tools are found alike;
    /// <see langword="null"/> where <paramref name="name"/>, as a project file names another, is a value a build computes, which names none by itself.
    /// </summary>
    /// <param name="name">A project's name, or how a project file names another.</param>
    string? ProjectKey(string name) => name;

    /// <summary>
    /// The language of the code a project file it reads builds, as a reader says it, where no implementation reads that code - F#'s, Visual Basic's:
    /// the graph sees what the project is built on and what is built on it, and nothing of what its code does with either. <see langword="null"/> for any other file.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    string? UnreadLanguageOf(string path) => null;

    /// <summary>
    /// How the names of the files end that the project a project file of a language no implementation reads (<see cref="UnreadLanguageOf"/>) declares is built of for standing below it, no item of its
    /// own naming them. Any other file is one it is built of only where an item of it says so. None for any other file.
    /// </summary>
    /// <param name="path">The project file's path, relative to the tree with forward separators.</param>
    IReadOnlyList<string> UnreadFilesOf(string path) => [];

    /// <summary>
    /// Each file of its language a change took out that a build may have compiled though no project file says so, with why that is not known, to follow the file: said by the implementation whose files projects take in by items
    /// no file tells whole. None of a language whose files say themselves what they are built with.
    /// </summary>
    /// <param name="taken">What the change took out, and the tree without it.</param>
    IEnumerable<(string Path, string Why)> CompiledByNone(CodeFilesTakenOut taken) => [];

    /// <summary>
    /// Whether a project of its language may build the file at a path of the tree that leads to a file by a link, where none the graph holds builds it there: any may, but where the implementation can tell of
    /// the project files that none does, so the file is built by the projects of its own path alone.
    /// </summary>
    /// <param name="tree">The tree, whose files hold none at such a path.</param>
    Func<string, bool> MayTakeIn(CodeFilesStanding tree) => _ => true;

    /// <summary>Whether the file at <paramref name="path"/>, no project's own, says by its items what files each project that imports it takes in.</summary>
    /// <param name="path">The path of a file it reads.</param>
    bool SaysWhatProjectsTakeIn(string path) => false;

    /// <summary>The files beside a project file it reads, by name, whose code may say what the project is built on, which no reading of it tells.</summary>
    IReadOnlyList<string> ProjectsSaidBeside => [];

    /// <summary>
    /// The other implementations, by name, whose declarations the code of a file it reads names by a name alone as it names
    /// its own - the languages of one module system or one compiler: a name nothing binds otherwise links to a declaration of
    /// its own language or of one of these, either side saying so, never of another language, which names it in other code.
    /// Empty where its code names its own language's alone.
    /// </summary>
    IReadOnlyList<string> SharesNamesWith => [];

    /// <summary>
    /// The other implementations, by name, by whose reading of a name it reads one the file at <paramref name="path"/> writes
    /// - a project file's <c>Using</c> item, read as C# reads a using directive's name (<see cref="CodeFileInput.Names"/>): a
    /// tree whose own toolchain reads that language reads these names of that file with it
    /// (<see cref="ICodeGraphResolver.ReadingAsync"/>), and asks it for no other file of the implementation's. Said of each file
    /// by its kind, so a file of a kind that writes no such name - an XML data file, a solution - asks no toolchain. Empty where
    /// the file is read by no name of another's reading.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    IReadOnlyList<string> NamesReadBy(string path) => [];

    /// <summary>
    /// The names its code writes the language's root type by - the type every value is of, whatever else it is: C#'s
    /// <c>object</c>, JavaScript's and Dart's <c>Object</c> - so a member declared to extend one of them
    /// (<see cref="ExtractNode.Extends"/>) is reached from a value of any type, the repository's or not, by its name. Empty
    /// where its language has none a member extends.
    /// </summary>
    IReadOnlyList<string> RootTypes => [];

    /// <summary>
    /// The names its code writes the types the language itself gives by - its keywords' types, and what its own operators
    /// give, a C# <c>typeof</c>'s - which no code of a project declares, a generator's among it: a value of one is of a type of
    /// none of the repository's files whatever its projects build. Empty where it says none so.
    /// </summary>
    IReadOnlyList<string> BuiltInTypes => [];

    /// <summary>
    /// Each reference of <paramref name="extract"/>, one it read, to a declaration outside the repository, with the qualified name of that, its
    /// places parted by dots: as its resolver bound it (<see cref="CodeGraphOutside"/>), every overload of a member and every constructor of a type
    /// one name; or, where no resolver bound the file, as the file's imports name it, but one that names a file of the tree; and each call
    /// of a function the language itself gives, where the file says it (<see cref="FileExtract.BuiltInCalls"/>). What
    /// an answer shows of what the repository uses of others' code; it makes no edge. None where it says none.
    /// </summary>
    /// <param name="extract">A file's extract.</param>
    /// <param name="imported">The files of the tree its imports name, relative to it, by the line each is written on.</param>
    IEnumerable<CodeOutsideNaming> OutsideNamesOf(FileExtract extract, ILookup<int, string> imported) => [];

    /// <summary>
    /// Whether its code binds a name only to what its project's compilation holds - the code of the project that builds the
    /// file and of the projects that one references, at any remove, as the compiler sees them (C#'s): a name it writes reaches
    /// no declaration of a file of its kind no such project builds (<see cref="CodeProjectsSeen"/>). False where a name may
    /// reach any file, as a script's or a module's does.
    /// </summary>
    bool BindsInProject => false;

    /// <summary>
    /// The build unit the declaration <paramref name="id"/> of a file it reads is of - C#'s assembly, which its resolver's
    /// binding names what a file declares under (<see cref="CodeFileInput.Units"/>) - so a name a file read under build units
    /// writes reaches only the declarations of the units that file sees (<see cref="FileExtract.Sees"/>). Null where the
    /// declaration is of none: one a file no build binds declares, a namespace, which no unit owns, and every declaration of an
    /// implementation whose binding names none under a unit.
    /// </summary>
    /// <param name="id">The declaration's id.</param>
    string? UnitOf(string id) => null;

    /// <summary>
    /// The language whose compiler binds what its files declare, where that is another than its own: a file of it that a build
    /// compiles names its declarations as that language's do, so a type a file of each declares a part of is one node - a Razor
    /// component and its C#. Null where its files' declarations are named by its own name alone.
    /// </summary>
    string? CompiledTo => null;

    /// <summary>
    /// Whether a declaration its code keeps private is named only from code written in what holds it - a type, each part of it
    /// where it is declared in parts, and the types nested in it at any depth - as C# keeps a private member to its type's
    /// text: no other code reaches it by any name. False where private is a convention, or keeps a name to a file or a module.
    /// </summary>
    bool PrivateToType => false;

    /// <summary>
    /// Whether what a file of its kind imports it only links to - a document's links, which a reader follows by choice - so
    /// that what reads the file reads its own text alone, and a change of a file it links to is none of its own: it reaches
    /// what follows the link, which reads that file itself, and never what reads the linking one. False where an import
    /// takes the imported file's text or code in, as code's and a page's scripts do.
    /// </summary>
    bool LinksAlone => false;

    /// <summary>
    /// Whether what gives a variable of a file's top its first value, and a type's own body, runs as the file is loaded, as JavaScript's and Python's do; false where that is
    /// worked out once something asks for it, as Dart's, or by what builds the code.
    /// </summary>
    bool BodiesRun => false;

    /// <summary>
    /// Whether giving <paramref name="variable"/> another value may meet the one it had, so that what only gives it one may do otherwise by that: a value that runs code of its own
    /// as nothing holds it any more, or a variable that is given one but once.
    /// </summary>
    /// <param name="variable">A variable of a file it read.</param>
    bool GivingMeets(ExtractNode variable) => false;

    /// <summary>
    /// Whether its language's names that no scope holds are a program's own (<see cref="DefinesForItsProgram"/>), as C's linker
    /// binds them: two files of a tree may each define one, for two programs. False where a name is one thing in the tree.
    /// </summary>
    bool DefinesByProgram => false;

    /// <summary>
    /// Whether its resolver links each place that makes a value to the constructor it runs, whatever words ask for the value - a library's template, a field, a base - so that code that names a type
    /// otherwise runs none of its constructors. False where a place may make one and say none, as a container handed a type does.
    /// </summary>
    bool SaysEachMaking => false;

    /// <summary>
    /// Whether code of its language may run <paramref name="node"/> and write no name of it: an operator, what ends a value, what a loop, a <c>with</c> or an index calls. A file bound to nothing that
    /// writes no such name may yet run it, which an answer about its callers says (<see cref="CodebaseGraphNotBound"/>).
    /// </summary>
    /// <param name="node">A declaration of its language.</param>
    bool RunsUnnamed(ExtractNode node) => false;

    /// <summary>Whether what a file of its language includes is text, put where the include stands: within a function's body, a table or an enumeration too.</summary>
    bool IncludesText => false;

    /// <summary>Whether the file at <paramref name="path"/> is, by its name, a list others include for its text, each to make what it will of it, and no code of its own.</summary>
    /// <param name="path">The file, relative to the tree with forward separators.</param>
    bool IsListOfText(string path) => false;

    /// <summary>
    /// Whether <paramref name="node"/> is a definition a program holds one of, of its name: what a reference of that name is
    /// bound to by the file it is in where that file holds one, and else by the program it is built into - never what only
    /// declares the name, nor what an include brings in, as a macro.
    /// </summary>
    /// <param name="node">A declaration of a file it read.</param>
    bool DefinesForItsProgram(ExtractNode node) => false;

    /// <summary>
    /// Whether a reference beside <paramref name="node"/>, a definition of its file (<see cref="DefinesForItsProgram"/>), may
    /// be bound to one of another file: a weak one, which a program's other takes the place of, or one a condition may leave out.
    /// </summary>
    /// <param name="node">A definition.</param>
    bool GivesWay(ExtractNode node) => false;

    /// <summary>
    /// Whether a value of some type may lie by <paramref name="named"/> (<see cref="LiesBy"/>), or a constant of an enumeration be counted from one that names it
    /// (<see cref="ExtractNode.CountsOn"/>): asked of a changed declaration alone, before the file of anything that names it is read, which is read for one of which this is so.
    /// </summary>
    /// <param name="named">A declaration.</param>
    bool LaysOut(ExtractNode named) => false;

    /// <summary>
    /// Whether a value of its type lies otherwise in memory where <paramref name="named"/> does or is another,
    /// for its field <paramref name="field"/> names that: the field's type, held by its value and by no pointer to it, or what a bound, a width or an alignment is of.
    /// Where the field's own text does not tell, it does.
    /// </summary>
    /// <param name="field">A member of a type.</param>
    /// <param name="named">What the field names: a type, a constant, a macro, a function.</param>
    /// <param name="isBound">Whether the compiler bound the field's file and says what a type's fields lie by (<see cref="SaysMeasures"/>): then not what a template is given, of which the text tells nothing.</param>
    bool LiesBy(ExtractNode field, ExtractNode named, bool isBound = false) => false;

    /// <summary>Whether code may ask how a value of <paramref name="type"/> lies in memory, by this part of its declaration: asked once a type, before any field of it (<see cref="LiesBy"/>).</summary>
    /// <param name="type">A type, as the file declares it.</param>
    /// <param name="file">What it read of the file.</param>
    bool IsLaidOut(ExtractNode type, FileExtract file) => true;

    /// <summary>
    /// The names of which one may be that of a type whose definition is written within <paramref name="node"/>, a field or another name of a type - <c>struct In { ... } in;</c> -, which
    /// no compiler says the declaration names: each word that may be the type's or a mark's beside it. None where it is written with none, or only points to it.
    /// </summary>
    /// <param name="node">A declaration of a file it read.</param>
    IReadOnlyList<string> TypesWrittenIn(ExtractNode node) => [];

    /// <summary>Whether the compiler that binds its files says what goes by the layout of a type (<see cref="CodeEdgeKinds.Measures"/>), so that nothing else of a file it bound does.</summary>
    bool SaysMeasures => false;

    /// <summary>
    /// How its language compares the names the file at <paramref name="path"/> declares (<see cref="NameCase"/>): each as it
    /// is written, but the kinds of declaration it compares by a fold, as PHP does a class's, a function's and a method's name by
    /// the letters A to Z alone in any case, and MSBuild a property's without regard to case, which the XML reading makes of a
    /// <c>.props</c> or a <c>.targets</c> alone - what a written name names among a file's declarations, which declarations the
    /// link finds a key by, and what a text of its file is searched for, compare it by. The fallback's is that of the language of code no implementation reads that the file's
    /// name says, or, where its name says none, its first line says runs it - never a snapshot's, which is data - where <paramref name="text"/> is given.
    /// </summary>
    /// <param name="path">The file, relative to the tree's root.</param>
    /// <param name="text">The file's text, its first line read for what runs it where a reading decides by it; null where it is not read.</param>
    NameCase NameCaseOf(string path, CodeText? text = null) => NameCase.Exact;

    /// <summary>
    /// The name it gives a constructor its source calls by its type's name alone - Dart's unnamed one, <c>new</c>, written
    /// <c>Cart(</c> and <c>Cart.new</c> - or null where its language has none: a member of that name in any other language is
    /// written by its own name, and what a text of its file is searched for reads it so (<see cref="GraphSitesSearch.OfFile(string, CodeText)"/>).
    /// </summary>
    string? UnnamedConstructor => null;

    /// <summary>
    /// How the names end of the snapshots of a test's output it reads as data, whatever their first line says - with a <c>*</c>
    /// where at least one character comes before - or none where it reads no such file: what help says no program runs, said
    /// without naming the implementation (<see cref="CodeGraphExtractors.Snapshots"/>).
    /// </summary>
    IReadOnlyList<string> Snapshots => [];

    /// <summary>
    /// The kinds of settings it reads a file with (<see cref="FileSettings"/>), each of every configuration above the file that
    /// gives the kind a run may take, and of every one of the tree's besides (<see cref="CodeGraphSettings"/>,
    /// <see cref="FileSettings.Anywhere"/>): pytest's naming, of what its tests are, for Python. Empty where it reads a file by
    /// its path and text alone.
    /// </summary>
    IReadOnlyList<string> Takes => [];

    /// <summary>
    /// The kinds of settings a file it reads may give the files below it (<see cref="FileExtract.Gives"/>): what a graph read
    /// from its records looks at, those few files alone, to know the settings its files were read with. Empty where none does.
    /// </summary>
    IReadOnlyList<string> Gives => [];

    /// <summary>What it reads, and what it does not see, as <c>help codebase-graph-languages</c> says them for it.</summary>
    CodeGraphExtractorHelp Help { get; }

    /// <summary>
    /// The extract of one file. Pure: handed no file system, no process and no clock, it reads nothing but
    /// <paramref name="input"/> and answers alike for the same input every time; a file it cannot make sense of it
    /// answers as far as it can, never with an exception.
    /// </summary>
    /// <param name="input">The file's path, its decoded text and the settings it is read with.</param>
    FileExtract Extract(CodeFileInput input);

    /// <summary>Whether what a file of it declares is named by where the file stands, as a module's declarations are: moved to another path, the same code is named otherwise.</summary>
    bool NamesByPath => false;

    /// <summary>
    /// Whether an import of a module runs it as the file that makes it is loaded, and is written as one that binds a name is: one
    /// whose name nothing of the file uses is made for that, so it is the file's own code (<see cref="CodeImportedNames.Run"/>). One of
    /// a name the module holds is not, used or not: what the module does as it is run is run time's, and no reference says it.
    /// </summary>
    bool ImportsRun => false;

    /// <summary>
    /// Whether the types its code writes are gone as it runs, as TypeScript's are: a <c>references</c> edge from a file of it to a
    /// type, and an <c>implements</c> one, run nothing of the type and choose no test, so where its code keeps one its reader
    /// says a <c>uses</c> of it too.
    /// </summary>
    bool ErasesTypes => false;

    /// <summary>
    /// Whether its compiler makes code that runs of what an interface or an alias its code is given declares, as Vue's does of a component's
    /// props: its reader says a <c>uses</c> of each such type, and a change of a member of one is a change of what is made.
    /// </summary>
    bool CompilesTypes => false;

    /// <summary>Whether a file of it is documentation: what a person reads, with no code of its own.</summary>
    bool Documents => false;

    /// <summary>
    /// The file's code as its own reader's tokens, in their order: what a change of it is told by
    /// (<see cref="CodebaseCodeChanges"/>), so a comment and white space, which are none, are no change; nor is a statement that
    /// only binds names, which its references tell. Beside them, each marked so (<see cref="CodeToken.Beside"/>), what the file
    /// says beside its code. Null where its extract tells each declaration's own code itself
    /// (<see cref="FileExtract.Codes"/>); each line as it is, of a file read by no tokens, which is no code.
    /// </summary>
    /// <param name="input">The file.</param>
    IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Lines(input.Text);
    }
}

/// <summary>One file given to an implementation to extract.</summary>
/// <param name="Path">The file's path, relative to the tree's root with forward separators.</param>
/// <param name="Text">
/// The file's text, decoded by the core and read by position (<see cref="CodeText"/>): never one string of the whole file,
/// so what an implementation holds of a file is what it keeps of it, whatever the file's size.
/// </param>
public sealed record CodeFileInput(string Path, CodeText Text)
{
    /// <summary>
    /// The settings it is read with: of each kind its implementation takes (<see cref="ICodeGraphExtractor.Takes"/>), those of
    /// every configuration above it a run may take, with every one of the tree's (<see cref="FileSettings.Anywhere"/>), where one
    /// of the tree sets anything (<see cref="CodeGraphSettings.For"/>); none - each tool's defaults - where none does. Part of
    /// what its extract is of (<see cref="CodeGraphIds.ExtractName"/>).
    /// </summary>
    public IReadOnlyList<FileSettings> Settings { get; init; } = [];

    /// <summary>
    /// The build units it is read under (<see cref="CodeGraphUnits"/>), where it is read beside a graph whose binding names its
    /// declarations under them - a side of a change a comparison reads: its implementation names what it declares as its
    /// resolver's binding names it under each, the readings of several joined; none where it is read as a sync reads it, by
    /// its names alone, its resolver naming it as it binds it. Part of what its extract is of (<see cref="CodeGraphIds.ExtractName"/>).
    /// </summary>
    public IReadOnlyList<string> Units { get; init; } = [];

    /// <summary>
    /// The whole name of the type its build compiles the file into, where the file's own text does not say it and its resolver
    /// tells it (<see cref="CodeGraphUnits.Type"/>); null where neither. Part of what its extract is of, as <see cref="Units"/> are.
    /// </summary>
    public string? Type { get; init; }

    /// <summary>
    /// Whether it is read as a side of a change, to be compared: each declaration's own code is told then too
    /// (<see cref="FileExtract.Codes"/>). No part of what its extract is of, for no record keeps it.
    /// </summary>
    public bool Compared { get; init; }

    /// <summary>
    /// The builds that compile it, where it is read to be compared and its code holds conditions a build decides, as the
    /// view of the side says (<see cref="FileExtract.Builds"/>): each declaration's own code is told of what each of them
    /// compiles. None where no build is known: told of a build that defines none of what the conditions name, and of one that
    /// defines all of it. No part of what its extract is of.
    /// </summary>
    public IReadOnlyList<ExtractBuild> Builds { get; init; } = [];

    /// <summary>
    /// The reader a name its file writes as a using directive's is read with, where its implementation reads such names by
    /// another's reading (<see cref="ICodeGraphExtractor.NamesReadBy"/>): the one of the reading of its tree
    /// (<see cref="CodeGraphReading.Names"/>), whose key its extract holds; null where it is read as no tree's - by the reader
    /// the tool holds.
    /// </summary>
    public IUsingNameReader? Names { get; init; }

    /// <summary>
    /// The file's lines, as every span of its extract counts them (<see cref="CodeFileText.Lines"/>): each read from the
    /// text when it is asked for (<see cref="CodeText.Lines"/>), so only the lines an implementation keeps are held.
    /// </summary>
    public IReadOnlyList<string> Lines => Text.Lines;
}

/// <summary>What files an implementation reads.</summary>
/// <param name="Names">Exact file names it claims, each with an optional content test.</param>
/// <param name="Extensions">Extensions it claims, each with its dot, with an optional content test.</param>
/// <param name="Fallback">Whether it reads every file no other implementation claims: one implementation of the registry, the listing.</param>
public sealed record CodeGraphClaims(IReadOnlyList<CodeGraphClaim> Names, IReadOnlyList<CodeGraphClaim> Extensions, bool Fallback = false)
{
    /// <summary>The claims of the fallback: no name, no extension.</summary>
    public static CodeGraphClaims OfFallback { get; } = new([], [], Fallback: true);

    /// <summary>Claims of the extensions <paramref name="extensions"/>, none with a content test.</summary>
    /// <param name="extensions">The extensions, each with its dot.</param>
    public static CodeGraphClaims OfExtensions(params string[] extensions)
        => new([], [.. extensions.Select(extension => new CodeGraphClaim(extension))]);
}

/// <summary>One file name or extension an implementation claims.</summary>
/// <param name="Value">The exact file name, or the extension with its dot; compared without regard to case.</param>
/// <param name="ContentTest">
/// A pure test of the file's decoded text, given whole and read by position (<see cref="CodeText"/>) only as far as the
/// test reads - a test defined by a format's start (a shebang, an XML prolog) stops there by its own grammar, and one that
/// looks for a mark finds it wherever the file holds it - which says whether it is this implementation's;
/// <see langword="null"/> where the claim needs none. Where two implementations claim one name or one extension, each must
/// give one, and the registry refuses them otherwise.
/// </param>
public sealed record CodeGraphClaim(string Value, Func<CodeText, bool>? ContentTest = null);

/// <summary>
/// What an implementation does not see: its short name, a clause the help prints after <c>does not see</c>, a line a person reads
/// before trusting an answer of the graph, and the signs by which a file shows the limit applies to it (<see cref="Signs"/>). A
/// <c>sites</c> answer names, on one line, each limit of the languages of its files that some file it shows gives the sign of, by its short name with
/// how many files give it, and says how many others the language has; <c>help codebase-graph-languages</c> says each in full under its name.
/// </summary>
/// <param name="Name">
/// Its short name, the one the help lists it under and a <c>sites</c> answer names it by: lower-case letters, digits and dashes,
/// beginning with a letter, one implementation's limits each named once (<see cref="IsName"/>).
/// </param>
/// <param name="Says">What it does not see: a clause with no final stop.</param>
public sealed record CodeGraphLimit(string Name, string Says)
{
    /// <summary>
    /// The sign of a file some of whose references the linker left candidates, however few, other than through an import of several
    /// places (<see cref="CandidateImports"/>) - a receiver's members by their name alone, each override of one
    /// (<see cref="CodeGraphLinked.Signs"/>).
    /// </summary>
    public const string Candidates = "candidates";

    /// <summary>
    /// The sign of a file an import of which the linker took as several files - each a candidate: an ending several files of the
    /// tree end with, two places one name may stand at - or a reference of which it left candidates through such an import, what it
    /// found there one or several, as the place that found it says (<see cref="CodeGraphLinked.Signs"/>).
    /// </summary>
    public const string CandidateImports = "candidate-imports";

    /// <summary>
    /// The sign of a file a reference of which the linker bound to nothing, counted external, where the name it is written by - or
    /// its qualifier's head - is bound by imports of the file alone and none of them names a file of the tree: a module installed
    /// from outside the tree, or one under a root the graph does not know (<see cref="CodeGraphLinked.Signs"/>).
    /// </summary>
    public const string OutsideImport = "outside-import";

    /// <summary>
    /// The sign of a member of a type that a class meets by its shape alone, naming it nowhere, as Python's <c>Protocol</c>: what is
    /// reached through it may run the member of that name of any class, and no compiler says of which
    /// (<see cref="CodebaseAffectedIndex.ShapesOf"/>). Its mark says the name (<see cref="ExtractDynamic.Unbound"/>) and the member (<see cref="ExtractDynamic.Node"/>).
    /// </summary>
    public const string MetByShape = "met-by-shape";

    /// <summary>
    /// The sign of a file a name written alone in which no scope declares and no import of the file lets, where its language binds
    /// its names within the file (<see cref="FileExtract.BoundWithin"/>): bound to nothing, counted external
    /// (<see cref="CodeGraphLinked.Signs"/>).
    /// </summary>
    public const string Unbound = "unbound";

    /// <summary>
    /// The sign of a file a reference of which is to a member of a value whose type no declaration says, where its code is bound by
    /// its declarations alone (<see cref="FileExtract.ByDeclaration"/>): bound to nothing, counted external
    /// (<see cref="CodeGraphLinked.Signs"/>).
    /// </summary>
    public const string Untyped = "untyped";

    /// <summary>
    /// The sign of a file a fixture a test is given by its parameter's name (<see cref="CodeQualifierKinds.Fixture"/>) in which no
    /// scope of the test declares and no import serving fixtures holds: bound to nothing, counted external
    /// (<see cref="CodeGraphLinked.Signs"/>).
    /// </summary>
    public const string UnprovidedFixture = "unprovided-fixture";

    /// <summary>
    /// The sign of a file a reference of which may name what a generator writes while its project builds, which no file of the
    /// tree holds (<see cref="ICodeGraphResolver.GeneratingAsync"/>): a member none of a partial type's parts declares, and, where the project - or
    /// one it compiles against - runs a generator no table names, what the reader binds to nothing of the repository's. What
    /// that code calls may be any code its project compiles against (<see cref="CodeGraphLinked.Signs"/>).
    /// </summary>
    public const string Generator = "generator";

    /// <summary>
    /// The signs a file gives that the limit applies to it: what the linker found of its references - <see cref="Candidates"/>,
    /// <see cref="CandidateImports"/>, <see cref="OutsideImport"/>, <see cref="Unbound"/>, <see cref="Untyped"/>, <see cref="UnprovidedFixture"/>, <see cref="Generator"/>, each
    /// one thing it knows, no language named - or the kind of a dynamic mark its reading made (<see cref="ExtractDynamic.Kind"/>),
    /// which every mark has. A sign names one limit as another may name it, where both tell of that one thing; a limit that says
    /// what a reader marks names the kind of the mark. None where no sign of it is named: the limit is said of every file of its
    /// language all the same, by its name, and in full of none.
    /// </summary>
    public IReadOnlyList<string> Signs { get; init; } = [];

    /// <summary>
    /// Whether what a mark of its signs tells is not read (<see cref="ExtractDynamic.Unread"/>) stands for its own lines, so that what follows is read as it is: a macro in the place of a
    /// declaration, a declaration passed over with its body, a block in a language not read. False where what follows may be read wrong for it, to the file's end, as past a string that never closes. Each limit that
    /// names one sign says the same (<see cref="CodeGraphExtractors.StandsAlone"/>).
    /// </summary>
    public bool StandsAlone { get; init; }

    /// <summary>A limit no sign is named for: its short name and its clause.</summary>
    public static implicit operator CodeGraphLimit((string Name, string Says) limit) => new(limit.Name, limit.Says);

    /// <summary>Whether <paramref name="name"/> is a limit's short name: lower-case letters, digits and dashes, beginning with a letter and ending with no dash.</summary>
    /// <param name="name">A limit's name.</param>
    public static bool IsName(string? name)
        => name is { Length: > 0 }
            && char.IsAsciiLetterLower(name[0])
            && name[^1] != '-'
            && name.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');
}

/// <summary>What <c>help codebase-graph-languages</c> says of one implementation.</summary>
/// <param name="Reads">One line: what it reads, and through what.</param>
/// <param name="DoesNotSee">What it does not see, each, under its short name, a line a person reads before trusting an answer of the graph, with the signs that tell where it applies.</param>
public sealed record CodeGraphExtractorHelp(string Reads, IReadOnlyList<CodeGraphLimit> DoesNotSee)
{
    /// <summary>
    /// What reading a file holds beyond what the implementation keeps of it, where a library it reads through keeps more -
    /// which library, what it keeps and why, as its documentation says; <see langword="null"/> where reading a file holds
    /// what the implementation keeps and no more, as every reader of the core's text by position does.
    /// </summary>
    public string? Holds { get; init; }
}

/// <summary>What a change took out of a tree, as an implementation is asked who compiled it (<see cref="ICodeGraphExtractor.CompiledByNone"/>).</summary>
/// <param name="Files">Each file it took out, once, by its path, relative to the tree with forward separators.</param>
/// <param name="Tree">The tree without them.</param>
/// <param name="IsBuilt">Whether a project the graph holds builds the file at a path, though the tree holds it no more.</param>
public sealed record CodeFilesTakenOut(IReadOnlyList<string> Files, CodeFilesStanding Tree, Func<string, bool> IsBuilt);

/// <summary>The files of a tree, as an implementation is asked what its project files say.</summary>
/// <param name="Files">Each file the tree holds, by its path, relative to it with forward separators: none a link leads to, which stands at its own path.</param>
/// <param name="ExtractOf">What the graph holds of one of those; null where it holds nothing of it.</param>
/// <param name="LinkOf">The first link a path goes through, from the tree's root; null where it goes through none (<see cref="CodeGraphTreeRoot.LinkOf"/>).</param>
/// <param name="Paths">How paths compare where the tree stands.</param>
/// <param name="Projects">Each file that declares a project of the graph, once: a project file, and a source that is a project of its own, which no name of a file tells.</param>
public sealed record CodeFilesStanding(IReadOnlyCollection<string> Files, Func<string, FileExtract?> ExtractOf, Func<string, string?> LinkOf, StringComparer Paths, IEnumerable<string> Projects);
