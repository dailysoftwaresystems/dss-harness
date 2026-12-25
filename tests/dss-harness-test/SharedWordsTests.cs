using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>The words of a command a reading hands from one command to the next (SharedWords).</summary>
public sealed class SharedWordsTests
{
    /// <summary>
    /// What a reader asks of a command's words is answered alike of words that are shared and of words in a list of their
    /// own (WordsAfter): the words, by their place and in turn, and their count; those from each on, none past the last; the next that begins with a dash,
    /// and with a dash or a slash; whether each is plain; the words with one put before them, and without some of them.
    /// Red where either answers otherwise.
    /// </summary>
    /// <param name="words">The words, parted at spaces.</param>
    [Theory]
    [InlineData("")]
    [InlineData("npm")]
    [InlineData("npm run x -- --a /b w")]
    [InlineData("/a b -c d$ e")]
    [InlineData("a b c")]
    public void AListOfSharedWords_AnswersAsAListOfItsOwnDoes(string words)
    {
        string[] own = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var store = new SharedWords.Store();
        IReadOnlyList<string> shared = store.Of(own);

        Assert.Equal(own, shared);
        Assert.Equal(own, Enumerable.Range(0, shared.Count).Select(at => shared[at]));
        Assert.Equal(((IReadOnlyList<string>)own).Plain(), shared.Plain());
        Assert.Equal(["x", .. own], shared.Led("x"));
        Assert.Equal(((IReadOnlyList<string>)own).Led("x"), shared.Led("x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => shared[own.Length]);

        for (var at = 0; at <= own.Length + 1; at++)
        {
            Assert.Equal(own.Skip(at), shared.After(at));
            Assert.Equal(((IReadOnlyList<string>)own).After(at), shared.After(at));
            Assert.Equal(((IReadOnlyList<string>)own).Dashed(at), shared.Dashed(at));
            Assert.Equal(((IReadOnlyList<string>)own).Marked(at), shared.Marked(at));
            Assert.Equal(own.Where((_, each) => each != at && each != 0), shared.Without([at, 0]));
            Assert.Equal(((IReadOnlyList<string>)own).Without([at, 0]), shared.Without([at, 0]));
        }
    }

    /// <summary>
    /// The same words are one list of their store, however they came to be: made whole, put before others, or left by
    /// taking some away - and words that differ in one are another. Red where a list is made anew for words the store holds,
    /// so a script handed the same words by two commands is read again.
    /// </summary>
    [Fact]
    public void TheSameWords_AreOneList_HoweverTheyCameToBe()
    {
        var store = new SharedWords.Store();
        var words = store.Of(["run", "x", "w"]);

        Assert.Same(words, store.Of(["run", "x", "w"]));
        Assert.Same(words, store.Of(["run"], store.Of(["x", "w"])));
        Assert.Same(words, store.Of(words));
        Assert.Same(words, store.Of(["run", "--prefix", ".", "x", "w"]).Without([1, 2]));
        Assert.Same(words, store.Of(["go", "x", "w"]).From(0, "run"));
        Assert.Same(words.From(1), store.Of(["npm", "x", "w"]).From(1));
        Assert.Same(store.None, words.From(3));
        Assert.NotSame(words, store.Of(["run", "x", "v"]));
    }
}
