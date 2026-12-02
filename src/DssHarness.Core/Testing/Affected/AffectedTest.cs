namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// One test the graph says a change reaches or a doubt adds, in the selection's own storable shape: the graph's
/// <c>GraphAffectedTest</c> with what it is listed by (<c>ExtractTest</c>) flattened, for <c>ExtractTest.Groups</c> may hold
/// nulls, which a stored list refuses. What a strategy says holds it is its own (<c>ITestShardStrategy.Holding</c>).
/// </summary>
/// <param name="Id">The graph's id of the test.</param>
/// <param name="Qualified">Where the graph declares it.</param>
/// <param name="Path">The declaring file, from the tree's root, with <c>/</c> between.</param>
/// <param name="Start">The line it begins on.</param>
/// <param name="End">The line it ends on.</param>
/// <param name="Frameworks">The frameworks it may be of (<see cref="Codebase.CodeTestFrameworks"/>); empty where nothing says any.</param>
/// <param name="Groups">The names a runner prints before its own, outermost first; a <see langword="null"/> entry where code makes one; <see langword="null"/> where there are none.</param>
/// <param name="Name">Its own name; <see langword="null"/> where code makes it.</param>
/// <param name="Title">The title a runner prints in the place of its name; <see langword="null"/> where its marks give none.</param>
/// <param name="Cases">Whether a runner makes several cases of it.</param>
/// <param name="ByType">Whether only a test type runs it.</param>
/// <param name="Tags">The tags it carries; <see langword="null"/> where it carries none.</param>
/// <param name="RunBy">The type that runs it.</param>
/// <param name="Types">The running type's name after the types around it, outermost first.</param>
/// <param name="Scope">The namespace or other scope.</param>
/// <param name="Files">The files that declare the running type.</param>
public sealed record AffectedTest(
    string Id, string Qualified, string Path, int Start, int End,
    IReadOnlyList<string> Frameworks,
    IReadOnlyList<string?>? Groups, string? Name, string? Title, bool Cases, bool ByType, IReadOnlyList<string>? Tags,
    string? RunBy, IReadOnlyList<string> Types, string? Scope, IReadOnlyList<string> Files);
