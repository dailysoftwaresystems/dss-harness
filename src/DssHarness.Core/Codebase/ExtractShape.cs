using System.Text.Json.Serialization;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a file's compiler shows of it to the files that import it (<see cref="FileExtract.Shape"/>), and what it takes of them: by the names each is told by, never by a line. A file is
/// bound as it was for as long as nothing it takes moved, whatever else changed in the files it reaches.
/// </summary>
/// <param name="Rows">Each name it declares at its top or exports, once; null where what it shows is not told, and is then taken to move with any change of it.</param>
/// <param name="Takes">What its own code takes of other files, each by <see cref="ExtractShapeRow.Of"/>'s form, in ordinal order.</param>
public sealed record ExtractShape(IReadOnlyList<ExtractShapeRow>? Rows, IReadOnlyList<string> Takes)
{
    /// <summary>A name another file's compiler wrote with no file to it, so that whatever the file reaches may be what it is of.</summary>
    public const string Untold = "?";

    /// <summary>Each file all of whose names it gives on, by its path from the root; null where it does of none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Stars { get; init; }

    /// <summary>Each other file whose code was read to tell what of this one is a test, by its path from the root: a change inside any of them may tell otherwise. Null where none was.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Through { get; init; }

    /// <summary>Each module it names that is a file of the tree, by how it is written, with that file's path; null where it names none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? Modules { get; init; }

    /// <summary>The name a row holds what the file exports as <paramref name="name"/> by.</summary>
    /// <param name="name">What it is exported as.</param>
    public static string Exported(string name) => $">{name}";

    /// <summary>The name a row holds the code that makes <paramref name="name"/> by, which a type of it with no name is made of; all the file's code where that is empty.</summary>
    /// <param name="name">A name declared at the file's top.</param>
    public static string Code(string name) => $"~{name}";

    /// <summary>What the file at <paramref name="path"/> exports as <paramref name="name"/>, as another names it; all it exports where that is empty.</summary>
    /// <param name="path">The file's path from the root.</param>
    /// <param name="name">What it exports it as.</param>
    public static string At(string path, string name) => $"{path}#{name}";

    /// <summary>The file and the name <paramref name="named"/> is (<see cref="At"/>); null where it is a name of the file's own, or none.</summary>
    /// <param name="named">What a row or the code names.</param>
    public static (string Path, string Name)? Read(string named) => named.LastIndexOf('#') is var at and > 0 ? (named[..at], named[(at + 1)..]) : null;

    /// <summary>What is wrong with it; null where nothing is.</summary>
    internal string? Problem()
        => Takes is null || Takes.Any(string.IsNullOrEmpty) ? "what its code takes of other files holds an empty name"
            : (Rows ?? []).Any(row => row is null || string.IsNullOrEmpty(row.Name) || string.IsNullOrEmpty(row.Digest) || row.Of is null || row.Of.Any(string.IsNullOrEmpty)) ? "a name it shows other files has no name or no digest"
            : (Rows ?? []).Select(row => row.Name).Distinct(StringComparer.Ordinal).Count() != (Rows ?? []).Count ? "it shows other files a name twice"
            : (Stars ?? []).Concat(Through ?? []).Concat((Modules ?? new Dictionary<string, string>()).Values).Any(string.IsNullOrEmpty) ? "a file it names has no path"
            : null;
}

/// <summary>One name a file shows others.</summary>
/// <param name="Name">A name declared at the file's top, one it exports (<see cref="ExtractShape.Exported"/>), or the code of one (<see cref="ExtractShape.Code"/>).</param>
/// <param name="Digest">The digest of all that is shown of it alone.</param>
/// <param name="Of">What else it is made of, in ordinal order: a name of the file's own; another file's (<see cref="ExtractShape.At"/>); <see cref="ExtractShape.Untold"/>.</param>
public sealed record ExtractShapeRow(string Name, string Digest, IReadOnlyList<string> Of);
