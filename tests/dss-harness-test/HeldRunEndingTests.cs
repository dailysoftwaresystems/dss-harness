using DssHarness.Core.Hosts;

namespace DssHarness.Tests;

/// <summary>
/// How a held run ends for the machine that reads it (<see cref="HeldRunEnding"/>): each transition of its one state - a
/// stream's part of the end marked, the keeper's defect, a stop - what it makes of the marks, and the line it writes on the
/// run's input. The state is replaced whole by one compare-and-set per transition, so whether a mark claims the
/// acknowledgement is decided by that transition alone; these rows hold what each decides, which no interleaving of the
/// two streams' readers changes.
/// </summary>
public sealed class HeldRunEndingTests
{
    private const string Nonce = "n-1";

    private static readonly string Ack = HostAgentProtocol.ControlLine(Nonce, HostRunControl.Ack);
    private static readonly string Stop = HostAgentProtocol.ControlLine(Nonce, HostRunControl.Stop);

    /// <summary>
    /// A run's end is acknowledged by the mark that brings it all in - its relayed line and its completion line, in either
    /// order - and by that mark alone: the first marks its part, claims nothing and writes nothing; the second claims the
    /// acknowledgement and writes it, once.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARunsEnd_IsAcknowledgedByTheMarkThatBringsItAllIn_InEitherOrder(bool relayedFirst)
    {
        var input = new HeldRunInput();
        var ending = new HeldRunEnding(input, Nonce);

        Assert.False(relayedFirst ? ending.Relayed() : ending.Completed());
        Assert.Equal(new HeldRunEndMarks(Relayed: relayedFirst, Completed: !relayedFirst, Crashed: false, HeldRunAck.Owed), ending.Marks);
        Assert.False(ending.AllIn);
        Assert.Null(HostResults.Written(input.Lines));

        Assert.True(relayedFirst ? ending.Completed() : ending.Relayed());
        Assert.Equal(new HeldRunEndMarks(Relayed: true, Completed: true, Crashed: false, HeldRunAck.Claimed), ending.Marks);
        Assert.True(ending.AllIn);
        Assert.Equal(Ack, HostResults.Written(input.Lines));

        // Written once, and the input left open: the acknowledgement ends nothing of it.
        Assert.Null(HostResults.Written(input.Lines));
        Assert.False(HostResults.InputEnded(input.Lines));
    }

    /// <summary>
    /// Once the acknowledgement is claimed, every later claim loses: a stream marking its part again - a completion line or
    /// a relayed line read twice - claims nothing and writes nothing, so the run's end is acknowledged once.
    /// </summary>
    [Fact]
    public void ASecondClaim_Loses_SoTheEndIsAcknowledgedOnce()
    {
        var input = new HeldRunInput();
        var ending = new HeldRunEnding(input, Nonce);

        Assert.False(ending.Relayed());
        Assert.True(ending.Completed());
        Assert.Equal(Ack, HostResults.Written(input.Lines));

        Assert.False(ending.Completed());
        Assert.False(ending.Relayed());
        Assert.Equal(new HeldRunEndMarks(Relayed: true, Completed: true, Crashed: false, HeldRunAck.Claimed), ending.Marks);
        Assert.Null(HostResults.Written(input.Lines));
    }

    /// <summary>
    /// A stop ends the run's input - its stop line, then the input's end - and refuses an acknowledgement not claimed yet: the
    /// end read after it is all in, as the try reads it, but claims nothing and writes nothing, to an input that has ended.
    /// </summary>
    [Fact]
    public void AClaimAfterAStop_IsRefused_TheInputEndedWithTheStop()
    {
        var input = new HeldRunInput();
        var ending = new HeldRunEnding(input, Nonce);

        ending.Stop();

        Assert.Equal(new HeldRunEndMarks(Relayed: false, Completed: false, Crashed: false, HeldRunAck.Refused), ending.Marks);
        Assert.Equal(Stop, HostResults.Written(input.Lines));
        Assert.True(HostResults.InputEnded(input.Lines));

        Assert.False(ending.Relayed());
        Assert.False(ending.Completed());
        Assert.Equal(new HeldRunEndMarks(Relayed: true, Completed: true, Crashed: false, HeldRunAck.Refused), ending.Marks);
        Assert.True(ending.AllIn);
        Assert.True(HostResults.InputEnded(input.Lines));
    }

    /// <summary>
    /// A stop after the acknowledgement was claimed stops the run all the same - its stop line after the acknowledgement,
    /// then the input's end - and leaves the claim as it was.
    /// </summary>
    [Fact]
    public void AStopAfterTheClaim_StillStopsTheRun_AfterItsAcknowledgement()
    {
        var input = new HeldRunInput();
        var ending = new HeldRunEnding(input, Nonce);

        Assert.False(ending.Completed());
        Assert.True(ending.Relayed());

        ending.Stop();

        Assert.Equal(new HeldRunEndMarks(Relayed: true, Completed: true, Crashed: false, HeldRunAck.Claimed), ending.Marks);
        Assert.Equal(Ack, HostResults.Written(input.Lines));
        Assert.Equal(Stop, HostResults.Written(input.Lines));
        Assert.True(HostResults.InputEnded(input.Lines));
    }

    /// <summary>
    /// The keeper's defect, said by the relaying agent, is the run's end as the try reads it - all in, whatever of its
    /// streams was read - and refuses its acknowledgement: no part marked after it claims one, and nothing is written, for
    /// the host keeps what it recorded of the defect.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeepersDefect_IsTheRunsEnd_AndRefusesItsAcknowledgement(bool completedFirst)
    {
        var input = new HeldRunInput();
        var ending = new HeldRunEnding(input, Nonce);

        if (completedFirst)
        {
            Assert.False(ending.Completed());
        }

        ending.Crashed();

        Assert.Equal(new HeldRunEndMarks(Relayed: false, Completed: completedFirst, Crashed: true, HeldRunAck.Refused), ending.Marks);
        Assert.True(ending.AllIn);

        Assert.False(ending.Relayed());
        Assert.False(ending.Completed());
        Assert.Equal(new HeldRunEndMarks(Relayed: true, Completed: true, Crashed: true, HeldRunAck.Refused), ending.Marks);
        Assert.Null(HostResults.Written(input.Lines));
        Assert.False(HostResults.InputEnded(input.Lines));
    }
}
