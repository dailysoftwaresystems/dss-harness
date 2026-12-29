using Xunit.Sdk;

namespace DssHarness.Tests;

/// <summary>
/// A red says itself whole: xUnit cuts a text it prints after 50 characters and a collection after five items, so a sentence of the tool's that a row
/// found where none was to be lost what it was about. This suite's own <c>xunit.runner.json</c> lifts both.
/// </summary>
public sealed class WholeRedsTests
{
    /// <summary>Each item of a collection is printed, and each to its last character; of an object, each member. Red where the settings do not reach the run.</summary>
    [Fact]
    public void AFailedAssertion_PrintsWhatItFoundWhole()
    {
        var said = Enumerable.Range(1, 40).Select(at => $"{new string('a', 400)} ends {at}.").ToArray();
        var members = new { A = 1, B = 2, C = 3, D = 4, E = 5, F = 6, Last = $"{new string('b', 400)} ends." };

        var collection = Assert.Throws<EmptyException>(() => Assert.Empty(said)).Message;
        Assert.All(said, one => Assert.Contains(one, collection, StringComparison.Ordinal));
        Assert.Contains(said[0], Assert.Throws<EqualException>(() => Assert.Equal(string.Empty, said[0])).Message, StringComparison.Ordinal);
        Assert.Contains(members.Last, Assert.Throws<NullException>(() => Assert.Null(members)).Message, StringComparison.Ordinal);
    }
}
