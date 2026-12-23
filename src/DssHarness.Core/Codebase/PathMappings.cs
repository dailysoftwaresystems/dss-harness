namespace DssHarness.Core.Codebase;

/// <summary>
/// What a TypeScript project's <c>compilerOptions.paths</c> make of each name a file of it imports, and a package's
/// <c>typesVersions</c> of each name under it, as TypeScript 5.9.3 reads them both
/// (<c>src/compiler/moduleNameResolver.ts</c>, <c>tryLoadModuleUsingPaths</c>): the one rule of which pattern a name
/// picks, and of the files that pattern's places make of it. A name is as the code writes it - what follows the package's, for
/// a package - and none that is a path from the importing file (<c>tryLoadModuleUsingPathsIfEligible</c>), which its reader says.
/// </summary>
/// <remarks>
/// <para>
/// The pattern a name picks (<c>matchPatternOrExact</c>) is the one with no <c>*</c> that is the name. Else it is, of those
/// with one <c>*</c>, the one with the most before it that takes the name, of two with as much the first the project writes
/// (<c>src/compiler/core.ts</c>, <c>findBestPatternMatch</c>): a name that begins with what stands before the <c>*</c>, ends
/// with what stands after it, and is as long as the two together (<c>isPatternMatch</c>) - so the catch-all <c>*</c> takes
/// every name no other does. One with more than one <c>*</c> takes none (<c>tryParsePattern</c>).
/// </para>
/// <para>
/// The pattern picked decides: what it gives is all its project's <c>paths</c> give the name, whether a file stands there or
/// not. Its places are tried in order. The first <c>*</c> of one is what the pattern's stands for, put there as JavaScript's
/// <c>replace</c> puts a text (<c>replaceFirstStar</c>, <see cref="StarredText.Put"/>), and stays as it is written where that is
/// nothing.
/// Each place is from the project's <c>baseUrl</c>, one that begins <see cref="OwnDirectory"/> from its file's own directory,
/// and an absolute one - or one from an absolute <c>baseUrl</c> - is the machine's path, as <c>combinePaths</c> takes a rooted
/// path alone. A place written with a script's extension is first the very file it names; then, as every other, each file the
/// lookup takes such a path for (<see cref="ExtractEnding.Files"/>) - a project's what the importing file's language tries a path
/// of code as (the endings the reading of JavaScript tries).
/// </para>
/// <para>
/// The patterns that take a name are found in one tree of their characters (<see cref="StarredKeys"/>), in no more steps than
/// the name and the patterns have characters, however many patterns there are.
/// </para>
/// </remarks>
internal sealed class PathMappings
{
    /// <summary>
    /// What begins a path of a configuration that is from the configuration's own directory, whatever its <c>baseUrl</c>
    /// (<c>src/compiler/commandLineParser.ts</c>, <c>configDirTemplate</c>): told by its case, for TypeScript puts the
    /// directory in place of these very characters alone.
    /// </summary>
    private const string OwnDirectory = "${configDir}";

    /// <summary>The directory its file stands in, from the tree's root.</summary>
    private readonly string _directory;

    /// <summary>The directory each place is from: as <see cref="Base"/> reads it.</summary>
    private readonly string? _from;

    /// <summary>The files the lookup takes each place for; <see langword="null"/> where it is code's.</summary>
    private readonly IReadOnlyList<ExtractEnding>? _endings;

    /// <summary>The places of each pattern, by its place among them.</summary>
    private readonly IReadOnlyList<string>[] _places;

    /// <summary>The patterns with no <c>*</c>, each by its place among them.</summary>
    private readonly Dictionary<string, int> _named = new(StringComparer.Ordinal);

    /// <summary>The patterns with one <c>*</c>, each by its place among them.</summary>
    private readonly StarredKeys _starred = new();

    /// <summary>What <paramref name="mappings"/> make of a name.</summary>
    /// <param name="mappings">The mappings, as their file writes them.</param>
    /// <param name="directory">The directory that file stands in, from the tree's root - empty for the root itself.</param>
    public PathMappings(ExtractPathMappings mappings, string directory)
    {
        ArgumentNullException.ThrowIfNull(mappings);
        ArgumentNullException.ThrowIfNull(directory);

        _directory = directory;
        _from = Base(mappings.From);
        _endings = mappings.Endings;
        _places = [.. mappings.Patterns.Select(mapping => mapping.Places)];

        for (var at = 0; at < mappings.Patterns.Count; at++)
        {
            var pattern = mappings.Patterns[at].Pattern;
            var star = pattern.IndexOf('*', StringComparison.Ordinal);

            if (star < 0)
            {
                _named.Add(pattern, at);
            }
            else if (pattern.IndexOf('*', star + 1) < 0)
            {
                _starred.AddStarred(pattern.AsSpan(0, star), pattern.AsSpan(star + 1), at);
            }
        }
    }

    /// <summary>
    /// <paramref name="written"/>, a path a configuration writes, from the configuration's own directory where it begins
    /// <see cref="OwnDirectory"/>: <c>./</c> and what follows that, as TypeScript puts it
    /// (<c>getSubstitutedPathWithConfigDirTemplate</c>); <see langword="null"/> where it begins otherwise.
    /// </summary>
    /// <param name="written">The path, as the configuration writes it.</param>
    public static string? FromOwnDirectory(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        return written.StartsWith(OwnDirectory, StringComparison.Ordinal) ? $"./{written.AsSpan(OwnDirectory.Length)}" : null;
    }

    /// <summary>
    /// The files the pattern <paramref name="name"/> picks gives it, in the order they are tried, each from the tree's root;
    /// none where it picks no pattern, the pattern gives it none, or a file stands outside the tree or would be longer than any
    /// path (<see cref="CodeGraphIds.LongestPath"/>), which is told before it is put together.
    /// </summary>
    /// <param name="name">The name, as the code writes it.</param>
    /// <param name="machine">The folder of the tree an absolute path of the machine names, empty for its root and none outside it (<see cref="CodeGraphTreeRoot.FolderOf"/>): asked where a place is one, and only then.</param>
    /// <param name="typescript">Whether TypeScript's code asks (<see cref="ExtractImport.TypeScript"/>), which decides what a project's place is tried as.</param>
    /// <param name="under">
    /// The directory under the one each place is from that each is from instead, as TypeScript asks a package's
    /// <c>typesVersions</c> for the index of a directory under it (<see cref="ExtractAddressRoot.Index"/>); <see langword="null"/>
    /// where each is from that one. A place from one that climbs out of the tree gives none.
    /// </param>
    /// <param name="index">
    /// The name they are asked for again from each place they give <paramref name="name"/>, as that place is tried as a
    /// directory - after every other file it is tried as, before the last, its own index - each place of that asking tried as
    /// they try a place, and asks none again: as TypeScript tries each place a package's <c>typesVersions</c> map a name under it
    /// to with the package's own <c>package.json</c> (<see cref="ExtractAddressRoot.MappedIndex"/>); <see langword="null"/> where
    /// a place is tried by their endings alone.
    /// </param>
    /// <param name="own">
    /// The files, from the tree's root, the directory their file stands in is loaded as, where a place they give
    /// <paramref name="name"/> - or the directory <paramref name="under"/> names - is that directory itself: tried in place of
    /// what they give <paramref name="index"/> from it, or give <paramref name="name"/> from it, as TypeScript tries a package's own
    /// directory alone with its <c>package.json</c>'s <c>tsconfig</c> field (<see cref="ExtractAddressRoot.DirectoryLookup"/>);
    /// <see langword="null"/> where that directory is tried as every other.
    /// </param>
    public IEnumerable<string> FilesOf(string name, Func<string, string?> machine, bool typescript, string? under = null, string? index = null, IEnumerable<string>? own = null)
        => own is not null && under is not null && Own(Under(_directory, under))
            ? own
            : FilesFrom(name, machine, typescript, Under(_from, under), Under(_directory, under), index, own);

    /// <summary>Whether <paramref name="directory"/>, a directory from the tree's root, is the one their file stands in.</summary>
    private bool Own(string? directory) => directory is not null && string.Equals(directory.TrimEnd('/'), _directory.TrimEnd('/'), StringComparison.Ordinal);

    /// <summary>
    /// The files <see cref="FilesOf"/> gives, each place from <paramref name="from"/> - from <paramref name="directory"/> where it
    /// begins <c>${configDir}</c> - and none from a <see langword="null"/> one; a place that is their own file's directory tried as
    /// <paramref name="loaded"/> says, where it says.
    /// </summary>
    private IEnumerable<string> FilesFrom(string name, Func<string, string?> machine, bool typescript, string? from, string? directory, string? index, IEnumerable<string>? loaded)
    {
        if (Picked(name) is not { } picked)
        {
            yield break;
        }

        var endings = _endings ?? NodeLookup.NodePaths.Endings(typescript);

        foreach (var written in _places[picked.At])
        {
            var own = FromOwnDirectory(written);

            // A * that stands for nothing leaves the place as it is written, its own * a name's.
            if ((picked.Open.Length == 0 ? own ?? written : StarredText.Put(own ?? written, picked.Open, every: false, sequences: true)) is not { } place || Placed(own is null ? from : directory, place, machine) is not { } path)
            {
                continue;
            }

            // Written with an extension the lookup takes other files for, it is the very file first.
            if (endings.Any(ending => ending.Becomes.Count > 0 && ending.Ends.Any(end => end is not ("" or "/") && written.EndsWith(end, StringComparison.Ordinal))))
            {
                yield return path;
            }

            // The last file the place is tried as is held back where it is tried as a directory too: that one is its index.
            string? last = null;

            foreach (var taken in ExtractEnding.Files(endings, path))
            {
                if (last is not null)
                {
                    yield return last;
                }

                // A file of the tree's root, which a place may name as a directory, begins with no separator.
                last = taken.TrimStart('/');
            }

            if (last is null)
            {
                continue;
            }

            if (index is not null)
            {
                var at = path.TrimEnd('/');

                // Their own file's directory is tried as it is loaded, the only one TypeScript reads a package.json's field of.
                foreach (var file in loaded is not null && Own(at) ? loaded : FilesFrom(index, machine, typescript, at, at, index: null, loaded: null))
                {
                    yield return file;
                }
            }

            yield return last;
        }
    }

    /// <summary>The directory <paramref name="under"/> names under <paramref name="from"/>, from the tree's root, where it names one; <paramref name="from"/> where it names none - the machine's where that is; <see langword="null"/> where either climbs out of the tree, or is longer than any path.</summary>
    private static string? Under(string? from, string? under)
        => under is null || from is null ? from
            : from.Length + 1L + under.Length > CodeGraphIds.LongestPath ? null
            : CodeGraphTreeRoot.IsAbsolute(from) ? Work.Text(CodeGraphIds.In(from, under))
            : CodeGraphIds.Normalize(CodeGraphIds.In(from, under));

    /// <summary>The directory <paramref name="written"/>, what a project's <c>baseUrl</c> writes, is: from the tree's root, or as it is written where it is the machine's path; <see langword="null"/> where it climbs out of the tree.</summary>
    private string? Base(string written)
    {
        var from = FromOwnDirectory(written) ?? written;

        return CodeGraphTreeRoot.IsAbsolute(from) ? from : CodeGraphIds.Normalize(CodeGraphIds.In(_directory, from));
    }

    /// <summary>The pattern <paramref name="name"/> picks, by its place among them, and what its <c>*</c> stands for, nothing where it has none; none where no pattern takes the name.</summary>
    private (int At, string Open)? Picked(string name)
    {
        if (_named.TryGetValue(name, out var written))
        {
            return (written, string.Empty);
        }

        StarredKeys.Taken? picked = null;

        foreach (var taken in _starred.Taking(name))
        {
            // What stands before the * and what stands after it may not meet in the name.
            if (taken.Before + taken.After <= name.Length && (picked is not { } held || taken.Before > held.Before || (taken.Before == held.Before && taken.Key < held.Key)))
            {
                picked = taken;
            }
        }

        return picked is { } found ? (found.Key, name[found.Before..(name.Length - found.After)]) : null;
    }

    /// <summary>
    /// The path from the tree's root of <paramref name="place"/>, from the directory <paramref name="from"/>: the machine's where
    /// it is absolute, whatever that directory, or that directory is - with the separator it ends with, a directory's, which
    /// the tree's root has too; <see langword="null"/> where it stands outside the tree, is longer than any path, or holds a
    /// scheme's <c>://</c>, which TypeScript takes for a URL, a path of no directory (<c>src/compiler/path.ts</c>,
    /// <c>getRootLength</c>).
    /// </summary>
    private static string? Placed(string? from, string place, Func<string, string?> machine)
    {
        if (place.Contains("://", StringComparison.Ordinal)
            || (CodeGraphTreeRoot.IsAbsolute(place) ? string.Empty : from) is not { } directory
            || (directory.Length == 0 ? 0 : directory.Length + 1L) + place.Length > CodeGraphIds.LongestPath)
        {
            return null;
        }

        var written = Work.Text(CodeGraphIds.In(directory, place));

        return (CodeGraphTreeRoot.IsAbsolute(written) ? machine(written) : CodeGraphIds.Normalize(written)) is not { } path ? null
            : path.Length == 0 || place.EndsWith('/') || place.EndsWith('\\') ? $"{path}/"
            : path;
    }
}
