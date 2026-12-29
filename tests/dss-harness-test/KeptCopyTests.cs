using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>A copy of a commit the engine keeps between its uses (<see cref="KeptCopy"/>): what is said while git makes one, moves it or puts it back.</summary>
public sealed class KeptCopyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// git that does not end at a copy, for a filter or a hook of the repository's that never does, is told every five minutes with the copy's place, and ends with the caller's stop. Red where the
    /// wait says nothing.
    /// </summary>
    /// <param name="does">What git does: it makes a copy, moves the one that stands on another commit, or puts back the one that stands on this one.</param>
    [Theory]
    [InlineData("make")]
    [InlineData("move")]
    [InlineData("put back")]
    public async Task AGitThatDoesNotEndAtACopy_IsTold_AndEndsWithTheStop(string does)
    {
        using var temp = new TempDirectory();
        var clock = new TimerClock();
        var told = new List<string>();
        var output = Substitute.For<IHarnessOutput>();
        output.Info("advisor", Arg.Do<string>(told.Add));
        var copy = temp.Combine("copy");
        var worktrees = Substitute.For<IWorktreeService>();

        if (does != "make")
        {
            temp.WriteFile("copy/.git/HEAD", "elsewhere\n");
            worktrees.FindCopyAsync(temp.Path, copy, Arg.Any<CancellationToken>()).Returns(new GitWorktree(copy, new string(does == "move" ? 'b' : 'a', 40), Branch: null, IsMain: false, IsBare: false));
        }

        worktrees.CreateCopyAsync(temp.Path, copy, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => NeverAsync(call.ArgAt<CancellationToken>(3)));
        worktrees.MoveCopyAsync(temp.Path, copy, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => NeverAsync(call.ArgAt<CancellationToken>(3)));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var standing = new KeptCopy(worktrees, new PhysicalFileSystem(FilePermissionsFactory.Create()), output, "advisor", "the advisor reads", string.Empty, clock).StandAsync(temp.Path, copy, new string('a', 40), stop.Token);

        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);

        for (var tellings = 0; tellings < 2; tellings++)
        {
            clock.Advance(Waits.SaidEvery);
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        }

        var asked = $"git to {does} the copy '{copy}' the advisor reads, {does switch { "make" => "of", "move" => "to", _ => "on" }} commit {ReportText.Commit(new string('a', 40))}";
        Assert.Equal([$"has waited 5m00s for {asked}", $"has waited 10m00s for {asked}"], told);
        await stop.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => standing);

        static async Task<WorktreeOutcome> NeverAsync(CancellationToken stop)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stop);
            throw new InvalidOperationException("it ended");
        }
    }
}
