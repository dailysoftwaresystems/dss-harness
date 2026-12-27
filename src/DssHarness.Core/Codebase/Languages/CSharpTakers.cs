namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Which project files of a tree, and which of the files projects import, say they take in a C# file, wherever it stands: the one owner of it, for the units a file a change took out was compiled into
/// (<see cref="CSharpResolver"/>), for whether such a file is said (<see cref="CSharpExtractor.CompiledByNone"/>), and for whether a path a link leads to is compiled there (<see cref="CSharpExtractor.MayTakeIn"/>).
/// Asked of the files themselves, for the graph holds no set of a folder the file was the last of. By the names' own case, but where the tree's file system tells no case apart. Linear in what the files say.
/// </summary>
internal sealed class CSharpTakers
{
    private readonly bool _ignoresCase;
    private readonly CodeFileSets _sets;
    private readonly ILookup<string, string> _saying;
    private readonly Lazy<CodeFileSets> _inAnyCase;

    /// <summary>Reads what <paramref name="files"/> say.</summary>
    /// <param name="files">Each project file of the tree, and each file projects import.</param>
    /// <param name="stands">Whether the tree holds a file at a path.</param>
    /// <param name="extractOf">What the graph holds of a file; null where it holds nothing of it.</param>
    /// <param name="paths">How the tree's file system compares paths.</param>
    public CSharpTakers(IEnumerable<string> files, Func<string, bool> stands, Func<string, FileExtract?> extractOf, StringComparer paths)
    {
        _ignoresCase = paths.Equals("a", "A");
        var said = new List<(CodeFileSet Set, string File)>();

        foreach (var file in Work.Each(files))
        {
            if (extractOf(file) is not { } extract)
            {
                Unseen = true;
                continue;
            }

            Unseen |= extract.TakesUnseenCode || extract.Imports.Any(import => IsUnheld(file, import));
            said.AddRange(CodeFileSet.Named(file, extract).Select(set => (_ignoresCase ? Folded(set) : set, file)));
        }

        _sets = new CodeFileSets(said.Select(one => one.Set).DistinctBy(set => set.Id, StringComparer.Ordinal));
        _saying = said.ToLookup(one => one.Set.Id, one => one.File, StringComparer.Ordinal);
        _inAnyCase = new(() => new CodeFileSets(said.Select(one => Folded(one.Set)).DistinctBy(set => set.Id, StringComparer.Ordinal)));

        // An import of a file projects import that the tree does not hold, as one git ignores: what it takes in, nothing read. One of the nearest file above, or of every level's, names one that need not be there.
        bool IsUnheld(string path, ExtractImport import)
            => import is { Form: CodeImportForms.Relative, From: null, EveryLevel: false } && XmlExtractor.IsBuild(import.Target)
                && !(CodeGraphIds.Normalize(CodeGraphIds.In(CodeGraphIds.DirectoryOf(path), import.Target)) is { } named && stands(named));
    }

    /// <summary>Whether one of the files takes in code by what is not seen (<see cref="FileExtract.TakesUnseenCode"/>), imports a file the tree does not hold, or was not read: a file none says it takes in may be taken in all the same.</summary>
    public bool Unseen { get; }

    /// <summary>The files that say they take in the file at <paramref name="path"/>, each once.</summary>
    /// <param name="path">A path, from the tree's root with forward separators, whether or not a file is there.</param>
    public IEnumerable<string> Saying(string path) => _sets.Holding(_ignoresCase ? path.ToLowerInvariant() : path, null).SelectMany(set => _saying[set]).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Whether the file at <paramref name="path"/>, which none says it takes in (<see cref="Saying"/>), may be taken in by one all the same: by what is not seen (<see cref="Unseen"/>), or named in other letter case only, which
    /// another machine's file system may not tell apart.
    /// </summary>
    /// <param name="path">A path, from the tree's root with forward separators.</param>
    public bool MayBeTaken(string path) => Unseen || (!_ignoresCase && _inAnyCase.Value.Holding(path.ToLowerInvariant(), null).Count > 0);

    private static CodeFileSet Folded(CodeFileSet set) => new(set.Pattern.ToLowerInvariant());
}
