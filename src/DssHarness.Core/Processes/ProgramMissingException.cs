namespace DssHarness.Core.Processes;

/// <summary>
/// A program whose start found none, read by the owner of that start (<see cref="UnplacedStarts.OrMissingAsync"/>) and said
/// in its words for the program missing: git's own client's (<c>GitClient</c>), for every git this tool starts. What it
/// kept is <see cref="Why"/>: the start's words where a look asked as it failed could not establish its place, null where
/// that look found it nowhere, or found it there as the start failed. Still a start that failed, so a reader of one ends it
/// as it ends any; and one that reads it through <see cref="UnplacedStarts.OrSaidMissingAsync"/> says it in its own
/// contract from <see cref="Why"/>, as over the start itself - verify-git's 1, every command's 14 - so a program missing
/// reads the same however many owners its start passed.
/// </summary>
/// <param name="fileName">The program, as its start named it.</param>
/// <param name="why">
/// What its start said, where no look could establish its place; null where a look found it nowhere, or found it as the
/// start failed.
/// </param>
/// <param name="message">The owner's words for it missing.</param>
public sealed class ProgramMissingException(string fileName, string? why, string message)
    : ProgramStartException(fileName, message)
{
    /// <summary>
    /// What its start said, where no look could establish its place, as <see cref="UnplacedStarts.OrMissingAsync"/>
    /// gave it; null where a look found it nowhere, or found it as the start failed.
    /// </summary>
    public string? Why { get; } = why;
}
