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
    /// <inheritdoc/>
    public string Language => "typescript";

    /// <inheritdoc/>
    public int Version => 7;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".ts", ".mts", ".cts", ".tsx");

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["npm", "tsconfig"];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "TypeScript (.ts, .mts, .cts, .tsx), through the reader JavaScript is read by, with its types: every class, interface, enum, type alias, namespace, function, variable, constructor and its parameter properties, method, accessor and field with its signature, summary and body - a declaration file's (.d.ts) each a prototype; imports and exports, each tried as TypeScript tries it, a module one scope whose own names no importer sees; extends, implements and override; each member a member reads or writes without calling it, and each string literal the file holds - a template's constant parts each one of its own, a JSX attribute's text, a regular expression none - by its value as JavaScript reads its escapes, a String.raw template's as written, its line and the node it is written in; each call with what its receiver is where the file says, a JSX element's component among them, and a JSX attribute's className, class and id a use of each rule it names; " + JsHelp.Frameworks + "; a value typed any marked dynamic; " + JsHelp.Seen,
        [.. JsHelp.Unseen, .. TypesUnseen]);

    /// <summary>
    /// What the reading of TypeScript does not see of its types, beyond what JavaScript's does not (<see cref="JsHelp.Unseen"/>):
    /// a .ts file's, and that of every implementation whose TypeScript the reader reads - a Vue component's - whose help says them too.
    /// </summary>
    internal static IReadOnlyList<CodeGraphLimit> TypesUnseen { get; } =
    [
        ("overloads", "an overload chosen by its argument types: a call binds each overload of its name that takes its arguments' count"),
        new CodeGraphLimit("union-types", "a type TypeScript infers, or one a union, an intersection or a generic's argument says: a call on such a value is bound by its name alone") { Signs = [CodeGraphLimit.Candidates] },
        new CodeGraphLimit("any-values", "a call on a value typed any - a local or a parameter declared any, a value cast as any, and each member of a chain it begins: marked dynamic, and bound by its name alone") { Signs = [CodeGraphLimit.Candidates, JsReading.AnyValue] },
        ("augmentations", "a declaration a decorator or a code generator adds, and a module or a global another file augments (declare module, declare global): read where the augmenting file declares it, as its own"),
        ("conditional-type-calls", "a call whose type arguments hold a conditional type (f<T extends U ? A : B>()): not seen as a call"),
    ];

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new JsReading(Language, input.Path, input.Text, typescript: true).Read();
    }
}
