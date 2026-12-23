using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Pages;

/// <summary>
/// A write of a file a store keeps for a conversation that the file system failed: a file failure itself, so whoever
/// answers one answers it, in the words the conversation is told it by (<see cref="KeptAnswers.FailureSaid"/>) - what was
/// being written, as whoever wrote it knows and no reader of the failure does, and never the system's own words, which name
/// the file's path. What the system raised is kept as its cause, with what the write left
/// (<see cref="TemporaryBeside.Left"/>).
/// </summary>
/// <param name="failure">What the write raised (<see cref="Results.KnownCauses.FileFailure"/>).</param>
/// <param name="doing">What was being done, as a clause that begins with a verb's <c>-ing</c> form: <c>keeping its answer</c>.</param>
internal sealed class StoreWriteFailure(Exception failure, string doing)
    : IOException(KeptAnswers.FailureSaid(TemporaryBeside.Ending(failure), doing), failure)
{
    /// <summary>
    /// Whether the work whose record was being written did what it was asked, where the work had ended before the write - a leg
    /// tool's legs, which no failed record of them runs again; null where the failure ended the work itself.
    /// </summary>
    public bool? Done { get; init; }

    /// <summary>Whether what the write left was said for a person as it failed, so whoever answers the failure says nothing of it again.</summary>
    public bool LeftSaid { get; init; }
}
