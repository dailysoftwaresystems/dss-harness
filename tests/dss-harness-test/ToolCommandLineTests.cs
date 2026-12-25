using DssHarness.Core.Hosts;

namespace DssHarness.Tests;

/// <summary>
/// How this tool writes an option given a value into a command line another of its processes reads, and reads one back
/// (<see cref="ToolCommandLine"/>).
/// </summary>
public sealed class ToolCommandLineTests
{
    /// <summary>
    /// An option given a value is one word with it, whatever the value begins with or holds - a value that begins with '-'
    /// or '@' is that value, never an option or a file of words - and an empty value is the option and an empty word.
    /// </summary>
    [Fact]
    public void AnOptionGivenAValue_IsOneWordWithIt_AndAnEmptyValueTheOptionAndAnEmptyWord()
    {
        Assert.Equal(["--filter=auth"], ToolCommandLine.Valued("--filter", "auth"));
        Assert.Equal(["--filter=--force-lock"], ToolCommandLine.Valued("--filter", "--force-lock"));
        Assert.Equal(["--filter=@options.rsp"], ToolCommandLine.Valued("--filter", "@options.rsp"));
        Assert.Equal(["--input=a=b:c"], ToolCommandLine.Valued("--input", "a=b:c"));
        Assert.Equal(["--here=wsl Ubuntu"], ToolCommandLine.Valued("--here", "wsl Ubuntu"));
        Assert.Equal(["--filter", string.Empty], ToolCommandLine.Valued("--filter", string.Empty));
    }

    /// <summary>
    /// The value an option is given is read back in either form a command line holds it - one word, as this build writes
    /// it, and the option then its value, as a request an earlier build held spells it - the first given; an option given
    /// none, or only one that begins with the same letters, gives none.
    /// </summary>
    [Fact]
    public void TheValueAnOptionIsGiven_IsReadInEitherForm()
    {
        Assert.Equal("native", ToolCommandLine.ValueOf(["test", "--legs=native", "--json"], "--legs"));
        Assert.Equal("native", ToolCommandLine.ValueOf(["test", "--legs", "native", "--json"], "--legs"));
        Assert.Equal("--force-lock", ToolCommandLine.ValueOf(["test", "--legs=native", "--filter=--force-lock", "--filter=x"], "--filter"));
        Assert.Equal("a=b", ToolCommandLine.ValueOf(["run", "--input=a=b"], "--input"));
        Assert.Equal(string.Empty, ToolCommandLine.ValueOf(["test", "--filter", string.Empty], "--filter"));
        Assert.Null(ToolCommandLine.ValueOf(["test", "--legs"], "--legs"));
        Assert.Null(ToolCommandLine.ValueOf(["test", "--legsx=native", "--legsnative"], "--legs"));
        Assert.Null(ToolCommandLine.ValueOf(["test"], "--legs"));
    }

    /// <summary>
    /// A held run's leg is read from its request in either form: as this build writes it, and as a run an earlier build held
    /// names it, so such a run keeps its leg.
    /// </summary>
    [Fact]
    public void AHeldRunsLeg_IsReadInEitherForm()
    {
        Assert.Equal("arm", HostRunRequested.LegOf(["build", "--legs=arm", "--json", "--here=ssh pi"]));
        Assert.Equal("arm", HostRunRequested.LegOf(["build", "--legs", "arm", "--json", "--here", "ssh pi"]));
        Assert.Null(HostRunRequested.LegOf(["help"]));
    }
}
