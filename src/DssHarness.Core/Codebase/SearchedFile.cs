namespace DssHarness.Core.Codebase;

/// <summary>
/// What a file says of how it is searched, whatever is searched for in it: how its language compares its names, and whether a
/// reading of it gives a constructor its source calls by its type's name alone a name. Each is told once, where a search first asks
/// it, however many ask (<see cref="GraphSitesSearch.OfFile(SearchedFile)"/>) - a file whose name says no language has its first
/// line read for it, however long that is, never once a search. One reader's alone.
/// </summary>
/// <param name="path">The file, relative to the tree's root.</param>
/// <param name="text">The file's text, its first line read for what runs a file its name says no language of; null where it is not read.</param>
internal sealed class SearchedFile(string path, CodeText? text)
{
    private NameCase? _names;

    private HashSet<string>? _unnamed;

    /// <summary>How the file's language compares its names (<see cref="NameCase.OfFile"/>).</summary>
    public NameCase Names => _names ??= NameCase.OfFile(path, text);

    /// <summary>Whether a reading that claims the file names a constructor its source calls by its type's name alone <paramref name="name"/> (<see cref="ICodeGraphExtractor.UnnamedConstructor"/>).</summary>
    /// <param name="name">The name.</param>
    public bool NamesUnnamed(string name)
        => (_unnamed ??= CodeGraphExtractors.OfThisBuild.ClaimantsOf(path).Select(claimant => claimant.Extractor.UnnamedConstructor).OfType<string>().ToHashSet(StringComparer.Ordinal)).Contains(name);
}
