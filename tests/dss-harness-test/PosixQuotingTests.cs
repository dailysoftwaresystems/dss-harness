using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>A word quoted for a POSIX shell as it stands (<see cref="PosixQuoting"/>).</summary>
public sealed class PosixQuotingTests
{
    /// <summary>
    /// A word is quoted whole in single quotes, each single quote of its own written as the quote closed, an escaped quote
    /// and the quote opened again - never a backslash inside the quotes, which a single-quoted word does not take - and an
    /// empty word is the two quotes alone.
    /// </summary>
    [Fact]
    public void AWord_IsQuotedWhole_EachOfItsOwnQuotesClosedEscapedAndOpenedAgain()
    {
        Assert.Equal("'a b'", PosixQuoting.Quoted("a b"));
        Assert.Equal("'it'\\''s'", PosixQuoting.Quoted("it's"));
        Assert.Equal("''\\'''\\'''", PosixQuoting.Quoted("''"));
        Assert.Equal("'$HOME \\ `x`'", PosixQuoting.Quoted("$HOME \\ `x`"));
        Assert.Equal("''", PosixQuoting.Quoted(string.Empty));
    }
}
