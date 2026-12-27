namespace DssHarness.Core.Git;

/// <summary>A commit, and those it was made on.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Parents">Its parents' ids, the one it was made on first; none where it began a history.</param>
public sealed record GitCommitParents(string Id, IReadOnlyList<string> Parents);

/// <summary>What a commit changed of one file.</summary>
/// <param name="Path">The file's path, from the repository's root.</param>
/// <param name="Kind">git's letter of the change: A for one added, M for one changed, D for one removed, T for one whose type changed.</param>
/// <param name="ModeBefore">The file's mode before; zeros where it was not there.</param>
/// <param name="ModeAfter">Its mode after; zeros where it is there no more.</param>
/// <param name="BlobAfter">The blob the commit holds there; zeros where it holds none.</param>
/// <param name="Patches">
/// The change itself, as <see cref="IGitClient.ListPatchesAsync"/> lists those of another history: one, or two where the
/// type changed, which git writes as a removal and an addition.
/// </param>
public sealed record GitFilePatch(GitName Path, char Kind, string ModeBefore, string ModeAfter, string BlobAfter, IReadOnlyList<string> Patches);
