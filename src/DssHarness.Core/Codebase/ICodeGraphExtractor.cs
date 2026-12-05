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
    /// The implementations, by name, whose projects build its files by standing above them: of each, the nearest above a
    /// file is the file's. Empty where no implementation reads what builds its files, which are then of the projects that
    /// take them in alone; <see langword="null"/> where a file it reads may be any project's, as data may.
    /// </summary>
    IReadOnlyList<string>? BuiltBy => null;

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
/// <c>sites</c> answer says each limit of each language a file it shows a place in was read by: one some file it shows the sign
/// of in full, with how many show it, and every other by its name alone, on one line for the language that points to
/// <c>help codebase-graph-languages</c>, which says each in full under its name - so nothing is left unsaid of what the answer
/// shows, none of a language it shows nothing of is said, and an answer stays small.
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
    /// The sign of a file a name written alone in which no scope declares and no import of the file lets, where its language binds
    /// its names within the file (<see cref="FileExtract.BoundWithin"/>): bound to nothing, counted external
    /// (<see cref="CodeGraphLinked.Signs"/>).
    /// </summary>
    public const string Unbound = "unbound";

    /// <summary>
    /// The sign of a file a fixture a test is given by its parameter's name (<see cref="CodeQualifierKinds.Fixture"/>) in which no
    /// scope of the test declares and no import serving fixtures holds: bound to nothing, counted external
    /// (<see cref="CodeGraphLinked.Signs"/>).
    /// </summary>
    public const string UnprovidedFixture = "unprovided-fixture";

    /// <summary>
    /// The signs a file gives that the limit applies to it: what the linker found of its references - <see cref="Candidates"/>,
    /// <see cref="CandidateImports"/>, <see cref="OutsideImport"/>, <see cref="Unbound"/>, <see cref="UnprovidedFixture"/>, each
    /// one thing it knows, no language named - or the kind of a dynamic mark its reading made (<see cref="ExtractDynamic.Kind"/>),
    /// which every mark has. A sign names one limit as another may name it, where both tell of that one thing; a limit that says
    /// what a reader marks names the kind of the mark. None where no sign of it is named: the limit is said of every file of its
    /// language all the same, by its name, and in full of none.
    /// </summary>
    public IReadOnlyList<string> Signs { get; init; } = [];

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
