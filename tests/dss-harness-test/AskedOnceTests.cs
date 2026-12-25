using System.Globalization;
using DssHarness.Core;
using DssHarness.Core.Walks;

namespace DssHarness.Tests;

/// <summary>
/// Answers made by readings that ask for others (<see cref="AskedOnce{TKey, TAnswer}"/>): each answered from the innermost out
/// with no call inside a call, and what one of several that ask for one another holds reaches each of them.
/// </summary>
public sealed class AskedOnceTests
{
    /// <summary>
    /// A key is read for what it asks for and then with that answered, whatever asks for it and however often: twice in all,
    /// those it asks for answered before it; asked again later, it is given its answer and nothing is read. Red where a key
    /// asked for twice is answered twice, and where one is answered before what it asks for.
    /// </summary>
    [Fact]
    public void EachKeyIsReadForWhatItAsksFor_ThenAnsweredOnce_AfterThose()
    {
        var graph = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["top"] = ["x", "y", "x"],
            ["x"] = ["z"],
            ["y"] = ["z", "w"],
            ["z"] = [],
            ["w"] = [],
        };
        var read = new List<string>();
        var store = new AskedOnce<string, string>("none", NoRing<string>, StringComparer.Ordinal);

        Assert.Equal("top(x(z()),y(z(),w()),x(z()))", Of("top"));
        Assert.Equal(["top", "x", "z", "z", "x", "y", "w", "w", "y", "top"], read);

        read.Clear();

        Assert.Equal(("y(z(),w())", "top(x(z()),y(z(),w()),x(z()))"), (Of("y"), Of("top")));
        Assert.Empty(read);

        string Of(string key) => store.Of(key, () =>
        {
            read.Add(key);
            return $"{key}({string.Join(',', graph[key].Select(Of))})";
        });
    }

    /// <summary>
    /// What one of several keys that ask for one another holds reaches each of them, whichever is asked first, and what asks for
    /// them from outside; a ring that holds nothing is nothing known. Red where a key met again while it is read is taken for
    /// one that holds nothing there for good.
    /// </summary>
    /// <param name="first">The key asked first.</param>
    [Theory]
    [InlineData("given")]
    [InlineData("told")]
    [InlineData("kept")]
    [InlineData("outside")]
    public void WhatOneOfARingHolds_ReachesEachOfIt_WhicheverIsAskedFirst(string first)
    {
        var graph = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["outside"] = ["told"],
            ["told"] = ["given"],
            ["given"] = ["kept", "record"],
            ["kept"] = ["told"],
            ["record"] = [],
            ["idle"] = ["still", "idle"],
            ["still"] = ["idle"],
        };
        var store = new AskedOnce<string, bool>(false, static () => new AnyHolds(), StringComparer.Ordinal);

        Assert.True(Of(first));
        Assert.Equal([true, true, true, true], new[] { "outside", "told", "given", "kept" }.Select(Of));
        Assert.Equal([false, false], new[] { "idle", "still" }.Select(Of));

        // Every key is asked for, so that each reading asks the same whatever it is answered.
        bool Of(string key) => store.Of(key, () => graph[key].Select(Of).ToList().Contains(true) || key == "record");
    }

    /// <summary>
    /// Keys in a ring, each asking for the next and one of them holding something, are each read twice - for what it asks for, then
    /// once with the ring begun - and answered in work linear in them: 10, 1,000 and 100,000. Red where one of a ring is read
    /// again each time another turns.
    /// </summary>
    [Fact]
    public void ARing_IsAnswered_InWorkLinearInIt()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                return () =>
                {
                    var readings = 0;
                    var store = new AskedOnce<int, bool>(false, static () => new AnyHolds());

                    Assert.True(Of(0));
                    Assert.True(Of(size - 1));
                    Assert.Equal(2 * size, readings);

                    bool Of(int key) => store.Of(key, () =>
                    {
                        Work.Step();
                        readings++;
                        return Of((key + 1) % size) || key == size / 2;
                    });
                };
            },
            "a ring of keys that each ask for the next");

    /// <summary>
    /// Where a reading throws, the exception goes on and nothing it left open is kept: asked again, each is read afresh. Red
    /// where a key is left answered with nothing known for having been open when the exception passed.
    /// </summary>
    /// <param name="whenAsking">Whether it throws as it is read for what it asks for, or only once that is answered.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadingThatThrows_LeavesEachKeyToBeReadAfresh(bool whenAsking)
    {
        var failing = true;
        var readings = 0;
        var store = new AskedOnce<string, string>("none", NoRing<string>, StringComparer.Ordinal);

        Assert.Equal("not yet", Assert.Throws<InvalidOperationException>(() => Top()).Message);

        failing = false;

        Assert.Equal("top(below)", Top());

        string Top() => store.Of("top", () => $"top({Below()})");
        string Below() => store.Of("below", () => failing && (whenAsking || ++readings > 1) ? throw new InvalidOperationException("not yet") : "below");
    }

    /// <summary>
    /// A key a reading asks for only once another is answered is answered inside it. Red where what a reading did not ask for
    /// the first time is taken for nothing known.
    /// </summary>
    [Fact]
    public void AKeyAskedForOnlyOnceAnotherIsAnswered_IsAnsweredThere()
    {
        var store = new AskedOnce<string, string>("none", NoRing<string>, StringComparer.Ordinal);

        Assert.Equal("first, then second", store.Of("top", () => First() == "first" ? $"{First()}, then {Second()}" : First()));

        string First() => store.Of("first", () => "first");
        string Second() => store.Of("second", () => "second");
    }

    /// <summary>
    /// A chain of a hundred thousand keys, each asking for the next, is answered on a stack of a megabyte, which a reading called
    /// inside the one that asks for it would pass a few thousand keys in.
    /// </summary>
    [Fact]
    public async Task AChainOfAHundredThousandKeys_IsAnswered()
        => Assert.Equal(new ChildRunAnswer(0, "100000", ""), await ChildRun.MethodAsync(typeof(AskedOnceTests), nameof(ChainOfAHundredThousandKeys), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AChainOfAHundredThousandKeys_IsAnswered"/>: the answer of the chain's first key.</summary>
    internal static string ChainOfAHundredThousandKeys() => SmallStack.Run(() =>
    {
        var store = new AskedOnce<int, int>(0, NoRing<int>);

        return Of(0).ToString(CultureInfo.InvariantCulture);

        int Of(int key) => store.Of(key, () => key < 99_999 ? Of(key + 1) + 1 : 1);
    });

    /// <summary>For keys none of which is to ask for itself, through others or not.</summary>
    private static IAskedRing<TAnswer> NoRing<TAnswer>() => throw new InvalidOperationException("no key here asks for itself");
}
