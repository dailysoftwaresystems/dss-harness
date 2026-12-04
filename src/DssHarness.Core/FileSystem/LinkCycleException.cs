namespace DssHarness.Core.FileSystem;

/// <summary>
/// The links along a path lead back to one still being followed: the cycle a walk of them ends at (<see cref="LinkWalk"/>).
/// One way a link cannot be followed, so an <see cref="IOException"/> as the others are, and a type of its own for a reader
/// that answers it otherwise: on Windows a look through such a link on the way to a name finds nothing there.
/// </summary>
/// <param name="path">The path walked.</param>
/// <param name="step">The link met again.</param>
public sealed class LinkCycleException(string path, string step)
    : IOException($"The links along '{path}' lead back to '{step}', which is still being followed: they form a cycle.");
