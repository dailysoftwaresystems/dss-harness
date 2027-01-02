using System.Text.Json;
using DssHarness.Core.Json;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>How a place names what clang bound it to.</summary>
internal enum ClangLinkKind
{
    /// <summary>It names it: a type, a variable, a member, a function whose address is taken.</summary>
    Use = 0,

    /// <summary>It calls it, a constructor and an operator among them.</summary>
    Call = 1,

    /// <summary>It calls it by its value's own type: what overrides it may run.</summary>
    DispatchedCall = 2,

    /// <summary>The class there is built on it.</summary>
    Base = 3,

    /// <summary>The method there overrides it.</summary>
    Override = 4,

    /// <summary>It uses the macro.</summary>
    Macro = 5,

    /// <summary>It goes by how a value of the type lies in memory (<see cref="CodeEdgeKinds.Measures"/>).</summary>
    Layout = 6,
}

/// <summary>What a symbol is, as far as what names it means different things.</summary>
internal enum ClangSymbolKind
{
    /// <summary>A variable, a field, an enumerator.</summary>
    Value = 0,

    /// <summary>A class, a structure, a union, an enumeration, an alias, or a template of one.</summary>
    Type = 1,

    /// <summary>A function, a method, a destructor, a conversion, or a template of one.</summary>
    Function = 2,

    /// <summary>A constructor.</summary>
    Constructor = 3,

    /// <summary>A macro.</summary>
    Macro = 4,
}

/// <summary>Whether a unit that uses a symbol may leave its body to another.</summary>
internal enum ClangSharing
{
    /// <summary>It may not: no other file names it, or each unit that uses it has to hold its body; or it has none, as a type's name is one node wherever it is declared.</summary>
    None = 0,

    /// <summary>A function or a variable other files may name.</summary>
    Body = 1,

    /// <summary>A template's function, whose body a source may hold for the instances it asks for; each unit that reads the body holds it.</summary>
    Template = 2,
}

/// <summary>
/// What clang names by one of its own unique symbol names: a declaration and its body bear the same one, whatever unit reads
/// them, and no other declaration does.
/// </summary>
/// <param name="Id">
/// The symbol's name as clang makes it; of one only its own file sees - a <c>static</c> function, what an unnamed namespace
/// holds, a type of one given to a template - with what tells the file from another of its name wherever the tree and its libraries stand, since clang writes the file's name alone, which two directories may share.
/// </param>
/// <param name="Name">Its name as the code spells it.</param>
/// <param name="File">The file it is declared in, among the unit's.</param>
/// <param name="Line">The line its name is on.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Of">The type a constructor makes, among the unit's symbols; -1 of every other.</param>
/// <param name="Shared">Whether another unit may hold its body.</param>
internal readonly record struct ClangSymbol(string Id, string Name, int File, int Line, ClangSymbolKind Kind, int Of, ClangSharing Shared);

/// <summary>A declaration of the tree's.</summary>
/// <param name="Symbol">What it declares, among the unit's symbols.</param>
/// <param name="File">Its file, among the unit's.</param>
/// <param name="Line">The line its name is on.</param>
/// <param name="End">The line it ends on.</param>
/// <param name="Column">The column its name is at, as clang counts it.</param>
/// <param name="Defines">Whether it is the definition: a function's body, a class's members.</param>
internal readonly record struct ClangDeclaration(int Symbol, int File, int Line, int Column, int End, bool Defines);

/// <summary>A place of the tree's and what clang bound it to.</summary>
/// <param name="File">Its file, among the unit's.</param>
/// <param name="Line">Its line: of what a macro's use expands to, the line the use begins on.</param>
/// <param name="Column">Its column, as clang counts it.</param>
/// <param name="Kind">How it names it.</param>
/// <param name="Symbol">What it is bound to, among the unit's symbols.</param>
/// <param name="Within">The declaration it is written in, among the unit's symbols: the innermost that is one of the graph's; -1 where it is in none.</param>
internal readonly record struct ClangLink(int File, int Line, int Column, ClangLinkKind Kind, int Symbol, int Within);

/// <summary>Why a place is bound to nothing.</summary>
internal enum ClangUnboundKind
{
    /// <summary>It depends on a template's parameters, or is a call of what only a value says.</summary>
    Dependent = 0,

    /// <summary>A loop over a range calls there what clang's library does not say: a <c>begin</c>, an <c>end</c> or an operator that is no member.</summary>
    Range = 1,

    /// <summary>A template code writes specializations of, given what depends on another template's parameters: which one is made is not said.</summary>
    Specialized = 2,

    /// <summary>A macro a file outside the graph's names, or another may join the name of: it may be used where nothing says.</summary>
    Macro = 3,

    /// <summary>Its file is read as UTF-8, which its bytes are, and clang reads it in the character set its build names.</summary>
    Charset = 4,
}

/// <summary>A name clang bound to nothing.</summary>
/// <param name="File">Its file, among the unit's.</param>
/// <param name="Line">Its line.</param>
/// <param name="Column">Its column.</param>
/// <param name="Kind">Why.</param>
/// <param name="Name">The name of what it calls and nothing here says; empty where what it means is bound elsewhere - of a template's own name, where an instance is used - or no name of its is known.</param>
internal readonly record struct ClangUnbound(int File, int Line, int Column, ClangUnboundKind Kind, string Name);

/// <summary>An instance of a template's function, or a value of an instance of its class, that comes to code of the tree's: what no code writes and only the compiler makes.</summary>
/// <param name="Id">Clang's name of it, with its arguments: whatever unit makes it, one.</param>
/// <param name="Shown">Its name whole, as a person reads it.</param>
/// <param name="Name">Its template's name.</param>
/// <param name="Runs">What its body runs of the tree's code, among the unit's symbols, but what its template is linked to.</param>
/// <param name="Next">The instances it leads to, among the unit's.</param>
/// <param name="Open">The name of each thing of the tree's its body means and nothing here says which it is.</param>
/// <param name="Measures">The types of the tree's whose layout its body goes by, among the unit's symbols.</param>
internal sealed record ClangInstance(string Id, string Shown, string Name, IReadOnlyList<int> Runs, IReadOnlyList<int> Next, IReadOnlyList<string> Open, IReadOnlyList<int> Measures);

/// <summary>A place of the tree's that uses an instance.</summary>
/// <param name="File">Its file, among the unit's.</param>
/// <param name="Line">Its line.</param>
/// <param name="Within">The declaration it is written in, as a link's (<see cref="ClangLink"/>).</param>
/// <param name="Instance">The instance, among the unit's.</param>
internal readonly record struct ClangInstanceUse(int File, int Line, int Within, int Instance);

/// <summary>What clang said of one unit: a file as one compile of the build reads it, with all it includes.</summary>
/// <param name="Files">Each file clang read, by the path it was found at, whole.</param>
/// <param name="Trees">Of each, its path from the tree's root where it is one of the graph's; empty where it is not.</param>
/// <param name="Contents">What each of the graph's held as clang read it, digested; empty of any other.</param>
/// <param name="Symbols">Each symbol the unit's places name.</param>
/// <param name="Declarations">Each declaration of the tree's files.</param>
/// <param name="Links">Each place of the tree's files clang bound.</param>
/// <param name="Unbound">Each it did not.</param>
/// <param name="Instances">Each instance of a template its places lead to that comes to the tree's own code.</param>
/// <param name="Uses">Each place that uses one.</param>
internal sealed record ClangUnit(
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Trees,
    IReadOnlyList<string> Contents,
    IReadOnlyList<ClangSymbol> Symbols,
    IReadOnlyList<ClangDeclaration> Declarations,
    IReadOnlyList<ClangLink> Links,
    IReadOnlyList<ClangUnbound> Unbound,
    IReadOnlyList<ClangInstance> Instances,
    IReadOnlyList<ClangInstanceUse> Uses)
{
    /// <summary>
    /// The unit <paramref name="answer"/> says, or null where it says none: the child that wrote it read an agent's code, so
    /// each number of it is held to the lists it counts in, and one that does not fit leaves the whole unit out.
    /// </summary>
    internal static ClangUnit? Read(JsonPart answer)
    {
        try
        {
            var files = TextsOf(answer, "files");
            var trees = TextsOf(answer, "trees");
            var contents = TextsOf(answer, "contents");
            var said = answer.GetProperty("symbols");
            var count = said.GetArrayLength();
            var symbols = said.EnumerateArray()
                .Select(symbol => new ClangSymbol(
                    symbol[0].GetString() is { Length: > 0 } id ? id : throw new FormatException(),
                    symbol[1].GetString() ?? throw new FormatException(),
                    OrNone(symbol[2], files.Count),
                    Counted(symbol[3]),
                    (ClangSymbolKind)Within(symbol[4], (int)ClangSymbolKind.Macro + 1),
                    OrNone(symbol[5], count),
                    (ClangSharing)Within(symbol[6], (int)ClangSharing.Template + 1)))
                .ToList();

            var instances = answer.GetProperty("instances").GetArrayLength();

            return contents.Count != files.Count || trees.Count != files.Count ? null : new(
                files,
                trees,
                contents,
                symbols,
                [.. Rows(answer, "declarations", 6).Select(row => new ClangDeclaration(Within(row[0], symbols.Count), Within(row[1], files.Count), Counted(row[2]), Counted(row[3]), Counted(row[4]), Within(row[5], 2) == 1))],
                [.. Rows(answer, "links", 6).Select(row => new ClangLink(Within(row[0], files.Count), Counted(row[1]), Counted(row[2]), (ClangLinkKind)Within(row[3], (int)ClangLinkKind.Layout + 1), Within(row[4], symbols.Count), OrNone(row[5], symbols.Count)))],
                [.. Rows(answer, "unbound", 4).Zip(TextsOf(answer, "words"), (row, word) => new ClangUnbound(Within(row[0], files.Count), Counted(row[1]), Counted(row[2]), (ClangUnboundKind)Within(row[3], (int)ClangUnboundKind.Charset + 1), word))],
                [.. Rows(answer, "instances", 7).Select(row => new ClangInstance(
                    row[0].GetString() is { Length: > 0 } id ? id : throw new FormatException(),
                    row[1].GetString() is { Length: > 0 } shown ? shown : throw new FormatException(),
                    row[2].GetString() ?? throw new FormatException(),
                    [.. row[3].EnumerateArray().Select(symbol => Within(symbol, symbols.Count))],
                    [.. row[4].EnumerateArray().Select(next => Within(next, instances))],
                    [.. row[5].EnumerateArray().Select(name => name.GetString() ?? throw new FormatException())],
                    [.. row[6].EnumerateArray().Select(symbol => Within(symbol, symbols.Count))]))],
                [.. Rows(answer, "uses", 4).Select(row => new ClangInstanceUse(Within(row[0], files.Count), Counted(row[1]), OrNone(row[2], symbols.Count), Within(row[3], instances)))]);
        }
        catch (Exception ex) when (ex is FormatException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            return null;
        }

        static IEnumerable<JsonPart> Rows(JsonPart answer, string name, int length)
            => answer.GetProperty(name).EnumerateArray().Select(row => row.GetArrayLength() == length ? row : throw new FormatException());

        static int Counted(JsonPart number) => number.GetInt32() is var value and >= 0 ? value : throw new FormatException();

        static int OrNone(JsonPart number, int count) => number.GetInt32() == -1 ? -1 : Within(number, count);

        static int Within(JsonPart number, int count) => Counted(number) is var value && value < count ? value : throw new FormatException();
    }

    /// <summary>The texts of the list <paramref name="name"/> of <paramref name="answer"/>.</summary>
    /// <exception cref="FormatException">One of them is null.</exception>
    internal static List<string> TextsOf(JsonPart answer, string name) => [.. answer.GetProperty(name).EnumerateArray().Select(text => text.GetString() ?? throw new FormatException())];

    /// <summary>Writes <paramref name="texts"/> as the list <paramref name="name"/> of the object <paramref name="writer"/> is in.</summary>
    internal static void WriteTexts(Utf8JsonWriter writer, string name, IEnumerable<string> texts)
    {
        writer.WriteStartArray(name);

        foreach (var text in texts)
        {
            writer.WriteStringValue(text);
        }

        writer.WriteEndArray();
    }

    /// <summary>Writes the unit as <see cref="Read"/> reads it, into the object <paramref name="writer"/> is in.</summary>
    internal void Write(Utf8JsonWriter writer)
    {
        WriteTexts(writer, "files", Files);
        WriteTexts(writer, "trees", Trees);
        WriteTexts(writer, "contents", Contents);
        writer.WriteStartArray("symbols");
        foreach (var symbol in Symbols)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(symbol.Id);
            writer.WriteStringValue(symbol.Name);
            writer.WriteNumberValue(symbol.File);
            writer.WriteNumberValue(symbol.Line);
            writer.WriteNumberValue((int)symbol.Kind);
            writer.WriteNumberValue(symbol.Of);
            writer.WriteNumberValue((int)symbol.Shared);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        Rows("declarations", Declarations.Select(row => (int[])[row.Symbol, row.File, row.Line, row.Column, row.End, row.Defines ? 1 : 0]));
        Rows("links", Links.Select(row => (int[])[row.File, row.Line, row.Column, (int)row.Kind, row.Symbol, row.Within]));
        Rows("unbound", Unbound.Select(row => (int[])[row.File, row.Line, row.Column, (int)row.Kind]));
        WriteTexts(writer, "words", Unbound.Select(row => row.Name));
        writer.WriteStartArray("instances");

        foreach (var instance in Instances)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(instance.Id);
            writer.WriteStringValue(instance.Shown);
            writer.WriteStringValue(instance.Name);
            Numbers(instance.Runs);
            Numbers(instance.Next);
            ClangShare.WriteTexts(writer, instance.Open);
            Numbers(instance.Measures);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        Rows("uses", Uses.Select(row => (int[])[row.File, row.Line, row.Within, row.Instance]));

        void Rows(string name, IEnumerable<int[]> rows)
        {
            writer.WriteStartArray(name);
            foreach (var row in rows)
            {
                Numbers(row);
            }

            writer.WriteEndArray();
        }

        void Numbers(IReadOnlyList<int> row)
        {
            writer.WriteStartArray();

            foreach (var number in row)
            {
                writer.WriteNumberValue(number);
            }

            writer.WriteEndArray();
        }
    }
}

/// <summary>Why a unit is left out.</summary>
internal enum ClangFailure
{
    /// <summary>Clang found an error in what the unit's own files write: it is theirs, and the rest of the project is bound.</summary>
    Own = 0,

    /// <summary>What reads the unit here cannot: an option that is not handed on, headers this clang is not made for, options it does not know. The project lacks it.</summary>
    Lacking = 1,

    /// <summary>The child gave no answer: it crashed, was ended or wrote what does not read. The project lacks it now, and it is asked again at the next sync.</summary>
    Unanswered = 2,
}

/// <summary>What the reading of one file came to: what clang said of it, or why it is left out.</summary>
/// <param name="Unit">What clang said; null where the file is left out.</param>
/// <param name="Problem">Why it is left out, in clang's own words where clang refused it; null where it is not.</param>
internal sealed record ClangAnswer(ClangUnit? Unit, string? Problem)
{
    /// <summary>Why it is left out, where it is.</summary>
    public ClangFailure Failure { get; init; }

    /// <summary>Of a file left out, each file clang read of it before, whole; empty where it said none.</summary>
    public IReadOnlyList<string> Read { get; init; } = [];

    /// <summary>Of a file left out, the path from the tree's root of each of <see cref="Read"/> that is the graph's; empty of any other.</summary>
    public IReadOnlyList<string> Trees { get; init; } = [];

    /// <summary>Of a file left out, what each of <see cref="Read"/> held as clang read it, digested; empty of one that is none of the graph's.</summary>
    public IReadOnlyList<string> Held { get; init; } = [];

    /// <summary>What an <c>#include</c> of the unit names that clang found nowhere, as it is written.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>What each of the graph's files the unit reads asks for by <c>__has_include</c>, found or not, as it is written; of any file, left out or not.</summary>
    public IReadOnlyList<string> Asked { get; init; } = [];

    /// <summary>So of each other file it reads.</summary>
    public IReadOnlyList<string> AskedOutside { get; init; } = [];

    /// <summary>Each name the unit read a file of the graph's by that is not the file's own path, as through a link in the tree, with the file; of any file, left out or not.</summary>
    public IReadOnlyDictionary<string, string> Links { get; init; } = new Dictionary<string, string>();

    /// <summary>Each whole path by which the unit may name a file of <see cref="ClangQuestion.Laid"/> through a link on the way, with the file.</summary>
    public IReadOnlyDictionary<string, string> Sought { get; init; } = new Dictionary<string, string>();
}

/// <summary>A file to read, as the child is asked for it: one line of JSON.</summary>
/// <param name="File">Its whole path.</param>
/// <param name="Directory">The directory the build compiles it in.</param>
/// <param name="Cl">Whether the options are written as cl takes them.</param>
/// <param name="Options">The options let through (<see cref="ClangOptions"/>), and the tool's own.</param>
internal sealed record ClangQuestion(string File, string Directory, bool Cl, IReadOnlyList<string> Options)
{
    /// <summary>The file made of each module it takes in, at any remove, by the module's name (<see cref="ClangModules"/>); null of none.</summary>
    public IReadOnlyDictionary<string, string>? Modules { get; init; }

    /// <summary>Whether it is the interface of a module or a part of one, which clang reads as such whatever its name ends with.</summary>
    public bool GivesModule { get; init; }

    /// <summary>
    /// The command line clang is given for it, the file and what is done with it left out: the one of the reader and of what makes a module's file, for clang takes a module in only as the options it was made by are those of who does.
    /// </summary>
    /// <param name="program">What clang is named as.</param>
    /// <param name="resources">The folder of its own headers.</param>
    internal IReadOnlyList<string> Words(string program, string resources)
        => [program, "-resource-dir", resources, "-fno-delayed-template-parsing", .. Options, .. (Modules ?? new Dictionary<string, string>()).Select(module => $"-fmodule-file={module.Key}={module.Value}"), .. GivesModule ? (string[])["-x", "c++-module"] : [], "-Wno-everything"];

    /// <summary>The word of its compile that is not let through (<see cref="ClangOptions.Refused"/>), for which the file is never read; null where every one is.</summary>
    public string? Refused { get; init; }

    /// <summary>The character set its files are written in (<see cref="ClangOptions.Charset"/>); null of UTF-8.</summary>
    public string? Charset { get; init; }

    /// <summary>What clang reads in place of what stands on the disk, by each file's whole path; null where it reads the disk alone.</summary>
    public IReadOnlyDictionary<string, string>? Texts { get; init; }

    /// <summary>Each whole path a file that stands no more is laid at (<see cref="ClangTexts"/>), with the file's path from the root; null of none.</summary>
    public IReadOnlyDictionary<string, string>? Laid { get; init; }

    private static readonly JsonSerializerOptions Json = JsonDepth.Serializer(new JsonSerializerOptions());

    /// <summary>The question with the system's headers read from <paramref name="sdk"/>, where that is given and its own options name none.</summary>
    internal ClangQuestion In(string? sdk)
        => sdk is null || Options.Any(option => option == "-isysroot" || option.StartsWith("--sysroot", StringComparison.Ordinal)) ? this : this with { Options = ["-isysroot", sdk, .. Options] };

    /// <summary>Each directory its options have clang look for headers in, whole.</summary>
    internal IEnumerable<string> Included() => ClangOptions.IncludedBy(Options, Cl).Select(directory => Path.Combine(Directory, directory));

    /// <summary>The question as a line.</summary>
    internal string Line() => JsonSerializer.Serialize(this, Json);

    /// <summary>The graph's files as the line a child is told them by, before any question; every file below the root where it is null.</summary>
    internal static string LineOf(IReadOnlyList<string>? files) => JsonSerializer.Serialize(files, Json);

    /// <summary>The graph's files <paramref name="line"/> says (<see cref="LineOf"/>).</summary>
    internal static IReadOnlyList<string>? FilesOf(string line) => JsonSerializer.Deserialize<IReadOnlyList<string>?>(line, Json);

    /// <summary>The question <paramref name="line"/> is.</summary>
    internal static ClangQuestion Of(string line)
        => JsonSerializer.Deserialize<ClangQuestion>(line, Json) ?? throw new JsonException("a question is null");
}
