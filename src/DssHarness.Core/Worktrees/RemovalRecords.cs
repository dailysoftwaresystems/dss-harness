using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Worktrees;

/// <summary>
/// The two records that hold every worktree's entries together - the copies hosts keep, and git's records of its worktrees -
/// as one deletion read them, each indexed and asked for one worktree at a time: a deletion of many trees hands one of these
/// to each tree's removal, so however many there are each record is read once for all of them, where each removal reading
/// them for itself walked every entry again. A deletion of one tree is the case of one.
/// </summary>
/// <remarks>
/// Never older than the deletion that reads it, and read again once it was written since: the copies' record by how its file
/// stands now (<see cref="FileStanding"/>), whoever wrote it, git's once a removal of this deletion had git clear one
/// (<see cref="GitWritten"/>). A removal still reads the copies' record anew once it holds the copies it takes
/// (<see cref="HostCopyRecord.Holdings"/>), for a copy is removed only as it is recorded then.
/// </remarks>
public sealed class RemovalRecords
{
    private (FileStanding? Standing, RecordedCopies Copies)? _copies;
    private GitWorktreeRecords? _git;

    /// <summary>Every copy recorded, as it was read last, or read now where its file does not stand as it did then.</summary>
    /// <param name="record">The record of copies.</param>
    /// <param name="layout">The repository.</param>
    /// <exception cref="HarnessException">The record cannot be read, as <see cref="HostCopyRecord.Holdings"/> says it: nothing is kept then.</exception>
    internal RecordedCopies CopiesOf(HostCopyRecord record, HarnessLayout layout)
    {
        // Looked at before it is read, so one written between the two is read again the next time it is asked.
        var standing = record.Standing(layout);

        if (_copies is { Standing: { } then } kept && then.StandsAs(standing))
        {
            return kept.Copies;
        }

        var copies = record.Holdings(layout);
        _copies = (standing, copies);

        return copies;
    }

    /// <summary>git's records of its worktrees, read the first time they are asked and once again after git cleared one.</summary>
    /// <param name="read">Reads them.</param>
    internal async Task<GitWorktreeRecords> GitOfAsync(Func<Task<GitWorktreeRecords>> read)
        => _git ??= await read().ConfigureAwait(false);

    /// <summary>Says git was asked to clear a record of its own, so what was read of them no longer stands.</summary>
    internal void GitWritten() => _git = null;
}
