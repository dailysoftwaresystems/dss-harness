using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Worktrees;
using Xunit;

namespace DssHarness.Tests;

/// <summary>The evidence a worktree keeps under the roots its agents write it to (<see cref="WorktreeEvidence"/>).</summary>
public sealed class WorktreeEvidenceTests
{
    /// <summary>
    /// Where the worktree leads cannot be told past a place the walk could not see past: whether a root leads out of it
    /// cannot be told either, so no root is listed as one that could not be read - the place is raised, named, for the
    /// command to refuse. Red where the untold place is listed as an unread root.
    /// </summary>
    [Fact]
    public void AWorktreeUntoldPastAPlace_IsRaisedNamingIt_NeverListedAsAnUnreadRoot()
    {
        using var temp = new TempDirectory();
        var worktree = temp.Combine("tree");

        temp.WriteFile(Path.Combine("tree", "evidence", "a.txt"), "a");

        var untold = new UntoldPast(new PhysicalFileSystem(FilePermissionsFactory.Create()), worktree);
        var raised = Assert.Throws<UntoldPathException>(() => WorktreeEvidence.Find(untold, StringComparison.Ordinal, worktree, ["evidence"]));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Message(worktree), raised.Message);
    }
}
