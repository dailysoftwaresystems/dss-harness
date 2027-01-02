using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>
/// <paramref name="inner"/> as a graph's service asks it: each question that may start a tree's toolchain, or load a part of it, is refused where nothing
/// decided how that is held (<see cref="GraphToolchain.IsDecided"/>) - whether the tree holds agents' work, and what isolates it then. So the isolation holds around
/// every member of the contract, in a sync, a comparison and a read alike, by the contract and never by a language.
/// </summary>
/// <param name="inner">The language's resolver.</param>
internal sealed class HeldResolver(ICodeGraphResolver inner) : ICodeGraphResolver
{
    private ICodeGraphResolver Decided => GraphToolchain.IsDecided ? inner
        : throw new InvalidOperationException($"the resolver of {inner.Language} was asked of a tree with nothing deciding how its toolchain is held");

    /// <inheritdoc/>
    public string Language => inner.Language;

    /// <inheritdoc/>
    public IReadOnlyList<string> Languages => inner.Languages;

    /// <inheritdoc/>
    public IResolverPreparationEntry? Preparation => inner.Preparation;

    /// <inheritdoc/>
    public bool ReadsEach => inner.ReadsEach;

    /// <inheritdoc/>
    public string? ProjectEnding => inner.ProjectEnding;

    /// <inheritdoc/>
    public IReadOnlyList<string> ChildrenWrite => inner.ChildrenWrite;

    /// <inheritdoc/>
    public IReadOnlyList<string> Reads => inner.Reads;

    /// <inheritdoc/>
    public IReadOnlyList<string> SaysCharsetsOf => inner.SaysCharsetsOf;

    /// <inheritdoc/>
    public bool IsProjectFile(CodeGraphFile file) => inner.IsProjectFile(file);

    /// <inheritdoc/>
    public bool TellsOfGenerators(CodeGraphFile file) => inner.TellsOfGenerators(file);

    /// <inheritdoc/>
    public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default) => Decided.GeneratingAsync(request, cancellationToken);

    /// <inheritdoc/>
    public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Decided.JudgeAsync(tree, cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default) => Decided.BindAsync(request, cancellationToken);

    /// <inheritdoc/>
    public Task<bool> LentAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Decided.LentAsync(tree, cancellationToken);

    /// <inheritdoc/>
    public Task<Func<string, CodeGraphUnits>> UnitsOfAsync(CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed, CancellationToken cancellationToken = default)
        => Decided.UnitsOfAsync(tree, held, changed, cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default) => Decided.BindVersionAsync(version, cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<ExtractLack>> LackingAsync(string root, IReadOnlyList<string> files, CancellationToken cancellationToken = default) => Decided.LackingAsync(root, files, cancellationToken);

    /// <inheritdoc/>
    public Task<CodeGraphReading?> ReadingAsync(string root, CancellationToken cancellationToken = default) => Decided.ReadingAsync(root, cancellationToken);

    /// <inheritdoc/>
    public CharacterSet? CharsetOf(string root, string? main, string place, bool isKept) => inner.CharsetOf(root, main, place, isKept);

    /// <inheritdoc/>
    public void Dropped(string place) => inner.Dropped(place);
}
