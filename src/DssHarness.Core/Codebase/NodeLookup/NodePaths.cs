namespace DssHarness.Core.Codebase.NodeLookup;

/// <summary>
/// How Node, TypeScript and the bundlers try a path an import of code gives, and a package's name: the extensions each tries
/// a path with and the ones that name a file, the files a path is tried as - as written, with each extension, as a
/// directory's manifest and then its <c>index</c> - the endings a path known only where a name is looked up is tried by, and
/// the address a name under a package asks what the package exports by. The one owner of those rules, beside the graph's
/// implementations: the reading of JavaScript and TypeScript, of a package's manifest, of the configurations that extend
/// one another, and the link's lookups of a project's mappings and of a package's own names read them here alike.
/// </summary>
internal static class NodePaths
{
    /// <summary>
    /// What begins the address an import of a name under a package asks what the package exports by (<see cref="Exported"/>),
    /// as Node and a bundler take its <c>exports</c>: no import of code writes it, so no import map's name and no directory's root
    /// meets it, and no name an import is tried as besides the one it writes picks a key.
    /// </summary>
    internal const string ExportsLookup = "exports:";

    /// <summary>
    /// The address <paramref name="specifier"/>, a name under a package, is asked of what the package exports by (what the
    /// reading of a package's manifest adds its <c>exports</c> under): itself after what begins the lookup's, as it is written,
    /// its backslashes read as slashes, as TypeScript joins it to the package's <c>.</c> (<c>src/compiler/path.ts</c>,
    /// <c>combinePaths</c>);
    /// <see langword="null"/> where it is a package's name alone, where what follows the name is a path of its own
    /// (<c>p//x</c>), which that join gives alone and no key writes, and where no package has the name: the alias <c>@/</c>,
    /// and a <c>#</c>, a name of the importing package's own (<see cref="CodeImportForms.Own"/>).
    /// </summary>
    /// <param name="lookup">What begins the lookup's addresses: <see cref="ExportsLookup"/>, or that of a configuration TypeScript extends (<c>tsconfig:</c>).</param>
    /// <param name="specifier">The name, as it is written.</param>
    internal static string? Exported(string lookup, string specifier)
    {
        var (package, under) = PackageExports.Split(specifier);

        return under.Length == 0 || CodeGraphTreeRoot.IsAbsolute(under) || PackageExports.IsOwnName(specifier) || package is [] or ['@', '/', ..] ? null : lookup + CodeGraphIds.Slashed(specifier);
    }

    /// <summary>The extensions a specifier that names a script already has, so no other is tried.</summary>
    internal static readonly HashSet<string> ScriptExtensions = new(StringComparer.OrdinalIgnoreCase) { ".js", ".jsx", ".mjs", ".cjs", ".ts", ".tsx", ".mts", ".cts", ".json", ".node" };

    /// <summary>The extensions TypeScript tries a path written with none with, in order.</summary>
    private static readonly string[] TypeScriptTries = [".ts", ".tsx", ".d.ts", ".js", ".jsx"];

    /// <summary>The extensions Node and its bundlers try a path written with none with, in order.</summary>
    private static readonly string[] NodeTries = [".js", ".jsx", ".mjs", ".cjs", ".ts", ".tsx", ".json"];

    /// <summary>The extensions either tries, TypeScript's first, each once.</summary>
    private static readonly string[] EitherTries = [.. TypeScriptTries.Union(NodeTries)];

    /// <summary>The extensions of what a module imports that is no script, imported as it is named: styles, images, markup, data.</summary>
    internal static readonly HashSet<string> AssetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".css", ".scss", ".sass", ".less", ".styl", ".svg", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".ico", ".bmp", ".html",
        ".htm", ".vue", ".svelte", ".astro", ".md", ".mdx", ".graphql", ".gql", ".wasm", ".txt", ".yaml", ".yml", ".toml", ".xml",
        ".woff", ".woff2", ".ttf", ".otf", ".eot", ".mp3", ".mp4", ".webm", ".wav", ".csv",
    };

    /// <summary>
    /// The places an import of <paramref name="specifier"/>, a path or a package's name, is looked for at, in order, each by the
    /// lookup that asks a directory what it is loaded as where the place is such a directory's manifest
    /// (<see cref="ExtractImport.Through"/>): the one rule of them, for what code writes and for what a
    /// package's <c>imports</c> name another package by.
    /// </summary>
    /// <param name="specifier">What is imported.</param>
    /// <param name="typescript">Whether it is tried as TypeScript tries a path (<see cref="Tried"/>).</param>
    /// <param name="node">Whether it is tried as Node does.</param>
    /// <param name="address">Whether it is a package's name, or one under it, rather than a path.</param>
    internal static IEnumerable<(string Target, string? Through)> Places(string specifier, bool typescript, bool node, bool address)
    {
        foreach (var target in TriedAsFile(specifier, typescript, node))
        {
            yield return (target, null);
        }

        // A directory's is what the package there says it is loaded as, then its index.
        if (TriedAsDirectory(specifier, typescript, node) is { Count: > 0 } indexes)
        {
            yield return (ManifestOf(specifier), CodeDirectoryLookups.Code);

            foreach (var target in indexes)
            {
                yield return (target, null);
            }
        }

        // A name under a package that says what it exports is asked of those as it is written, and of nothing else.
        if (address && Exported(ExportsLookup, specifier) is { } exported)
        {
            yield return (exported, null);
        }
    }

    /// <summary>
    /// The manifest of the directory <paramref name="directory"/> names, which says what a path that names the directory is
    /// loaded as (<see cref="FileExtract.DirectoryFiles"/>), as Node's <c>LOAD_AS_DIRECTORY</c>, TypeScript and the bundlers
    /// read it, before its index.
    /// </summary>
    /// <param name="directory">A path, or an address, that may name a directory, with or without a <c>/</c> at its end.</param>
    internal static string ManifestOf(string directory) => $"{directory.TrimEnd('/')}/package.json";

    /// <summary>
    /// What a path another file gives an import of code is tried as (<see cref="TriedGiven"/>), told by how the path ends
    /// (<see cref="ExtractEnding"/>), for a path known only where a name is looked up: a package's entry, what its directory is
    /// loaded as, what its <c>exports</c> and its <c>imports</c> give a name, a place of a project's mappings. Made of what
    /// <see cref="TriedGiven"/> gives a name of each ending, so the two are one rule, but that an
    /// ending is told by its case, as TypeScript tells it (<c>src/compiler/path.ts</c>, <c>fileExtensionIs</c>): a path with
    /// one in another is the file itself first.
    /// </summary>
    /// <param name="typescript">Whether TypeScript's code imports it (<see cref="ExtractImport.TypeScript"/>).</param>
    internal static IReadOnlyList<ExtractEnding> Endings(bool typescript) => typescript ? ToTypeScript : ToNode;

    private static readonly IReadOnlyList<ExtractEnding> ToTypeScript = EndingsTried(typescript: true);

    private static readonly IReadOnlyList<ExtractEnding> ToNode = EndingsTried(typescript: false);

    /// <summary>
    /// The files of the tree <paramref name="path"/>, one another file gives an import of code, is tried as, in order
    /// (<see cref="Endings"/>): a directory's, which a <c>/</c> ends and the tree's root is alone, its <c>index</c> with each extension.
    /// </summary>
    /// <param name="path">The path, from the tree's root.</param>
    /// <param name="typescript">Whether TypeScript's code imports it.</param>
    internal static IEnumerable<string> FilesOf(string path, bool typescript) => ExtractEnding.Files(Endings(typescript), path).Select(file => file.TrimStart('/'));

    /// <summary>
    /// The paths <paramref name="specifier"/>, a path another file gives an import of code, is tried as, in order, each once:
    /// for TypeScript's code as TypeScript tries it and then as Node does; for any other as Node loads it - the file as it is
    /// written first, whatever declarations stand beside it - and only then as TypeScript tries it, the source the file it names is
    /// yet to be built from.
    /// </summary>
    internal static IEnumerable<string> TriedGiven(string specifier, bool typescript)
        => typescript ? Tried(specifier, typescript: true, node: true)
            : Tried(specifier, typescript: false, node: true).Concat(Tried(specifier, typescript: true, node: true)).Distinct(StringComparer.Ordinal);

    private static IReadOnlyList<ExtractEnding> EndingsTried(bool typescript)
    {
        const string Name = "x";

        var tried = ScriptExtensions.Concat(AssetExtensions).Append("/").Append(string.Empty).Order(StringComparer.Ordinal)
            .Select(end => (End: end, Becomes: TriedGiven(Name + end, typescript).Select(path => path[Name.Length..]).ToList())).ToList();

        // Those a path is taken as it is with, together; every other with what it becomes; and the one every path has last.
        return
        [
            new ExtractEnding([.. tried.Where(one => AsItIs(one)).Select(one => one.End)], []),
            .. tried.Where(one => !AsItIs(one)).OrderBy(one => one.End.Length == 0).Select(one => new ExtractEnding([one.End], one.Becomes)),
        ];

        static bool AsItIs((string End, List<string> Becomes) one) => one.Becomes is [var only] && only == one.End;
    }

    /// <summary>
    /// The paths <paramref name="specifier"/> is tried as, in order, as TypeScript tries a TypeScript file's where
    /// <paramref name="typescript"/> and Node a JavaScript file's where <paramref name="node"/> (the reading of JavaScript and TypeScript) - as either
    /// may, TypeScript's first and each once, where both (<see cref="TriedGiven"/>): as written, then with
    /// each extension, then as a directory's <c>index</c> with each - a script's extension written, as written alone,
    /// TypeScript's source of it first; an asset's as written.
    /// </summary>
    internal static IEnumerable<string> Tried(string specifier, bool typescript, bool node)
        => TriedAsFile(specifier, typescript, node).Concat(TriedAsDirectory(specifier, typescript, node));

    /// <summary>Whether <paramref name="specifier"/> can name nothing but a directory: <c>.</c>, <c>..</c>, or a path a <c>/</c> ends.</summary>
    private static bool IsDirectory(string specifier) => specifier is "." or ".." || specifier.EndsWith('/');

    /// <summary>The extensions a path that writes none of its own is tried with (<see cref="Tried"/>).</summary>
    private static IReadOnlyList<string> Tries(bool typescript, bool node) => typescript && node ? EitherTries : typescript ? TypeScriptTries : NodeTries;

    /// <summary>The paths <paramref name="specifier"/> is tried as where it names a directory: its <c>index</c> with each extension (<see cref="Tried"/>); none where it writes the extension of a script or an asset, which names a file.</summary>
    private static IReadOnlyList<string> TriedAsDirectory(string specifier, bool typescript, bool node)
        => !IsDirectory(specifier) && ExtensionOf(specifier) is var extension && (ScriptExtensions.Contains(extension) || AssetExtensions.Contains(extension)) ? []
            : [.. Tries(typescript, node).Select(added => $"{specifier.TrimEnd('/')}/index{added}")];

    /// <summary>The paths <paramref name="specifier"/> is tried as where it names a file (<see cref="Tried"/>): none where it can name a directory alone.</summary>
    private static IEnumerable<string> TriedAsFile(string specifier, bool typescript, bool node)
    {
        if (IsDirectory(specifier))
        {
            yield break;
        }

        var extension = ExtensionOf(specifier);

        if (ScriptExtensions.Contains(extension))
        {
            var stem = specifier[..^extension.Length];

            // TypeScript names the file it compiles to: its source is tried first.
            if (typescript)
            {
                foreach (var source in extension.ToLowerInvariant() switch
                {
                    ".js" => [".ts", ".tsx", ".d.ts"],
                    ".jsx" => [".tsx"],
                    ".mjs" => [".mts", ".d.mts"],
                    ".cjs" => [".cts", ".d.cts"],
                    _ => (string[])[],
                })
                {
                    yield return stem + source;
                }
            }

            yield return specifier;
            yield break;
        }

        yield return specifier;

        if (AssetExtensions.Contains(extension))
        {
            yield break;
        }

        foreach (var added in Tries(typescript, node))
        {
            yield return specifier + added;
        }
    }

    /// <summary>The extension of the file <paramref name="specifier"/> names, with its dot; empty where it has none.</summary>
    internal static string ExtensionOf(string specifier)
    {
        var name = specifier[(specifier.LastIndexOf('/') + 1)..];
        return name.LastIndexOf('.') is var dot and > 0 ? name[dot..] : string.Empty;
    }
}
