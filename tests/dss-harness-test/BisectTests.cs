using DssHarness.Core.Walks;

namespace DssHarness.Tests;

/// <summary>The one search of what is in order: the place found, and how few are asked.</summary>
public sealed class BisectTests
{
    /// <summary>The first place that is reached is found wherever it is, and how many there are where none is, each asked of at most once for each time they halve.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(7, 3)]
    [InlineData(8, 4)]
    [InlineData(1000, 10)]
    public void TheFirstPlaceReached_IsFound_ByAskingFew(int count, int most)
    {
        for (var first = 0; first <= count; first++)
        {
            var asked = new List<int>();

            Assert.Equal(first, Bisect.First(count, at =>
            {
                asked.Add(at);
                return at >= first;
            }));
            Assert.InRange(asked.Count, 0, most);
            Assert.All(asked, at => Assert.InRange(at, 0, count - 1));
        }
    }
}
