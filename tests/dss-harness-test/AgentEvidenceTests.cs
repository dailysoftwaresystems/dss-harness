using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>The evidence an agent's worktree holds, kept before the worktree is removed (<see cref="AgentEvidence"/>).</summary>
public sealed class AgentEvidenceTests
{
    /// <summary>
    /// Where the directory the evidence is kept in leads cannot be told past a place, the keeping raises that place - never
    /// evidence that could not be copied, said as the keeping's problem and gone on past.
    /// </summary>
    [Fact]
    public async Task EvidenceKeptWhereItLeadsUntoldPastAPlace_IsRaisedNamingIt_NeverEvidenceThatCouldNotBeCopied()
    {
        using var worktree = new TempDirectory();
        using var keeping = new TempDirectory();
        var harness = new HarnessFactory();
        worktree.WriteFile(Path.Combine("evidence", "run.log"), "measured\n");
        var destination = keeping.Combine("kept");
        var untold = new UntoldOn(harness.FileSystem, nameof(IFileSystem.CreateDirectory), destination);
        var evidence = new AgentEvidence(untold, harness.Platform);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => evidence.KeepAsync(worktree.Path, ["evidence"], measured: null, destination, TestContext.Current.CancellationToken));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.False(Directory.Exists(destination), "the keeping made the directory it could not tell");
    }

    /// <summary>
    /// The system's abort of a call the keeping makes - a cancellation nobody gave - is evidence that could not be kept, said
    /// in its words and in the code of a file failure the harness met (16), never a keeping that was interrupted: only a stop,
    /// on its own token and cancelled, is said so, in a stop's code. Either way nothing is kept and nothing is left where it
    /// would have been. The words and the code are one value, so neither is ever said without the other.
    /// </summary>
    [Fact]
    public async Task TheSystemsAbortOfTheKeeping_IsEvidenceThatCouldNotBeKept_AndAStopAloneIsAnInterruption()
    {
        using var worktree = new TempDirectory();
        using var keeping = new TempDirectory();
        var harness = new HarnessFactory();
        worktree.WriteFile(Path.Combine("evidence", "run.log"), "measured\n");
        var destination = keeping.Combine("kept");

        var aborted = await new AgentEvidence(new RaisingOn(harness.FileSystem, destination, new OperationCanceledException("the system ended the write.")), harness.Platform)
            .KeepAsync(worktree.Path, ["evidence"], measured: null, destination, TestContext.Current.CancellationToken);
        var stopped = await new AgentEvidence(new RaisingOn(harness.FileSystem, destination, new OperationCanceledException(new CancellationToken(canceled: true))), harness.Platform)
            .KeepAsync(worktree.Path, ["evidence"], measured: null, destination, TestContext.Current.CancellationToken);

        Assert.Equal(
            (new EvidenceUnkept("the evidence could not be read, copied or proved: the system ended the write", HarnessExit.FileFailed),
                new EvidenceUnkept("keeping it was interrupted", HarnessExit.Cancelled)),
            (aborted.Problem, stopped.Problem));
        Assert.Equal((0, 0), (aborted.Kept.Count, stopped.Kept.Count));
        Assert.False(Directory.Exists(destination), "the keeping left the directory it could not make");
    }

    /// <summary>
    /// Evidence that cannot be relied on as kept is never said in the code of success, however it is made: a deletion it
    /// stops would otherwise answer "not deleted" and exit 0. A code that ends one - a failure, a stop - is carried as given,
    /// and none can be set on a copy of one. Red where a problem could be made with code 0.
    /// </summary>
    [Fact]
    public void EvidenceThatCannotBeReliedOn_IsNeverSaidInTheCodeOfSuccess()
    {
        Assert.Equal(
            "Evidence that cannot be relied on as kept is said in the code of success: it was lost",
            Assert.Throws<ArgumentException>(() => new EvidenceUnkept("it was lost", HarnessExit.Success)).Message);
        Assert.Equal(
            (HarnessExit.FileFailed, HarnessExit.Cancelled, HarnessExit.CommandFailed),
            (new EvidenceUnkept("a", HarnessExit.FileFailed).Code, new EvidenceUnkept("b", HarnessExit.Cancelled).Code, new EvidenceUnkept("c", HarnessExit.CommandFailed).Code));
        Assert.Null(typeof(EvidenceUnkept).GetProperty(nameof(EvidenceUnkept.Code))!.SetMethod);
    }

    /// <summary>A file system that raises <paramref name="raised"/> where a directory is made at <paramref name="raisedFor"/>.</summary>
    private sealed class RaisingOn(IFileSystem inner, string raisedFor, Exception raised) : PassThroughFileSystem(inner)
    {
        public override void CreateDirectory(string path)
        {
            if (string.Equals(path, raisedFor, StringComparison.Ordinal))
            {
                throw raised;
            }

            base.CreateDirectory(path);
        }
    }
}
