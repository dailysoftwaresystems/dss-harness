using DssHarness.Core.Codebase.NodeLookup;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The address roots a Node package declares: its name's files, one whole root for each, tried as the importing file's language
/// tries a path (<see cref="AddFile"/>); its directory; and one root of every key its <c>exports</c> write (<see cref="AddExports"/>), which a name under the package
/// is asked of (<see cref="NodePaths.Exported"/>), or one of every pattern its <c>typesVersions</c> map such a name by
/// (<see cref="AddMappings"/>). For a lookup that takes the file it is given alone, one whole root of that file
/// (<see cref="AddOne"/>). None of an address or a path that is blank, and each root declared once.
/// </summary>
internal sealed class ProjectRoots
{
    private readonly HashSet<ExtractAddressRoot> _declared = [];
    private readonly List<ExtractAddressRoot> _roots = [];

    /// <summary>The roots the file declares, in the order they were added.</summary>
    public IReadOnlyList<ExtractAddressRoot> All => _roots;

    /// <summary>
    /// Adds the one root of what <paramref name="exports"/>, the keys of a package's <c>exports</c>, give the names under it
    /// (<see cref="ExtractAddressRoot.Exports"/>): each key but <c>.</c> as it is written, with the strings of its value a key
    /// may give (<see cref="PackageExports.IsTarget"/>), each once, in their order - a key that gives none with none, for it
    /// decides where a name picks it. None where the package has no such key, or one that begins otherwise than <c>.</c>,
    /// whose keys are conditions (<c>src/compiler/moduleNameResolver.ts</c>, <c>loadModuleFromExports</c>,
    /// <c>allKeysStartWithDot</c>) - with the others, an error of Node's.
    /// </summary>
    /// <param name="prefix">What the addresses of the names under the package begin with: the lookup's own, the package's name and a <c>/</c>.</param>
    /// <param name="exports">The keys, each once, with their values.</param>
    /// <param name="targets">The strings of a key's value the lookup takes, in the order it tries them.</param>
    /// <param name="configuration">
    /// The files TypeScript's lookup of a configuration takes each path a key gives for (<see cref="ExtractEnding.Files"/>), which
    /// knows the conditions it takes, so the first that names a file is it, and reads the <c>$</c> sequences of what a key's
    /// <c>*</c> stands for (<see cref="ExtractAddressRoot.Sequences"/>); <see langword="null"/> where the lookup is code's, whose run
    /// takes conditions no file says, so each is a candidate (<see cref="ExtractAddressRoot.Either"/>).
    /// </param>
    public void AddExports(string prefix, IReadOnlyList<(string Name, JsonOutlineValue Value)> exports, Func<JsonOutlineValue, IEnumerable<string>> targets, IReadOnlyList<ExtractEnding>? configuration = null)
    {
        ExtractExport[] keys = exports.All(key => key.Name.StartsWith('.'))
            ? [.. exports.Where(key => key.Name != ".").Select(key => new ExtractExport(key.Name, [.. targets(key.Value).Where(PackageExports.IsTarget).Distinct(StringComparer.Ordinal)]))]
            : [];

        if (keys.Length > 0)
        {
            Add(new ExtractAddressRoot(prefix, ".") { Exports = keys, Endings = configuration, Sequences = configuration is not null, Either = configuration is null });
        }
    }

    /// <summary>Adds the root of what a package maps the names under it to by <paramref name="mappings"/> (<see cref="ExtractAddressRoot.Mappings"/>).</summary>
    /// <param name="prefix">What the addresses of the names under the package begin with: the lookup's own, the package's name and a <c>/</c>.</param>
    /// <param name="mappings">The mappings, each place from the package's directory.</param>
    /// <param name="nestedFirst">Whether a name is left to the directory it names where that holds a <c>package.json</c> of its own (<see cref="ExtractAddressRoot.NestedFirst"/>).</param>
    /// <param name="index">The name the mappings are asked for from the directory an address names, in place of the address's (<see cref="ExtractAddressRoot.Index"/>); <see langword="null"/> where they are asked for that.</param>
    /// <param name="mappedIndex">The name the mappings are asked for again from each place they give, tried as a directory (<see cref="ExtractAddressRoot.MappedIndex"/>); <see langword="null"/> where a place is tried by their endings alone.</param>
    /// <param name="directoryLookup">The lookup whose files the package's own directory is loaded as stand where a place, or the directory an address names, is that directory (<see cref="ExtractAddressRoot.DirectoryLookup"/>); <see langword="null"/> where none do.</param>
    public void AddMappings(string prefix, ExtractPathMappings mappings, bool nestedFirst, string? index = null, string? mappedIndex = null, string? directoryLookup = null)
        => Add(new ExtractAddressRoot(prefix, ".") { Mappings = mappings, NestedFirst = nestedFirst, Index = index, MappedIndex = mappedIndex, DirectoryLookup = directoryLookup });

    /// <summary>Adds the root that makes every address <paramref name="prefix"/> begins a path under <paramref name="directory"/>, once.</summary>
    /// <param name="prefix">The addresses' prefix.</param>
    /// <param name="directory">The directory, relative to the file's own.</param>
    public void AddDirectory(string prefix, string directory)
        => Add(new ExtractAddressRoot(prefix, CodeGraphIds.Clean(directory)));

    /// <summary>
    /// Adds a whole root of <paramref name="address"/> for <paramref name="file"/>, which the link tries as the importing file's
    /// language tries a path (<see cref="ExtractAddressRoot.AsCode"/>), once.
    /// </summary>
    /// <param name="address">The whole address.</param>
    /// <param name="file">The file it stands for, relative to the file's own directory.</param>
    /// <param name="either">Whether a condition no file says a run takes gives it (<see cref="ExtractAddressRoot.Either"/>).</param>
    /// <param name="group">The group of those it is one of (<see cref="ExtractAddressRoot.Group"/>): 0 for the first group, and for a root that is none of them (<paramref name="either"/> false).</param>
    public void AddFile(string address, string file, bool either, int group)
        => Add(new ExtractAddressRoot(address, CodeGraphIds.Clean(file)) { Whole = true, AsCode = true, Either = either, Group = group });

    /// <summary>
    /// Adds a whole root of <paramref name="address"/> for <paramref name="file"/> as it is named, tried as no other path: a
    /// lookup that takes the file it is given alone (<see cref="ConfigExtends.TypeScriptRoots"/>), once.
    /// </summary>
    /// <param name="address">The whole address.</param>
    /// <param name="file">The file it stands for, relative to the file's own directory.</param>
    public void AddOne(string address, string file)
        => Add(new ExtractAddressRoot(address, CodeGraphIds.Clean(file)) { Whole = true });

    private void Add(ExtractAddressRoot root)
    {
        if (!string.IsNullOrWhiteSpace(root.Prefix) && !string.IsNullOrWhiteSpace(root.Directory) && _declared.Add(root))
        {
            _roots.Add(root);
        }
    }
}
