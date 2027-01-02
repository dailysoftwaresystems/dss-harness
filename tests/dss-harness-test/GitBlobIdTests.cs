using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>The id git gives a file's bytes, told in this process (<see cref="GitBlobId"/>).</summary>
public sealed class GitBlobIdTests
{
    /// <summary>A file's id is the one <c>git hash-object</c> gives, in a repository of SHA-1 ids as in one of SHA-256, told by an id of the repository's; one of no length git's ids have is none.</summary>
    /// <param name="like">An id of the repository.</param>
    /// <param name="id">What git gives the file.</param>
    [Theory]
    [InlineData("0000000000000000000000000000000000000000", "ce013625030ba8dba906f756967f9e9ca394464a")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000", "2cf8d83d9ee29543b34a87727421fdecb7e3f3a183d337639025de576db9ebb4")]
    [InlineData("0000", null)]
    public void AFilesId_IsGits_SpeltAsItsRepositorysAre(string like, string? id)
    {
        using var file = new MemoryStream("hello\n"u8.ToArray());

        Assert.Equal(id, GitBlobId.Of(file, like, TestContext.Current.CancellationToken));
        Assert.True(file.CanRead, "the file is its caller's to close");
    }

    /// <summary>A file written to while it is read is given no id: what its header said is not what was read.</summary>
    [Fact]
    public void AFileWhoseLengthMoves_HasNoId()
    {
        using var file = new Growing("hello\n"u8.ToArray());

        Assert.Null(GitBlobId.Of(file, new string('0', GitObjectId.Sha1Length), TestContext.Current.CancellationToken));
    }

    /// <summary>A file that says it is a byte shorter than it is by the time it is read.</summary>
    private sealed class Growing(byte[] bytes) : MemoryStream(bytes)
    {
        public override long Length => base.Length - 1;
    }
}
