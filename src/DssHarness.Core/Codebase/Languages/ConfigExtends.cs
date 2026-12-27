using System.Text.Json;
using DssHarness.Core.Codebase.NodeLookup;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The tool that reads a configuration file's <c>extends</c>, as <see cref="ConfigExtends.ReaderOf"/> tells it by the file's path.</summary>
internal enum ExtendsReader
{
    /// <summary>No tool this reading knows by the file's name: the file's own format reads its <c>extends</c> (<see cref="DataReferences"/>).</summary>
    None,

    /// <summary>ESLint's legacy configuration, eslintrc.</summary>
    Eslint,

    /// <summary>stylelint's configuration.</summary>
    Stylelint,

    /// <summary>A TypeScript project's configuration, or a JavaScript one's.</summary>
    TypeScript,

    /// <summary>Babel's configuration.</summary>
    Babel,
}

/// <summary>What one <c>extends</c> names, as the tool that reads it finds the file: the targets it tries, in turn, each standing in for the one before it.</summary>
/// <param name="Form">How each target is read: <see cref="CodeImportForms.Relative"/>, a path from the configuration's directory, <see cref="CodeImportForms.Address"/>, an address the tree's package roots resolve, <see cref="CodeImportForms.Machine"/>, an absolute path of the machine the link reads from where the tree stands, or <see cref="CodeImportForms.Own"/>, a name of the package's own its nearest <c>package.json</c>'s <c>imports</c> give, by the tool's lookup each target says.</param>
/// <param name="Tried">The targets, in the order the tool tries them.</param>
internal sealed record ExtendsRun(string Form, IReadOnlyList<ExtendsTarget> Tried)
{
    /// <summary>
    /// The import of one target a run tries, as the reader that holds the configuration names it - a project file's, a
    /// data file's - the one shape of every such import: what a tool loads as configuration lends the configuration none of
    /// its names, so the import makes none visible (<see cref="ExtractImport.Show"/> lets none), and no reference is looked
    /// for through it, whichever format the configuration is written in.
    /// </summary>
    /// <param name="form">How the target is read (<see cref="ExtractImport.Form"/>).</param>
    /// <param name="target">The target, as the reader names it.</param>
    /// <param name="line">The line the <c>extends</c> is written on.</param>
    /// <param name="through">The lookup the target is tried by (<see cref="ExtendsTarget.Through"/>).</param>
    /// <param name="fallback">Whether it stands in for the target tried before it (<see cref="ExtractImport.Fallback"/>).</param>
    public static ExtractImport Import(string form, string target, int line, string? through, bool fallback)
        => new(form, target, line) { Through = through, Show = [], Fallback = fallback };
}

/// <summary>One target a tool tries an <c>extends</c> as.</summary>
/// <param name="Named">The path or the address.</param>
/// <param name="Through">
/// The lookup by which the target, a directory's <c>package.json</c>, says what the directory is loaded as, where that is what is
/// tried, or, of a name of the package's own, the tool's lookup that takes what its <c>imports</c> give it
/// (<see cref="ExtractImport.Through"/>); <see langword="null"/> where the target is the file itself.
/// </param>
internal readonly record struct ExtendsTarget(string Named, string? Through = null)
{
    /// <summary>The target that is the file <paramref name="named"/> itself.</summary>
    public static implicit operator ExtendsTarget(string named) => new(named);
}

/// <summary>
/// Which tool reads a configuration file's <c>extends</c> - the one rule, told by the file's path as each tool names the
/// files it reads - and what each finds a value of it as: a path beside the configuration, or a package the tree's package
/// roots resolve (<see cref="NpmExtractor"/>), each as that tool's own source resolves it. A file no tool here names is read
/// by its format alone (<see cref="ExtendsReader.None"/>).
/// </summary>
/// <remarks>
/// <para>
/// ESLint's legacy configuration (@eslint/eslintrc 3.3.1, <c>lib/config-array-factory.js</c>): the files
/// <c>configFilenames</c> lists that are data - <c>.eslintrc.json</c>, <c>.eslintrc.yaml</c>, <c>.eslintrc.yml</c> and
/// <c>.eslintrc</c>. <c>_loadExtends</c> takes a value beginning <c>eslint:</c> for a configuration of ESLint's own, no file;
/// <c>_loadExtendedPluginConfig</c> one beginning <c>plugin:</c> for a configuration of the plugin named between it and the
/// last <c>/</c>, which <c>_loadPlugin</c> loads by its package's name (<c>naming.normalizePackageName</c> with the prefix
/// <c>eslint-plugin</c>) - none where there is no <c>/</c>, or the plugin is named by a path; and
/// <c>_loadExtendedShareableConfig</c> any other: a path where it begins <c>./</c> or <c>../</c> (<c>isFilePath</c>), or is
/// absolute - the machine's, the tree's file where the tree's root begins it - a path from the configuration's directory where it begins with another
/// <c>.</c>, and else a package by its name with the prefix <c>eslint-config</c>: <c>airbnb</c> is
/// <c>eslint-config-airbnb</c>, <c>@scope</c> is <c>@scope/eslint-config</c>, <c>@scope/x</c> is
/// <c>@scope/eslint-config-x</c> (<c>lib/shared/naming.js</c>, <c>normalizePackageName</c>). Each is found by Node's
/// <c>require.resolve</c> from the configuration (<c>lib/shared/relative-module-resolver.js</c>, <c>resolve</c>): a path as
/// the file, then with <c>.js</c> and with <c>.json</c>, then as a directory - the <c>main</c> of its <c>package.json</c>, tried
/// the same way, then its <c>index.js</c> and <c>index.json</c> (Node's <c>LOAD_AS_DIRECTORY</c>); a
/// package's name alone its entry, and a name under it a file of its directory tried the same way.
/// </para>
/// <para>
/// stylelint's (cosmiconfig 9.0.0's search places for <c>stylelint</c>, <c>src/defaults.ts</c>; stylelint 16.10.0,
/// <c>lib/augmentConfig.mjs</c>, <c>loadExtendedConfig</c>): <c>.stylelintrc.json</c>, <c>.stylelintrc.yaml</c>,
/// <c>.stylelintrc.yml</c>, <c>.stylelintrc</c> and the same under <c>.config/</c> without their leading dot. A value is
/// found from the configuration's directory as written, then with <c>.js</c>, <c>.json</c>, <c>/index.js</c> and
/// <c>/index.json</c> after it (<c>lib/utils/resolveSilent.mjs</c>, <c>resolveSilent</c>) - from the machine's root where it is absolute - a
/// path where it begins <c>./</c> or <c>../</c>; where it is <c>.</c> or <c>..</c>, that directory's <c>index.js</c> and
/// <c>index.json</c>, the two of the five that are paths; and else a package by its name, never given a prefix. Each of the five
/// is a module's name of its own (import-meta-resolve's <c>resolve</c>), so one under a package that has <c>exports</c> is
/// asked of them in its own turn. Last, where none is a file, the value as Node's <c>require.resolve</c> finds it
/// (<c>resolveFrom.silent</c>) - but an absolute one: what those did not try is the <c>main</c> of its directory's <c>package.json</c>.
/// A value that begins with a <c>#</c> (<see cref="PackageExports.IsOwnName"/>) is, each of the five, a name of the configuration's
/// own package, which the <c>imports</c> of the nearest <c>package.json</c> over it give (import-meta-resolve's
/// <c>packageImportsResolve</c>, Node's <c>LOAD_PACKAGE_IMPORTS</c> after it): a file of the package as written, a package's name
/// as Node's <c>require.resolve</c> finds one (<see cref="OwnGiven"/>).
/// </para>
/// <para>
/// TypeScript's (6.0.3): <c>tsconfig.json</c>, <c>jsconfig.json</c>, and a name of either beginning that ends <c>.json</c>
/// (<c>tsconfig.base.json</c>, <c>tsconfig.app.json</c>), the names the frameworks give the configurations they make. A
/// value, its backslashes read as slashes, is a path where it begins <c>./</c> or <c>../</c> - the file, then with
/// <c>.json</c> where it does not end so - and so where it is a disk's, from the machine's root (<c>src/compiler/commandLineParser.ts</c>,
/// <c>getExtendsConfigPath</c>, <c>isRootedDiskPath</c>); any other is a module, found as <c>nodeNextJsonConfigResolver</c> finds one
/// (<c>src/compiler/moduleNameResolver.ts</c>): <c>.</c> and <c>..</c> the directory they name, by the <c>tsconfig</c> field of
/// its <c>package.json</c>, then its <c>tsconfig.json</c>
/// (<c>normalizePathForCJSResolution</c>, <c>nodeLoadModuleByRelativeName</c>); a package's name alone by the files its <c>exports</c> give <c>.</c>, alone,
/// where it has <c>exports</c>, else by its <c>tsconfig</c> field, then its <c>tsconfig.json</c>
/// (<c>loadNodeModuleFromDirectoryWorker</c>, <c>readPackageJsonTSConfigField</c>) - which the package's roots under
/// <see cref="TypeScriptLookup"/> hold (<see cref="TypeScriptRoots"/>); a name under a package by what the
/// key of its <c>exports</c> it picks gives it, where it has them (<see cref="PackageExports"/>), else by what its
/// <c>typesVersions</c> map it to, each place they give tried as a directory by what they map <c>tsconfig</c> to from it first
/// (<c>loadModuleFromSpecificNodeModulesDirectory</c>'s loader) - but the package's own directory by its <c>tsconfig</c> field,
/// as <c>.</c>'s is (<see cref="ExtractAddressRoot.DirectoryLookup"/>; <c>loadNodeModuleFromDirectoryWorker</c> reads the field
/// only where what it tries is the package's directory), and no place by a <c>package.json</c> of its own, which the loader
/// never asks -, where the directory the name names holds no <c>package.json</c> of its own - which, where the
/// package writes no <c>exports</c> at all, is looked for first and leaves them unasked (<c>loadModuleFromSpecificNodeModulesDirectory</c>) - as they map the file a directory's <c>tsconfig</c> field names, or its <c>tsconfig</c>, before
/// it is tried (<c>readPackageJsonTypesVersionPaths</c>) - else the file of its directory with <c>.json</c> standing in for the extension TypeScript takes off
/// (<c>loadModuleFromFile</c>, <c>tryAddingExtensions</c>: <c>.json</c> kept, <c>.ts</c>, <c>.d.ts</c> and <c>.js</c>
/// changed to it), then with <c>.json</c> after it, then the directory it names: by its own <c>package.json</c>, as <c>..</c>'s
/// is, where that is looked for first, else by what the package's <c>typesVersions</c> map <c>tsconfig</c> to from it - the
/// package's own directory by its <c>tsconfig</c> field -, as
/// TypeScript asks them with the package's own <c>package.json</c> for each directory under it (<c>loadNodeModuleFromDirectoryWorker</c>),
/// then by its <c>tsconfig.json</c>. A value that begins with a <c>#</c>
/// (<see cref="PackageExports.IsOwnName"/>) is a name of the configuration's own package (<c>loadModuleFromImports</c>): what the
/// <c>imports</c> of the nearest <c>package.json</c> over it give, as <see cref="OwnGiven"/> takes each target.
/// </para>
/// <para>
/// Babel's (@babel/core 7.26.0): of the files <c>ROOT_CONFIG_FILENAMES</c> and <c>RELATIVE_CONFIG_FILENAMES</c> list, those
/// <c>readConfig</c> reads with json5 rather than as code - <c>.babelrc</c>, <c>.babelrc.json</c> and <c>babel.config.json</c>
/// (<c>src/config/files/configuration.ts</c>) - and a <c>package.json</c>'s <c>babel</c> (<c>packageToBabelConfig</c>). Its
/// <c>extends</c>, a string, is found by <c>require.resolve(name, { paths: [dirname] })</c> (<c>loadConfig</c>), with no prefix:
/// a path where it begins <c>./</c> or <c>../</c>, or is absolute, as Node tries one; a package's name else. Each preset and
/// plugin named by a string, alone or first of a list (<c>src/config/config-descriptors.ts</c>, <c>createDescriptor</c>), is
/// named first as <c>standardizeName</c> names it (<c>src/config/files/plugins.ts</c>) and then found so, from the
/// configuration's directory: an absolute path as it is; a name that begins with none of <c>@</c>, <c>module:</c>, a name and a
/// <c>/</c>, and <c>babel-plugin-</c> (or <c>babel-preset-</c>) given that prefix - <c>./x</c> and <c>x/y</c> begin with a name and
/// a <c>/</c>; <c>@babel/x</c>, where <c>x</c> begins with no <c>plugin-</c> (<c>preset-</c>) and holds no <c>/</c> after its
/// first character, <c>@babel/plugin-x</c>; <c>@o/x</c> of another scope, where <c>x</c> holds no <c>/</c> after its first
/// character and its first name holds no <c>babel-plugin</c> followed by <c>-</c>, <c>/</c> or the end,
/// <c>@o/babel-plugin-x</c>; <c>@o</c> alone, but <c>@babel</c>, <c>@o/babel-plugin</c>; and a <c>module:</c> before it taken
/// off. Every place Babel reads options is read (<c>src/config/config-chain.ts</c>, <c>makeChainWalker</c>): the
/// configuration, each <c>env</c>'s, each of its <c>overrides</c> and each of those's <c>env</c>'s - which applies to a file is
/// the run's to say. Its <c>browserslistConfigFile</c> is a path from the configuration's directory
/// (<c>src/config/resolve-targets.ts</c>, <c>resolveBrowserslistConfigFile</c>: <c>path.resolve(configFileDir, ...)</c>).
/// </para>
/// </remarks>
internal static class ConfigExtends
{
    /// <summary>
    /// What begins the addresses a package's roots give TypeScript's own lookup of a configuration by: the package's name a
    /// whole root's, and a name under it the one root's of its <c>exports</c>, or, where it has none, the one of what its
    /// <c>typesVersions</c> map (<see cref="TypeScriptRoots"/>). No import of code writes it, so no other reader's address meets these roots.
    /// </summary>
    public const string TypeScriptLookup = "tsconfig:";

    /// <summary>
    /// What begins the address the directory root of a package with no <c>exports</c> gives TypeScript's own lookup of a
    /// configuration by a name under the package - each file it tries the name as (<see cref="TypeScriptFile"/>); no root
    /// of <see cref="TypeScriptLookup"/> meets it.
    /// </summary>
    public const string TypeScriptFiles = "tsconfig-file:";

    /// <summary>
    /// What begins the address the directory root of a package that writes no <c>exports</c> gives TypeScript's own lookup of a
    /// configuration by a name under the package, for the <c>package.json</c> of the directory the name names: TypeScript looks
    /// for that one first, and takes what it gives, only where the package writes no <c>exports</c>
    /// (<c>loadModuleFromSpecificNodeModulesDirectory</c>), so no root of a package that writes them meets it.
    /// </summary>
    public const string TypeScriptNested = "tsconfig-nested:";

    /// <summary>
    /// What begins the address the root of what a package with no <c>exports</c> that are truthy maps <c>tsconfig</c> to by its
    /// <c>typesVersions</c> gives TypeScript's own lookup of a configuration by a name under the package: the directory the name
    /// names, from which they are asked for it (<see cref="ExtractAddressRoot.Index"/>), as TypeScript asks them for that
    /// directory's index with the package's own <c>package.json</c> (<c>loadNodeModuleFromDirectoryWorker</c>) - but where the
    /// directory holds a <c>package.json</c> of its own and the package writes no <c>exports</c>, which answers in their stead.
    /// </summary>
    public const string TypeScriptIndex = "tsconfig-index:";

    /// <summary>The name TypeScript's lookup of a configuration asks a directory's index by (<c>loadNodeModuleFromDirectoryWorker</c>'s <c>indexPath</c>).</summary>
    private const string TypeScriptIndexName = "tsconfig";

    /// <summary>
    /// The conditions TypeScript's lookup of a configuration takes in a package's <c>exports</c>: the ones
    /// <c>getConditions</c> gives a <c>require</c> of <c>node16</c>/<c>nodenext</c> (<c>nodeNextJsonConfigResolver</c> asks
    /// with no <c>EsmMode</c>), and <c>default</c>; a <c>types@</c> key besides where TypeScript is in its range
    /// (<see cref="TypeScriptVersionRange"/>).
    /// </summary>
    private static readonly HashSet<string> TypeScriptConditions = new(StringComparer.Ordinal) { "require", "types", "node", "default" };

    /// <summary>
    /// The file TypeScript's lookup of a configuration takes a path as, adding no extension (<c>loadFileNameFromPackageJsonField</c>,
    /// <c>loadModuleFromFileNoImplicitExtensions</c>, <c>tryAddingExtensions</c>): the path where it ends <c>.json</c>, and with
    /// <c>.json</c> in place of a <c>.d.ts</c>, <c>.ts</c> or <c>.js</c> at its end; none where it ends otherwise - as one whose
    /// last segment holds no <c>.</c>, which TypeScript takes as none, does.
    /// </summary>
    private static readonly IReadOnlyList<ExtractEnding> TypeScriptEndings = [new([".json", ".d.ts", ".ts", ".js"], [".json"])];

    /// <summary>
    /// The files TypeScript's lookup of a configuration tries a path as, with no manifest of its directory asked
    /// (<c>loadModuleFromFile</c>, then <c>loadNodeModuleFromDirectoryWorker</c>'s index): the file it takes the path as
    /// (<see cref="TypeScriptEndings"/>), then the path with <c>.json</c> after it, then, last, its directory's
    /// <c>tsconfig.json</c>.
    /// </summary>
    private static readonly IReadOnlyList<ExtractEnding> TypeScriptTried =
    [
        .. TypeScriptEndings.SelectMany(ending => ending.Ends.Select(end => new ExtractEnding([end], [.. ending.Becomes, $"{end}.json", $"{end}/tsconfig.json"]))),
        new([string.Empty], [".json", "/tsconfig.json"]),
    ];

    /// <summary>What ESLint's plugin configurations begin with.</summary>
    private const string Plugin = "plugin:";

    /// <summary>What Node tries a directory's path as.</summary>
    private static readonly string[] NodeIndexes = ["/index.js", "/index.json"];

    /// <summary>What Node tries a path, or a name under a package, as - after the name as written - as ESLint's <c>require.resolve</c> and stylelint's <c>resolveSilent</c> do.</summary>
    private static readonly string[] NodeTried = [".js", ".json", .. NodeIndexes];

    /// <summary>The file of ESLint's legacy configuration that no extension names the format of, which it reads as YAML once its comments are blanked (<see cref="BlanksComments"/>).</summary>
    private const string EslintLegacy = ".eslintrc";

    /// <summary>The data files ESLint's legacy configuration is read from.</summary>
    private static readonly HashSet<string> EslintFiles = new(StringComparer.Ordinal) { ".eslintrc.json", ".eslintrc.yaml", ".eslintrc.yml", EslintLegacy };

    /// <summary>The data files stylelint's configuration is read from, by their names in the directory searched.</summary>
    private static readonly HashSet<string> StylelintFiles = new(StringComparer.Ordinal) { ".stylelintrc.json", ".stylelintrc.yaml", ".stylelintrc.yml", ".stylelintrc" };

    /// <summary>The data files stylelint's configuration is read from under the directory searched's <c>.config/</c>.</summary>
    private static readonly HashSet<string> StylelintConfigFiles = new(StringComparer.Ordinal) { "stylelintrc.json", "stylelintrc.yaml", "stylelintrc.yml", "stylelintrc" };

    /// <summary>
    /// Babel's configuration file of no extension, which it reads as JSON5 (@babel/core 7.26.0, <c>configuration.ts</c>,
    /// <c>readConfigJSON5</c>) - the JSON reader claims it, its JSON5 its limit as a <c>.json5</c> file's is.
    /// </summary>
    public const string BabelLegacy = ".babelrc";

    /// <summary>The data files Babel's configuration is read from: those of its configuration files it reads with json5 rather than as code.</summary>
    private static readonly HashSet<string> BabelFiles = new(StringComparer.Ordinal) { BabelLegacy, ".babelrc.json", "babel.config.json" };

    /// <summary>
    /// The names of the data files no extension names the format of that their tools read as YAML, which the YAML reader
    /// claims: ESLint's <c>.eslintrc</c> (@eslint/eslintrc 3.3.1, <c>config-array-factory.js</c>, <c>loadLegacyConfigFile</c>:
    /// js-yaml's <c>load</c> once strip-json-comments has blanked its comments, <see cref="BlanksComments"/>), and stylelint's
    /// <c>.stylelintrc</c>, and <c>stylelintrc</c> under a <c>.config</c> directory (cosmiconfig 9.0.0, <c>loaders.ts</c>: a file of
    /// no extension read by <c>loadYaml</c>, js-yaml's <c>load</c>) - a file of that name elsewhere, which stylelint does not
    /// read, read as YAML all the same, its <c>extends</c> as any other file's.
    /// </summary>
    public static IReadOnlyList<string> YamlWithoutExtension { get; } = [EslintLegacy, ".stylelintrc", "stylelintrc"];

    /// <summary>
    /// Whether the file at <paramref name="path"/> is read with its comments blanked before YAML reads it, as its tool reads it:
    /// ESLint's <c>.eslintrc</c>, whose comments strip-json-comments blanks (<see cref="JsonCommentsBlanked"/>) - so a
    /// configuration written as JSON with comments reads as YAML, and a <c>//</c> or <c>/*</c> outside a <c>"</c> string blanks
    /// what follows it, a single-quoted string's or an unquoted value's among them, as ESLint reads it.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree's root with forward separators.</param>
    public static bool BlanksComments(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return CodeGraphIds.FileName(path) == EslintLegacy;
    }

    /// <summary>
    /// The members of a package's <c>package.json</c> a tool reads as its configuration, each with that tool: ESLint's
    /// <c>eslintConfig</c> (@eslint/eslintrc 3.3.1, <c>config-array-factory.js</c>, <c>loadPackageJSONConfigFile</c>, the
    /// manifest's directory the one its <c>extends</c> is found from, as an <c>.eslintrc</c>'s), stylelint's
    /// <c>stylelint</c> (16.10.0, cosmiconfig's <c>packageProp</c>, its module's name) and Babel's <c>babel</c> (@babel/core
    /// 7.26.0, <c>configuration.ts</c>, <c>packageToBabelConfig</c>: an object, of the manifest's directory) - what each names
    /// found as <see cref="Named"/> finds it.
    /// </summary>
    public static IReadOnlyList<(string Member, ExtendsReader Reader)> PackageMembers { get; } = [("eslintConfig", ExtendsReader.Eslint), ("stylelint", ExtendsReader.Stylelint), ("babel", ExtendsReader.Babel)];

    /// <summary>The tool that reads the <c>extends</c> of the file at <paramref name="path"/>: the one rule of it.</summary>
    /// <param name="path">The file's path, relative to the tree's root with forward separators.</param>
    public static ExtendsReader ReaderOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var name = CodeGraphIds.FileName(path);

        return EslintFiles.Contains(name) ? ExtendsReader.Eslint
            : StylelintFiles.Contains(name) || (StylelintConfigFiles.Contains(name) && (path == $".config/{name}" || path.EndsWith($"/.config/{name}", StringComparison.Ordinal))) ? ExtendsReader.Stylelint
            : (name.StartsWith("tsconfig.", StringComparison.Ordinal) || name.StartsWith("jsconfig.", StringComparison.Ordinal)) && name.EndsWith(".json", StringComparison.Ordinal) ? ExtendsReader.TypeScript
            : BabelFiles.Contains(name) ? ExtendsReader.Babel
            : ExtendsReader.None;
    }

    /// <summary>
    /// What <paramref name="configuration"/>, a JSON object a tool reads as its configuration - its file's, or a member of a
    /// <c>package.json</c> (<see cref="PackageMembers"/>) - names by the members that tool reads as names of files, each found as
    /// it finds it, with the line it is written on: ESLint's, stylelint's and TypeScript's, what its <c>extends</c> names at each
    /// place that tool reads one (<see cref="Extended"/>); Babel's, at each place it reads options - the configuration, each
    /// <c>env</c>'s, each of its <c>overrides</c> and each of those's <c>env</c>'s, the run's to choose among - the
    /// <c>extends</c> where it is a string, each preset and plugin named by a string alone or first of a list, and the
    /// <c>browserslistConfigFile</c> - but one from a disk's own directory (<c>C:x</c>), which no tree says. None of a value
    /// that is no object.
    /// </summary>
    /// <param name="reader">The tool that reads it; never <see cref="ExtendsReader.None"/>.</param>
    /// <param name="configuration">The configuration's value.</param>
    public static IEnumerable<(ExtendsRun Run, int Line)> Named(ExtendsReader reader, JsonOutlineValue? configuration)
    {
        if (configuration is not { Kind: JsonValueKind.Object })
        {
            yield break;
        }

        if (reader != ExtendsReader.Babel)
        {
            foreach (var found in Extended(reader, configuration, (value, name) => value[name], value => value.Items, value => value.NonEmpty is { } written ? (written, value.Line) : null))
            {
                yield return found;
            }

            yield break;
        }

        foreach (var options in BabelPlaces(configuration))
        {
            if (options["extends"] is { Kind: JsonValueKind.String } extended && Read(reader, extended.Text!) is { } parent)
            {
                yield return (parent, extended.Line);
            }

            foreach (var (member, type) in new[] { ("presets", "preset"), ("plugins", "plugin") })
            {
                foreach (var item in options[member]?.Items ?? [])
                {
                    // An item is a name, or a list whose first item is one; an object or a function a value of the file's own.
                    if ((item.Kind == JsonValueKind.Array ? item.Items is [var first, ..] ? first : null : item) is { NonEmpty: { } named } at
                        && BabelRequest(BabelStandardized(named, type)) is { } run)
                    {
                        yield return (run, at.Line);
                    }
                }
            }

            if (options["browserslistConfigFile"] is { NonEmpty: { } file } given && !(CodeGraphTreeRoot.IsRooted(file) && !CodeGraphTreeRoot.IsAbsolute(file)))
            {
                var path = CodeGraphIds.Slashed(file);

                yield return (new ExtendsRun(CodeImportForms.OfPath(path), [path]), given.Line);
            }
        }
    }

    /// <summary>
    /// What <paramref name="written"/>, a value of a configuration's <c>extends</c>, names as <paramref name="reader"/> finds it;
    /// <see langword="null"/> where it names no file - a configuration of the tool's own, an ESLint plugin named by a path, a
    /// value it refuses. A path of the machine's, absolute, is one its import names as the machine's
    /// (<see cref="CodeImportForms.Machine"/>), whether the tree holds it being the link's to say.
    /// </summary>
    /// <param name="reader">The tool that reads it; never <see cref="ExtendsReader.None"/>, whose files their format reads.</param>
    /// <param name="written">The value, or an item of its list, as the file holds it.</param>
    public static ExtendsRun? Read(ExtendsReader reader, string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        if (string.IsNullOrWhiteSpace(written))
        {
            return null;
        }

        return reader switch
        {
            ExtendsReader.Eslint => Eslint(written),
            ExtendsReader.Stylelint => Stylelint(written),
            ExtendsReader.TypeScript => TypeScript(written),
            ExtendsReader.Babel => BabelRequest(written),
            _ => throw new ArgumentOutOfRangeException(nameof(reader), reader, "a file no tool reads is read by its format"),
        };
    }

    /// <summary>
    /// Adds the roots under which the package <paramref name="name"/> answers TypeScript's own lookup of a configuration
    /// (<c>loadModuleFromSpecificNodeModulesDirectory</c>, <c>loadModuleFromExports</c>). Where its <c>exports</c> are
    /// truthy, they alone, under <see cref="TypeScriptLookup"/>: the name gets what they give <c>.</c> - the whole value
    /// where it is a string, a list or an object with no key beginning <c>.</c>, else its <c>.</c> - and a name under it what
    /// the key it picks gives (<see cref="ProjectRoots.AddExports"/>). Each target is taken as TypeScript takes one
    /// (<see cref="TypeScriptTargets"/>, <see cref="TypeScriptEndings"/>). Where they are not - none, <c>null</c>,
    /// <c>false</c>, <c>0</c> or <c>""</c> - the name gets what its directory is tried as (<see cref="TypeScriptOwn"/>), then its
    /// <c>tsconfig.json</c>; and a name under it what its <c>typesVersions</c> map it to (<see cref="TypesVersions"/>), under
    /// <see cref="TypeScriptLookup"/>, each place they give tried as a directory by what they map <c>tsconfig</c> to from it too,
    /// as TypeScript tries each with the package's own <c>package.json</c> (<see cref="ExtractAddressRoot.MappedIndex"/>), the
    /// package's own directory as its <c>tsconfig</c> field gives it (<see cref="TypeScriptOwn"/>,
    /// <see cref="ExtractAddressRoot.DirectoryLookup"/>), here and from the directory a name names alike - but where the directory it names holds a <c>package.json</c> of its own and the package
    /// writes no <c>exports</c>, a <c>null</c> among them, for that one is looked for first and answers alone
    /// (<see cref="ExtractAddressRoot.NestedFirst"/>) - then the package's directory under <see cref="TypeScriptFiles"/> - asked too where the tree
    /// holds no file the name is mapped to, which TypeScript, whose pattern decides, refuses the configuration for - and, for the
    /// directory a name under it names, its <c>package.json</c> under <see cref="TypeScriptNested"/> where the package writes no
    /// <c>exports</c>, and what its <c>typesVersions</c> map <c>tsconfig</c> to from there under <see cref="TypeScriptIndex"/>,
    /// left to that <c>package.json</c> as the name is.
    /// </summary>
    /// <param name="roots">The package's roots.</param>
    /// <param name="name">The package's name.</param>
    /// <param name="manifest">Its <c>package.json</c>'s value.</param>
    public static void TypeScriptRoots(ProjectRoots roots, string name, JsonOutlineValue manifest)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(manifest);

        var exports = manifest["exports"];

        if (!Truthy(exports))
        {
            foreach (var file in TypeScriptOwn(manifest).Append("tsconfig.json"))
            {
                roots.AddOne(TypeScriptLookup + name, file);
            }

            var versions = TypesVersions(manifest);

            if (versions is not null)
            {
                roots.AddMappings($"{TypeScriptLookup}{name}/", versions, nestedFirst: exports is null, mappedIndex: TypeScriptIndexName, directoryLookup: CodeDirectoryLookups.Configuration);
            }

            roots.AddDirectory($"{TypeScriptFiles}{name}/", ".");

            if (exports is null)
            {
                roots.AddDirectory($"{TypeScriptNested}{name}/", ".");
            }

            if (versions is not null)
            {
                roots.AddMappings($"{TypeScriptIndex}{name}/", versions, nestedFirst: exports is null, index: TypeScriptIndexName, directoryLookup: CodeDirectoryLookups.Configuration);
            }

            return;
        }

        if (Entry(exports) is { } entry && Truthy(entry))
        {
            foreach (var file in TypeScriptTargets(entry).Where(PackageExports.IsTarget).SelectMany(target => ExtractEnding.Files(TypeScriptEndings, target)))
            {
                roots.AddOne(TypeScriptLookup + name, file);
            }
        }

        // One value of each key, its last at its first's place, as JavaScript's objects keep a key written twice.
        roots.AddExports($"{TypeScriptLookup}{name}/", Keys(exports!), TypeScriptTargets, TypeScriptEndings);
    }

    /// <summary>
    /// The value of <paramref name="exports"/>, a package's, that is the package's own entry, which its name alone asks for: all
    /// of them where they are a string, a list, or an object with no key beginning <c>.</c>, whose keys are conditions; else
    /// what their <c>.</c> gives, its last where it is written twice; <see langword="null"/> where they give none. The one rule
    /// of it, for an import of code and for TypeScript's lookup of a configuration alike.
    /// </summary>
    /// <param name="exports">The package's <c>exports</c>; <see langword="null"/> where it has none.</param>
    internal static JsonOutlineValue? Entry(JsonOutlineValue? exports)
        => exports is { Kind: JsonValueKind.String or JsonValueKind.Array } || (exports is { Kind: JsonValueKind.Object } && !exports.Properties!.Any(property => property.Name.StartsWith('.'))) ? exports
            : exports?["."];

    /// <summary>
    /// The strings TypeScript's lookup of a configuration takes as the targets of a value of <c>exports</c>, in its order
    /// (<c>getLoadModuleFromTargetExportOrImport</c>): a list's items one by one; of an object, the values of
    /// <see cref="TypeScriptConditions"/> and of a <c>types@</c> key whose range holds the newest TypeScript served (<see cref="TypeScriptCompilers.Newest"/>), in the order it writes
    /// them, the next tried where one gives no file; <c>null</c> none, and nothing after it is tried; every other value none.
    /// </summary>
    private static IEnumerable<string> TypeScriptTargets(JsonOutlineValue value)
    {
        var pending = new Stack<JsonOutlineValue>();
        pending.Push(value);

        while (pending.TryPop(out var next))
        {
            switch (next.Kind)
            {
                case JsonValueKind.Null:
                    yield break;

                case JsonValueKind.String:
                    yield return next.Text!;
                    break;

                // What it holds pushed last first, so the first is read next.
                case JsonValueKind.Array:
                    for (var at = next.Items!.Count - 1; at >= 0; at--)
                    {
                        pending.Push(next.Items[at]);
                    }

                    break;

                case JsonValueKind.Object:
                    var taken = Keys(next).Where(key => TypeScriptConditions.Contains(key.Name) || (key.Name.StartsWith("types@", StringComparison.Ordinal) && TypeScriptVersionRange.Holds(key.Name["types@".Length..], TypeScriptCompilers.Newest))).ToList();

                    for (var at = taken.Count - 1; at >= 0; at--)
                    {
                        pending.Push(taken[at].Value);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// An object's keys - none of any other value - in the order the file writes them, a key written twice once, at its first place, with its last
    /// value, as JavaScript's objects keep it. JavaScript puts the keys that are array indexes first (<c>getOwnKeys</c>),
    /// but none of them is a condition or begins <c>.</c>, so where they stand changes nothing TypeScript takes.
    /// </summary>
    internal static IReadOnlyList<(string Name, JsonOutlineValue Value)> Keys(JsonOutlineValue value)
    {
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        var keys = new List<(string Name, JsonOutlineValue Value)>();

        foreach (var property in value.Properties ?? [])
        {
            if (at.TryGetValue(property.Name, out var place))
            {
                keys[place] = (property.Name, property.Value);
            }
            else
            {
                at[property.Name] = keys.Count;
                keys.Add((property.Name, property.Value));
            }
        }

        return keys;
    }

    /// <summary>Whether JavaScript takes <paramref name="value"/> as true, as TypeScript asks of a package's <c>exports</c>: none, <c>null</c>, <c>false</c>, a number that is 0 and <c>""</c> are not.</summary>
    private static bool Truthy(JsonOutlineValue? value)
        => value?.Kind switch
        {
            null or JsonValueKind.Null or JsonValueKind.False => false,
            JsonValueKind.String => value.Text is { Length: > 0 },
            JsonValueKind.Number => !(double.TryParse(value.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) && number == 0),
            _ => true,
        };

    /// <summary>Whether <paramref name="written"/> begins <c>./</c> or <c>../</c>, with either separator.</summary>
    internal static bool Relative(string written)
        => written.StartsWith("./", StringComparison.Ordinal) || written.StartsWith("../", StringComparison.Ordinal)
            || written.StartsWith(".\\", StringComparison.Ordinal) || written.StartsWith("..\\", StringComparison.Ordinal);

    /// <summary>A path, or a name under a package, as Node tries it with no manifest of its directory asked: as written, then each of <see cref="NodeTried"/> after it.</summary>
    internal static string[] Node(string named) => [named, .. NodeTried.Select(tried => named + tried)];

    /// <summary>A path, or a name under a package, as Node's <c>require.resolve</c> tries it: as <see cref="Node"/> does, what the directory's <c>package.json</c> gives by its <c>main</c> (<see cref="Main"/>) before the directory's index.</summary>
    private static ExtendsTarget[] Module(string named)
        => [.. Node(named).SkipLast(NodeIndexes.Length).Select(tried => (ExtendsTarget)tried), Main(named), .. NodeIndexes.Select(index => (ExtendsTarget)(named + index))];

    /// <summary>What the <c>package.json</c> of the directory <paramref name="named"/> names gives by its <c>main</c>, as Node loads a directory.</summary>
    private static ExtendsTarget Main(string named) => new(NodePaths.ManifestOf(named), CodeDirectoryLookups.Main);

    /// <summary>What ESLint's legacy configuration finds <paramref name="written"/> as.</summary>
    private static ExtendsRun? Eslint(string written)
    {
        if (written.StartsWith("eslint:", StringComparison.Ordinal))
        {
            return null;
        }

        if (written.StartsWith(Plugin, StringComparison.Ordinal))
        {
            var slash = written.LastIndexOf('/');

            if (slash < Plugin.Length)
            {
                return null;
            }

            var plugin = written[Plugin.Length..slash];

            return Relative(plugin) || CodeGraphTreeRoot.IsAbsolute(plugin) ? null : Package(Normalized(plugin, "eslint-plugin"));
        }

        if (CodeGraphTreeRoot.IsAbsolute(written))
        {
            return new ExtendsRun(CodeImportForms.Machine, Module(CodeGraphIds.Slashed(written)));
        }

        var request = Relative(written) ? written : written.StartsWith('.') ? $"./{written}" : null;

        return request is not null ? new ExtendsRun(CodeImportForms.Relative, Module(CodeGraphIds.Slashed(request))) : Package(Normalized(written, "eslint-config"));
    }

    /// <summary>The package <paramref name="request"/> names, as Node's <c>require.resolve</c> finds it: its entry where it is a package's name alone, else as a path under it, or as what the package exports gives it.</summary>
    private static ExtendsRun Package(string request)
        => new(CodeImportForms.Address, PackageExports.Split(request) is (var package, "") ? [package] : [.. Module(request), .. Asked(NodePaths.ExportsLookup, request)]);

    /// <summary>The address <paramref name="name"/>, a name under a package, is asked of what the package exports by (<see cref="NodePaths.Exported"/>), where it is.</summary>
    private static ExtendsTarget[] Asked(string lookup, string name) => NodePaths.Exported(lookup, name) is { } exported ? [exported] : [];

    /// <summary>
    /// <paramref name="name"/> as ESLint names a package of <paramref name="prefix"/> (<c>normalizePackageName</c>): its
    /// backslashes read as slashes; a scope alone, or with nothing or the prefix after it, the scope's package of the prefix's
    /// name; a scoped name whose first name under the scope is not the prefix or begins with no <c>prefix-</c>, that name
    /// after <c>prefix-</c>; and an unscoped one that begins with no <c>prefix-</c>, after <c>prefix-</c>.
    /// </summary>
    private static string Normalized(string name, string prefix)
    {
        var named = CodeGraphIds.Slashed(name);

        if (!named.StartsWith('@'))
        {
            return named.StartsWith($"{prefix}-", StringComparison.Ordinal) ? named : $"{prefix}-{named}";
        }

        var slash = named.IndexOf('/', StringComparison.Ordinal);
        var scope = slash < 0 ? named : named[..slash];
        var after = slash < 0 ? null : named[(slash + 1)..];

        // ^(@[^/]+)(?:/(?:prefix)?)?$: the scope, alone or with nothing or the prefix after its /.
        if (scope.Length > 1 && (after is null or "" || after == prefix))
        {
            return $"{scope}/{prefix}";
        }

        // ^prefix(-|$) tested on the name after the scope's /, up to the next; ^@([^/]+)\/(.*)$ replaced where it is not.
        var first = after?.Split('/')[0];

        return first is not null && (first == prefix || first.StartsWith($"{prefix}-", StringComparison.Ordinal)) || scope.Length < 2 || after is null
            ? named
            : $"{scope}/{prefix}-{after}";
    }

    /// <summary>
    /// What a target <paramref name="given"/> of a package's <c>imports</c> is tried as, where a tool's <paramref name="lookup"/>
    /// takes a name of the package's own (<see cref="CodeImportForms.Own"/>, <see cref="ExtractImport.Through"/>): the one rule of
    /// it, whatever names the name. Of <see cref="CodeDirectoryLookups.Configuration"/>, as TypeScript's lookup of a configuration
    /// takes one (6.0.3, <c>moduleNameResolver.ts</c>, <c>loadModuleFromImportsOrExports</c>): a file of the package where it ends
    /// <c>.json</c>, with <c>.json</c> in place of a <c>.d.ts</c>, <c>.ts</c> or <c>.js</c> at its end, and none else
    /// (<c>loadFileNameFromPackageJsonField</c>); a package's name as a configuration that extends it by that name finds it
    /// (<see cref="Read"/>) - for TypeScript asks the lookup again from the package's directory, with no <c>paths</c> of a project
    /// and only for JSON (<c>getLoadModuleFromTargetExportOrImport</c>), which takes no file that lookup does not. Of
    /// <see cref="CodeDirectoryLookups.Main"/>, as Node takes one (<c>packageImportsResolve</c>, <c>LOAD_PACKAGE_IMPORTS</c>): a file
    /// of the package as written, never a directory; a package's name as Node's <c>require.resolve</c> finds it
    /// (<see cref="Package"/>), each condition's file a candidate. Each a path from the package's directory, or an address the
    /// tree's package roots resolve, by the lookup it says.
    /// </summary>
    /// <param name="lookup">The tool's lookup: <see cref="CodeDirectoryLookups.Main"/> or <see cref="CodeDirectoryLookups.Configuration"/>.</param>
    /// <param name="given">What a key of the package's <c>imports</c> gives the name (<see cref="PackageExports.TargetsOf"/>).</param>
    internal static IReadOnlyList<ExtendsTarget> OwnGiven(string lookup, PackageTarget given)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        var configuration = lookup == CodeDirectoryLookups.Configuration;

        return given.OfPackage
            ? configuration ? [.. ExtractEnding.Files(TypeScriptEndings, given.Named).Select(file => (ExtendsTarget)file)] : given.Named.EndsWith('/') ? [] : [given.Named]
            : (configuration ? TypeScript(given.Named) : Package(given.Named)).Tried;
    }

    /// <summary>
    /// What stylelint finds <paramref name="written"/> as: each name it tries a module's of its own, so one under a package is
    /// asked of what the package exports, in its own turn (<c>resolveSilent</c>) - the name as written and each with an ending
    /// after it, where ESLint and Babel ask once, for the name as written (<see cref="Package"/>). Last, what the directory's
    /// <c>package.json</c> gives by its <c>main</c>, as <c>resolveFrom.silent</c> finds it where none of those is a file - of no
    /// absolute path, which is asked of nothing more, and no package's name alone, whose entry is its address's.
    /// </summary>
    private static ExtendsRun? Stylelint(string written)
    {
        var path = CodeGraphIds.Slashed(written);

        return PackageExports.IsOwnName(written) ? new ExtendsRun(CodeImportForms.Own, [.. Node(written).Select(name => new ExtendsTarget(name, CodeDirectoryLookups.Main))])
            : CodeGraphTreeRoot.IsAbsolute(written) ? new ExtendsRun(CodeImportForms.Machine, [.. Node(path)])
            : written is "." or ".." ? new ExtendsRun(CodeImportForms.Relative, [.. NodeIndexes.Select(index => written + index), Main(written)])
            : Relative(written) ? new ExtendsRun(CodeImportForms.Relative, [.. Node(path), Main(path)])
            : new ExtendsRun(CodeImportForms.Address, [.. Node(written).SelectMany(name => (ExtendsTarget[])[name, .. Asked(NodePaths.ExportsLookup, name)]), .. PackageExports.Split(written).Under.Length > 0 ? (ExtendsTarget[])[Main(written)] : []]);
    }

    /// <summary>
    /// What Babel's <c>require.resolve(request, { paths: [dirname] })</c> finds <paramref name="request"/> as, from the
    /// configuration's directory: a path where it begins <c>./</c> or <c>../</c>, with either separator, or is absolute, as Node
    /// tries one (<see cref="Module"/>), a package's name else; none where Node reads it from the directory the run starts in,
    /// which no file says - <c>.</c>, <c>..</c>, or <c>..</c> and no separator before what follows.
    /// </summary>
    private static ExtendsRun? BabelRequest(string request)
        => CodeGraphTreeRoot.IsAbsolute(request) ? new ExtendsRun(CodeImportForms.Machine, Module(CodeGraphIds.Slashed(request)))
            : Relative(request) ? new ExtendsRun(CodeImportForms.Relative, Module(CodeGraphIds.Slashed(request)))
            : request.StartsWith('.') && (request.Length == 1 || request[1] == '.') ? null
            : Package(request);

    /// <summary>
    /// <paramref name="name"/>, a preset or a plugin of <paramref name="type"/> (<c>preset</c> or <c>plugin</c>), as Babel's
    /// <c>standardizeName</c> names it: an absolute path as it is; else its replacements in turn, of which one at most applies
    /// before the last - the prefix <c>babel-type-</c>, <c>@babel/</c>'s <c>type-</c>, another scope's <c>babel-type-</c>, a
    /// scope alone's <c>/babel-type</c> - then <c>module:</c> taken off.
    /// </summary>
    private static string BabelStandardized(string name, string type)
    {
        if (CodeGraphTreeRoot.IsAbsolute(name))
        {
            return name;
        }

        var prefix = $"babel-{type}-";
        var slash = name.IndexOf('/', StringComparison.Ordinal);
        const string Babel = "@babel/";

        // ^(?!@|module:|[^/]+\/|babel-type-): no @, no module:, no / after a first character, no prefix.
        if (!name.StartsWith('@') && !name.StartsWith("module:", StringComparison.Ordinal) && slash < 1 && !name.StartsWith(prefix, StringComparison.Ordinal))
        {
            name = prefix + name;
        }

        // ^(@babel\/)(?!type-|[^/]+\/): what follows @babel/ begins with no type- and holds no / after its first character.
        else if (name.StartsWith(Babel, StringComparison.Ordinal) && name[Babel.Length..] is var rest && !rest.StartsWith($"{type}-", StringComparison.Ordinal) && rest.IndexOf('/', StringComparison.Ordinal) < 1)
        {
            name = $"{Babel}{type}-{rest}";
        }

        // ^(@(?!babel\/)[^/]+\/)(?![^/]*babel-type(?:-|\/|$)|[^/]+\/): another scope, what follows it holding no / after its first
        // character and its first name no babel-type ended by -, / or the end.
        else if (name.StartsWith('@') && !name.StartsWith(Babel, StringComparison.Ordinal) && slash > 1 && name[(slash + 1)..] is var under
            && under.IndexOf('/', StringComparison.Ordinal) < 1 && !HoldsType(under.Split('/')[0], $"babel-{type}"))
        {
            name = $"{name[..(slash + 1)]}{prefix}{under}";
        }

        // ^(@(?!babel$)[^/]+)$: a scope alone, but @babel.
        else if (name.StartsWith('@') && name.Length > 1 && slash < 0 && name != "@babel")
        {
            name = $"{name}/babel-{type}";
        }

        return name.StartsWith("module:", StringComparison.Ordinal) ? name["module:".Length..] : name;

        // Whether first holds the word followed by -, or by nothing.
        static bool HoldsType(string first, string word)
        {
            for (var at = first.IndexOf(word, StringComparison.Ordinal); at >= 0; at = first.IndexOf(word, at + 1, StringComparison.Ordinal))
            {
                if (at + word.Length == first.Length || first[at + word.Length] == '-')
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// What <paramref name="configuration"/>, a value of a data file's read as its tool's configuration, names by its
    /// <c>extends</c>, in the order it is written, each with its line: the one rule of where a tool reads one, of the tool's own
    /// files in JSON and in YAML and of a <c>package.json</c>'s member alike. An <c>extends</c> is a string, or a list each
    /// string of which is one (<see cref="Read"/>); any other value names nothing. It is read in the configuration itself and
    /// in each of its <c>overrides</c>, ESLint's in each of those's in turn, however deep (@eslint/eslintrc 3.3.1,
    /// <c>lib/config-array-factory.js</c>, <c>_normalizeObjectConfigDataBody</c>, which reads each override as a configuration of
    /// its own, and <c>conf/config-schema.js</c>, whose <c>overrideConfig</c> holds <c>extends</c> and <c>overrides</c>);
    /// stylelint's in those of its own <c>overrides</c> alone, which it merges into the configuration before it reads what that
    /// extends (stylelint 16.10.0, <c>lib/augmentConfig.mjs</c>, <c>augmentConfigBasic</c>: <c>applyOverrides</c>, then
    /// <c>extendConfig</c>) - an override's own <c>overrides</c> merged, never applied; and TypeScript's in the configuration
    /// alone, which has no overrides. A member of that name anywhere else - in a rule's options, a setting - is none the tool
    /// reads. Each list and each override is read once, however many places reach it, as YAML's aliases have them do.
    /// </summary>
    /// <typeparam name="T">A value of the file, as its format's reader holds it, the same instance wherever it is reached.</typeparam>
    /// <param name="reader">The tool that reads it: ESLint, stylelint or TypeScript.</param>
    /// <param name="configuration">The configuration's value.</param>
    /// <param name="member">The value an object's member of a name has; <see langword="null"/> where it has none, or the value is no object.</param>
    /// <param name="items">A list's items; <see langword="null"/> where the value is no list.</param>
    /// <param name="text">A string's text, with the line it is written on; <see langword="null"/> where the value is none that names anything.</param>
    public static IEnumerable<(ExtendsRun Run, int Line)> Extended<T>(ExtendsReader reader, T configuration, Func<T, string, T?> member, Func<T, IEnumerable<T>?> items, Func<T, (string Written, int Line)?> text)
        where T : class
    {
        var listed = new HashSet<T>(ReferenceEqualityComparer.Instance);
        var overriding = new HashSet<T>(ReferenceEqualityComparer.Instance);

        // Each place, then the overrides it holds before the place after it: the first written read first, so pushed last.
        var pending = new Stack<(T Options, bool Top)>([(configuration, true)]);

        while (pending.TryPop(out var at))
        {
            Work.Step();

            if (member(at.Options, "extends") is { } extended)
            {
                foreach (var value in items(extended) is not { } list ? [extended] : listed.Add(extended) ? list : [])
                {
                    Work.Step();

                    if (text(value) is (var written, var line) && Read(reader, written) is { } run)
                    {
                        yield return (run, line);
                    }
                }
            }

            if ((reader == ExtendsReader.Eslint || (reader == ExtendsReader.Stylelint && at.Top))
                && member(at.Options, "overrides") is { } overrides && items(overrides) is { } places && overriding.Add(overrides))
            {
                foreach (var place in places.Where(overriding.Add).Reverse())
                {
                    pending.Push((place, false));
                }
            }
        }
    }

    /// <summary>The places Babel reads options at in <paramref name="configuration"/>: itself, each <c>env</c>'s, each of its <c>overrides</c> and each of those's <c>env</c>'s, each an object.</summary>
    private static IEnumerable<JsonOutlineValue> BabelPlaces(JsonOutlineValue configuration)
    {
        yield return configuration;

        foreach (var env in Envs(configuration))
        {
            yield return env;
        }

        foreach (var overriding in (configuration["overrides"]?.Items ?? []).Where(item => item.Kind == JsonValueKind.Object))
        {
            yield return overriding;

            foreach (var env in Envs(overriding))
            {
                yield return env;
            }
        }

        static IEnumerable<JsonOutlineValue> Envs(JsonOutlineValue options)
            => options["env"] is { Kind: JsonValueKind.Object } envs ? envs.Properties!.Select(property => property.Value).Where(value => value.Kind == JsonValueKind.Object) : [];
    }

    /// <summary>What TypeScript finds <paramref name="written"/> as.</summary>
    private static ExtendsRun TypeScript(string written)
    {
        var named = CodeGraphIds.Slashed(written);
        var machine = CodeGraphTreeRoot.IsAbsolute(named);

        if (machine || named.StartsWith("./", StringComparison.Ordinal) || named.StartsWith("../", StringComparison.Ordinal))
        {
            return new ExtendsRun(machine ? CodeImportForms.Machine : CodeImportForms.Relative, named.EndsWith(".json", StringComparison.Ordinal) ? [named] : [named, $"{named}.json"]);
        }

        // A name of the configuration's own package: what the imports of the nearest package.json give it, and nothing else.
        if (PackageExports.IsOwnName(named))
        {
            return new ExtendsRun(CodeImportForms.Own, [new(named, CodeDirectoryLookups.Configuration)]);
        }

        // No path to getExtendsConfigPath, but one to the lookup of a module it asks: the directory's configuration.
        if (named is "." or "..")
        {
            return new ExtendsRun(CodeImportForms.Relative, TypeScriptDirectory(named));
        }

        var (package, under) = PackageExports.Split(named);

        if (under.Length == 0)
        {
            return new ExtendsRun(CodeImportForms.Address, [TypeScriptLookup + package]);
        }

        // A name under a package: what the package's exports give it, then each file of a package with no exports, then the
        // directory it names: by its own package.json where that is looked for first, by what the package maps its index to, by its index.
        var file = $"{TypeScriptFiles}{package}/{under}";

        return new ExtendsRun(
            CodeImportForms.Address,
            [
                .. Asked(TypeScriptLookup, named), .. TypeScriptFile(file).SkipLast(1).Select(tried => (ExtendsTarget)tried),
                new(NodePaths.ManifestOf($"{TypeScriptNested}{package}/{under}"), CodeDirectoryLookups.Configuration), $"{TypeScriptIndex}{package}/{under}", $"{file}/{TypeScriptIndexName}.json",
            ]);
    }

    /// <summary>
    /// What TypeScript's configuration lookup takes the directory <paramref name="directory"/> as
    /// (<c>loadNodeModuleFromDirectoryWorker</c>): what its <c>package.json</c> gives by its <c>tsconfig</c>, then its
    /// <c>tsconfig.json</c>.
    /// </summary>
    private static ExtendsTarget[] TypeScriptDirectory(string directory) => [new(NodePaths.ManifestOf(directory), CodeDirectoryLookups.Configuration), $"{directory}/tsconfig.json"];

    /// <summary>Each file TypeScript's lookup of a configuration tries <paramref name="candidate"/> as (<see cref="TypeScriptTried"/>).</summary>
    private static string[] TypeScriptFile(string candidate) => [.. ExtractEnding.Files(TypeScriptTried, candidate)];

    /// <summary>
    /// The files TypeScript's lookup of a configuration tries the directory of the <c>package.json</c> <paramref name="manifest"/>
    /// is as, before its <c>tsconfig.json</c>, each a path from that directory, once (<c>loadNodeModuleFromDirectoryWorker</c>):
    /// what the package's <c>typesVersions</c> give the file its <c>tsconfig</c> field names, or <c>tsconfig</c> where it has none
    /// (<see cref="TypesVersions"/>) - never one that stands above the directory, which it asks nothing of them for - and then
    /// that file (<c>readPackageJsonTSConfigField</c>), each tried as TypeScript tries a path. None of a field that names no
    /// file (<see cref="NpmExtractor.Named"/>) or the directory itself.
    /// </summary>
    /// <param name="manifest">The <c>package.json</c>'s value.</param>
    internal static IReadOnlyList<string> TypeScriptOwn(JsonOutlineValue manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var field = NpmExtractor.Named(manifest, "tsconfig") is { } named and not "." ? named : null;
        var mapped = field is not ("..") and not ['.', '.', '/', ..] && TypesVersions(manifest) is { } versions
            ? new PathMappings(versions, string.Empty).FilesOf(field ?? "tsconfig", static _ => null, typescript: true)
            : [];

        return [.. mapped.Concat(field is null ? [] : TypeScriptFile(field)).Select(CodeGraphIds.Clean).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// What the <c>typesVersions</c> of the <c>package.json</c> <paramref name="manifest"/> map a name under it to, each place
    /// from its directory: the paths of the first of its ranges that holds the newest TypeScript served (<see cref="TypeScriptCompilers.Newest"/>, <c>getPackageJsonTypesVersionsPaths</c>,
    /// <see cref="TypeScriptVersionRange"/>), in the order JavaScript keeps an object's keys - those that are array indexes
    /// first, the least first - read as a project's <c>paths</c> are (<c>tryLoadModuleUsingPaths</c>,
    /// <see cref="Codebase.PathMappings"/>), each file tried as TypeScript tries a path. <see langword="null"/> where none holds it,
    /// or the first that does maps nothing, which no later one stands in for.
    /// </summary>
    private static ExtractPathMappings? TypesVersions(JsonOutlineValue manifest)
    {
        var paths = manifest["typesVersions"] is { Kind: JsonValueKind.Object } ranges
            ? Keys(ranges).OrderBy(range => Index(range.Name)).Where(range => TypeScriptVersionRange.Holds(range.Name, TypeScriptCompilers.Newest)).Select(range => range.Value).FirstOrDefault()
            : null;

        return paths is { Kind: JsonValueKind.Object } && Patterns(paths) is { Length: > 0 } patterns ? new ExtractPathMappings(".", patterns, TypeScriptTried) : null;

        static long Index(string name)
            => name is ['0'] or [>= '1' and <= '9', ..] && uint.TryParse(name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index) && index < uint.MaxValue ? index : long.MaxValue;
    }

    /// <summary>The patterns <paramref name="paths"/>, an object of TypeScript's path mappings, writes, in its order, each once with the strings of its list: a project's <c>paths</c> and a range's of <c>typesVersions</c> alike.</summary>
    /// <param name="paths">The object.</param>
    internal static ExtractPathMapping[] Patterns(JsonOutlineValue paths)
        => [.. Keys(paths).Select(pattern => new ExtractPathMapping(pattern.Name, [.. (pattern.Value is { Kind: JsonValueKind.Array } places ? places.Items! : []).Select(place => place.NonEmpty).OfType<string>()]))];
}
