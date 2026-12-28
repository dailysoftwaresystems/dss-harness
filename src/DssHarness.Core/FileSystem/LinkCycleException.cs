namespace DssHarness.Core.FileSystem;

/// <summary>
/// The links along a path lead back to one still being followed: the cycle a walk of them ends at (<see cref="HeldLinkWalk"/>).
/// An <see cref="IOException"/>, as the runtime's own file calls answer such links, and a type of its own for a reader
/// that answers it otherwise: on Windows a look through such a link on the way to a name finds nothing there. It is the one
/// end of links that leads nowhere - the system, following the same links, meets the same cycle and opens nothing there
/// either (<see cref="DssHarness.Core.Results.KnownCauses.LeadsNowhere"/>) - so the one raise that a question of whether a place is hidden answers "not hidden"
/// (<see cref="IFileSystem.IsHidden"/>); every other raise of the walk is a place that cannot be told, which no caller
/// takes for one that is not hidden. Raised, as every end of a walk, only once every place the walk took is checked to
/// stand where it was judged: a directory swapped while the walk met the cycle, which the system would follow elsewhere,
/// is raised as moved in its place.
/// </summary>
/// <param name="path">The path walked.</param>
/// <param name="step">The link met again.</param>
public sealed class LinkCycleException(string path, string step)
    : IOException($"The links along '{path}' lead back to '{step}', which is still being followed: they form a cycle.")
{
    /// <summary>The link met again, by its path as the walk reached it.</summary>
    public string Step { get; } = step;

    /// <summary>
    /// The links being followed as the walk ended, each by its path as the walk reached it: what stands at any of them says
    /// where the path leads, so whoever may write one may lead it anywhere. Set by the walk; none where no walk raised this.
    /// </summary>
    public IReadOnlyList<string> Following { get; internal set; } = [];
}
