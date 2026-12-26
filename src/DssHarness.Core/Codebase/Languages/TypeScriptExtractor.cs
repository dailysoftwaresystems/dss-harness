namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// TypeScript, through the reader JavaScript is read by, with TypeScript's types: every class, interface, enum, type
/// alias, namespace, function, variable, constructor and its parameter properties, method, accessor and field with its
/// lines, signature and summary - a declaration file's each a prototype; imports and exports, a module one scope whose
/// own names no importer sees; extends, implements and override; each member a member reads or writes without calling it, and each string literal the file holds - a template's constant parts each one of its own, a JSX attribute's text, a regular expression none - by its value as JavaScript reads its escapes, a String.raw template's as written, its line and the node it is written in; each call with what its receiver is where the file says,
/// a value typed any marked dynamic; the paths its code makes; and its test frameworks' groups and tests, each test with
/// what its runner lists it by.
/// </summary>
public sealed class TypeScriptExtractor : ICodeGraphExtractor
{
    /// <summary>The language's name, which its files' entries and ids say.</summary>
    internal const string Name = "typescript";

    /// <inheritdoc/>
    public string Language => Name;

    /// <inheritdoc/>
    public int Version => Current;

    /// <summary>
    /// Its version (<see cref="Version"/>), which each implementation that reads TypeScript by the reading it shares with
    /// JavaScript (<see cref="JsReading"/>, typescript on) and carries what it reads in its extracts holds in its own - Vue's
    /// (<see cref="VueExtractor.Version"/>), as <see cref="ReadingVersions"/> holds it - so a raise of it reaches theirs.
    /// </summary>
    internal const int Current = 13;

    /// <inheritdoc/>
    public IReadOnlyList<string> SharesNamesWith { get; } = ["javascript", "vue", "html"];

    /// <inheritdoc/>
    public IReadOnlyList<string> RootTypes { get; } = ["Object"];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".ts", ".mts", ".cts", ".tsx");

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["npm", "tsconfig"];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "TypeScript (.ts, .mts, .cts, .tsx), through the reader JavaScript is read by, with its types: every class, interface, enum, type alias, namespace, function, variable, constructor and its parameter properties, method, accessor and field with its signature, summary and body - a declaration file's (.d.ts) each a prototype; imports and exports, each tried as TypeScript tries it - a directory by what its package.json names, then by its index; a name that begins with a # by what a page's import map or a tsconfig's paths map it to, then by what the imports of the nearest package.json over the file give it, and by nothing where none of them gives it a file - a module one scope whose own names no importer sees; extends, implements and override; each member a member reads or writes without calling it, and each string literal the file holds - a template's constant parts each one of its own, a JSX attribute's text, a regular expression none - by its value as JavaScript reads its escapes, a String.raw template's as written, its line and the node it is written in; each call with what its receiver is where the file says, a JSX element's component among them, and a JSX attribute's className, class and id a use of each rule it names; " + JsHelp.Frameworks + "; a value typed any marked dynamic; " + JsHelp.Seen,
        [.. JsHelp.Unbound, .. Transformed]);

    /// <summary>What no compiler tells of its types: what a generator, a decorator or a compiler's plug-in adds as it builds.</summary>
    private static IReadOnlyList<CodeGraphLimit> Transformed { get; } =
    [
        ("augmentations", "a declaration a decorator or a code generator adds, and a module or a global another file augments (declare module, declare global): read where the augmenting file declares it, as its own"),
        ("type-transformers", "a value a compiler's plug-in makes of a type argument (ts-auto-mock's createMock<Order>()): the type is taken as erased, but one a decorator's class, member or parameter is written with, and one a Vue component's defineProps, defineEmits or defineModel is given"),
    ];

    /// <summary>
    /// What is not seen of its types where the names read are looked for by what they are, beyond what JavaScript's are not
    /// (<see cref="JsHelp.Unseen"/>): a Vue component's script's.
    /// </summary>
    internal static IReadOnlyList<CodeGraphLimit> TypesUnseen { get; } =
    [
        ("overloads", "an overload chosen by its argument types: a call binds each overload of its name that takes its arguments' count"),
        new CodeGraphLimit("union-types", "a type TypeScript infers, or one a union, an intersection or a generic's argument says: a call on such a value is bound by its name alone") { Signs = [CodeGraphLimit.Candidates] },
        new CodeGraphLimit("any-values", "a call on a value typed any - a local or a parameter declared any, a value cast as any, and each member of a chain it begins: marked dynamic, and bound by its name alone") { Signs = [CodeGraphLimit.Candidates, JsReading.AnyValue] },
        ("conditional-type-calls", "a call whose type arguments hold a conditional type (f<T extends U ? A : B>()): not seen as a call"),
        .. Transformed,
    ];

    /// <inheritdoc/>
    public bool NamesByPath => true;

    /// <inheritdoc/>
    public bool ErasesTypes => true;

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return JsTokens.Of(input.Text, input.Path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase), typescript: true);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new JsReading(Language, input.Path, input.Text, typescript: true).Read();
    }
}
