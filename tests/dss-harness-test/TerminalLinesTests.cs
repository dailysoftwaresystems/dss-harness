using DssHarness.Core.Execution;

namespace DssHarness.Tests;

/// <summary>The lines a person types at the process's terminal: what ends them, and what does not.</summary>
public sealed class TerminalLinesTests
{
    /// <summary>
    /// A reading of a Windows console that gives no line because an interrupt ended it is begun again, and the line typed
    /// next is the next line; one that gives none otherwise is the end of the input.
    /// </summary>
    [Fact]
    public void AReadingAnInterruptEnded_IsBegunAgain_AndOneThatGivesNoLineOtherwise_IsTheInputsEnd()
    {
        var readings = new Queue<(string? Line, bool Interrupted)>(
        [
            (null, true),
            (null, true),
            ("typed after two interrupts", false),
            ("typed", true),
            (null, false),
            ("after the end", false),
        ]);
        var interrupted = false;
        var lines = new TerminalLines(
            () =>
            {
                (var line, interrupted) = readings.Dequeue();
                return line;
            },
            () => interrupted);

        Assert.Equal(["typed after two interrupts", "typed", null], [lines.Next(), lines.Next(), lines.Next()]);
        Assert.Equal(("after the end", false), Assert.Single(readings));
    }

    /// <summary>
    /// Where the input is no Windows console, no interrupt ends a reading of it: one that gives no line is the end of the
    /// input, read once.
    /// </summary>
    [Fact]
    public void AnInputThatIsNoWindowsConsole_EndsAtTheFirstReadingThatGivesNoLine()
    {
        var readings = new Queue<string?>(["typed", null, "after the end"]);
        var lines = new TerminalLines(readings.Dequeue, interrupted: null);

        Assert.Equal(["typed", null], [lines.Next(), lines.Next()]);
        Assert.Equal("after the end", Assert.Single(readings));
    }

    /// <summary>
    /// Ctrl+Z first on a line is the end of the input at a Windows console, whatever follows it there; further in a line, and
    /// in an input that is no console, it is a character of the line.
    /// </summary>
    /// <param name="console">Whether the input is a Windows console.</param>
    /// <param name="typed">The line read.</param>
    /// <param name="line">What the person gave.</param>
    [Theory]
    [InlineData(true, "\u001a", null)]
    [InlineData(true, "\u001aand more", null)]
    [InlineData(true, "a\u001a", "a\u001a")]
    [InlineData(true, "", "")]
    [InlineData(false, "\u001a", "\u001a")]
    public void CtrlZFirstOnALine_IsTheInputsEnd_AtAWindowsConsoleAlone(bool console, string typed, string? line)
        => Assert.Equal(line, new TerminalLines(() => typed, console ? () => false : null).Next());

    /// <summary>
    /// An input that can no longer be read has ended: a failure of the reading, a denial of it, the system's abort of it as
    /// the runtime raises one, and a terminal that is none are each the end, and nothing is read after it.
    /// </summary>
    /// <param name="raised">The failure, by its name in <see cref="RaisingStream"/>; null for a terminal that is none.</param>
    [Theory]
    [InlineData("failed")]
    [InlineData("denied")]
    [InlineData("aborted")]
    [InlineData(null)]
    public void AnInputThatCanNoLongerBeRead_HasEnded(string? raised)
    {
        var read = 0;
        var lines = new TerminalLines(
            () =>
            {
                read++;
                throw raised is null ? new InvalidOperationException("there is no terminal") : RaisingStream.Raised(raised);
            },
            () => false);

        Assert.Null(lines.Next());
        Assert.Equal(1, read);
    }
}
