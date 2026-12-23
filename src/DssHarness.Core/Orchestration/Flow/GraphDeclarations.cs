using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The declarations a leg step's red places are joined with (<see cref="ResultDigest.Declared"/>), asked of each place by
/// its file and line, holding what they are read from - the run's graph, by a check's answer - until it is disposed: its
/// taker disposes it once every place was asked (<see cref="FlowGraphSyncs.DeclarationsAsync"/>).
/// </summary>
/// <param name="at">The declaration at a file's line; null where none holds it.</param>
/// <param name="holding">What is held while the declarations are asked; null where nothing is.</param>
public sealed class GraphDeclarations(Func<string, int, EnclosingDeclaration?> at, IDisposable? holding = null) : IDisposable
{
    private readonly Func<string, int, EnclosingDeclaration?> _at = at ?? throw new ArgumentNullException(nameof(at));
    private IDisposable? _holding = holding;

    /// <summary>The declaration at <paramref name="line"/> of <paramref name="file"/>; null where none holds it.</summary>
    /// <param name="file">The file, relative to the tree with forward separators.</param>
    /// <param name="line">The line, from 1.</param>
    public EnclosingDeclaration? At(string file, int line) => _at(file, line);

    /// <summary>Lets go of what is held while the declarations are asked, once however often it is disposed.</summary>
    public void Dispose() => Interlocked.Exchange(ref _holding, null)?.Dispose();
}
