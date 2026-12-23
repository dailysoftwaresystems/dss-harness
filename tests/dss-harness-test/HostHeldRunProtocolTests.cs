using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The lines of a held run: the resumed line an agent relaying it writes first on each stream, and the control lines the
/// machine that asked and the relaying agents write - each read back as written, and never another run's.
/// </summary>
public sealed class HostHeldRunProtocolTests
{
    private const string Nonce = "n-1";

    /// <summary>
    /// Each state reads back as written, with a carriage return or without, and with what reached the stream ahead of the
    /// agent glued onto it - and never as another run's.
    /// </summary>
    [Theory]
    [InlineData(HostRunState.Started)]
    [InlineData(HostRunState.Attached)]
    [InlineData(HostRunState.Ended)]
    [InlineData(HostRunState.Gone)]
    [InlineData(HostRunState.GoneAfterRestart)]
    [InlineData(HostRunState.Crashed)]
    public void AResumedLine_ReadsBackAsWritten(HostRunState state)
    {
        var line = HostAgentProtocol.ResumedLine(Nonce, state);

        Assert.True(HostAgentProtocol.TryReadResumedLine(line, Nonce, out var read));
        Assert.Equal(state, read);
        Assert.True(HostAgentProtocol.TryReadResumedLine(line + "\r", Nonce, out _));
        Assert.True(HostAgentProtocol.TryReadResumedLine("\u001b]0;prompt\u0007" + line, Nonce, out var glued));
        Assert.Equal(state, glued);
        Assert.False(HostAgentProtocol.TryReadResumedLine(line, "n-2", out _));
        Assert.False(HostAgentProtocol.TryReadResumedLine(line + " n-2", Nonce, out _));
    }

    /// <summary>The relayed line reads back as written, and never as another run's, nor as a line of the run that names it.</summary>
    [Fact]
    public void ARelayedLine_ReadsBackAsWritten()
    {
        Assert.Equal("host-agent: relayed n-1", HostAgentProtocol.RelayedLine(Nonce));
        Assert.True(HostAgentProtocol.IsRelayedLine("host-agent: relayed n-1\r", Nonce));
        Assert.False(HostAgentProtocol.IsRelayedLine("host-agent: relayed n-1", "n-2"));
        Assert.False(HostAgentProtocol.IsRelayedLine("a test printed host-agent: relayed n-1", Nonce));
    }

    /// <summary>Each control line reads back as written, and never as another run's or as an answer.</summary>
    [Theory]
    [InlineData(HostRunControl.Stop, "host-agent: stop n-1")]
    [InlineData(HostRunControl.Ack, "host-agent: ack n-1")]
    [InlineData(HostRunControl.Away, "host-agent: away n-1")]
    [InlineData(HostRunControl.Back, "host-agent: back n-1")]
    public void AControlLine_ReadsBackAsWritten(HostRunControl word, string written)
    {
        Assert.Equal(written, HostAgentProtocol.ControlLine(Nonce, word));
        Assert.True(HostAgentProtocol.TryReadControlLine(written, Nonce, out var read));
        Assert.Equal(word, read);
        Assert.False(HostAgentProtocol.TryReadControlLine(written, "n-2", out _));
        Assert.False(HostAgentProtocol.TryReadControlLine(HostAgentProtocol.BeatLine, Nonce, out _));
    }

    /// <summary>A run's line is relayed framed by the agent's name and its length, and closed by the agent's name.</summary>
    [Fact]
    public void ARunsLine_IsFramedAsWritten()
        => Assert.Equal("host-agent|10| built half|host-agent", HostAgentProtocol.Framed("built half"));

    /// <summary>A run's line framed unframes as it was, whatever it holds: nothing, the frame's own marks, a frame whole.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("built half")]
    [InlineData("a| b|host-agent")]
    [InlineData("host-agent|4| a| b|host-agent")]
    public void AFramedLine_UnframesAsItWas(string run)
    {
        Assert.True(HostAgentProtocol.TryUnframe(HostAgentProtocol.Framed(run), out var read));
        Assert.Equal(run, read);
    }

    /// <summary>
    /// A framed line that did not come whole is no line of the run's: cut short, in its line or in its end; with ssh's words
    /// glued onto what was left of it - as many of them as were cut off among them - or into it; a whole one with ssh's words
    /// glued after it; a frame naming its length with a sign, or none; and ssh's words alone.
    /// </summary>
    [Theory]
    [InlineData("host-agent|10| built")]
    [InlineData("host-agent|10| built half|host-agen")]
    [InlineData("host-agent|10| builtBroken pipe 255.")]
    [InlineData("host-agent|10| builtConnection reset half|host-agent")]
    [InlineData("host-agent|10| built half|host-agentConnection closed.")]
    [InlineData("host-agent|+1| a|host-agent")]
    [InlineData("host-agent|| |host-agent")]
    [InlineData("host-agent|10|host-agent")]
    [InlineData("Connection to the host closed by remote host.")]
    public void AFramedLineNotWhole_IsNoLineOfTheRuns(string line)
    {
        Assert.False(HostAgentProtocol.TryUnframe(line, out var read));
        Assert.Null(read);
    }

    /// <summary>
    /// What a relaying agent's connection carried that is no line of the run's is all of it but the lines that end as a frame
    /// does - whole, or cut at their head where only the stream's end was kept - with a carriage return or without: the
    /// agent's marks and words, ssh's, and a line the loss cut short with ssh's words glued onto it, in order, each cut by
    /// the one rule for a child's output and ended with a line feed, a carriage return its ending was never its own.
    /// </summary>
    [Fact]
    public void WhatAConnectionCarried_ButTheRunsLines_IsItsOwnWords()
        => Assert.Equal(
            "host-agent: started n-1\n"
                + "host-agent|30| test: steclient_loop: send disconnect: Broken pipe\n"
                + "Connection to the host closed by remote host.\n",
            HostAgentProtocol.Unrelayed(
                "|4| half|host-agent\n"
                + "host-agent: started n-1\n"
                + "host-agent|3| one|host-agent\r\n"
                + "host-agent|30| test: steclient_loop: send disconnect: Broken pipe\n"
                + "host-agent|3| two|host-agent\n"
                + "Connection to the host closed by remote host.\r\n"));

    /// <summary>
    /// Wherever the end kept of a stream begins in a line of the run's - within the frame's own end too, of which a letter or
    /// two are then all that is left - that line is none of the connection's own words. A stream kept whole has no such line: its
    /// first is some program's, whatever it spells. Red where a line is told by the whole of a frame's end alone.
    /// </summary>
    [Fact]
    public void ALineOfTheRunsCutAnywhereByTheEndKept_IsNoneOfTheConnectionsWords()
    {
        const string Own = "Unhandled exception. System.InvalidOperationException: the defect.\n";
        var line = HostAgentProtocol.Framed("built") + "\n";

        Assert.All(Enumerable.Range(0, line.Length), at => Assert.Equal(Own, HostAgentProtocol.Unrelayed(line[at..] + Own, cut: true)));
        Assert.Equal("agent\n" + Own, HostAgentProtocol.Unrelayed("agent\n" + Own));
        Assert.Equal((false, true, true), (StreamTail.MayBeCut("ab", 4), StreamTail.MayBeCut("abc", 4), StreamTail.MayBeCut("abcd", 4)));
    }

    /// <summary>
    /// The longest line of a run's journal that, framed, fits the line a machine is handed a line whole in: the next one
    /// longer does not, about a frame that gains a digit too; one at least; and on the line every machine reads its children's
    /// lines in, all of it but the frame.
    /// </summary>
    [Fact]
    public void TheLongestLineFramed_FitsTheLineAMachineHandsOn()
    {
        for (var longest = 1; longest <= 1000; longest++)
        {
            var fits = HostAgentProtocol.LongestFramed(longest);

            Assert.True(fits == 1 || HostAgentProtocol.Framed(new string('x', fits)).Length <= longest, $"{fits} for {longest}");
            Assert.True(HostAgentProtocol.Framed(new string('x', fits + 1)).Length > longest, $"{fits} for {longest}");
        }

        Assert.Equal(4, HostAgentProtocol.LongestFramed(29));
        Assert.Equal(9, HostAgentProtocol.LongestFramed(35));
        Assert.Equal(1, HostAgentProtocol.LongestFramed(1));
        Assert.Equal(0x3FFFFFDF - 34, HostAgentProtocol.LongestFramed(ProcessRunner.LongestLine));
    }

    /// <summary>The keeper is a host's own: no host is ever asked to run it.</summary>
    [Fact]
    public void TheKeeper_IsNeverForwarded() => Assert.True(HostAgentProtocol.IsNotForwardable(HostAgentProtocol.KeeperCommandName));
}
