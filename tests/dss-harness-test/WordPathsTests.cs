using DssHarness.Core.SetUps;

namespace DssHarness.Tests;

/// <summary>Which paths a word of a set-up's command may name to its program, read from its text alone (<see cref="WordPaths"/>).</summary>
public sealed class WordPathsTests
{
    /// <summary>
    /// A word names each path its text may give its program, each once and in the order first read: itself; its value
    /// after its first <c>=</c>; a short option's glued value and each piece a blank or an operator's character ends,
    /// neither whole; what curl's <c>@</c> and <c>&lt;</c> read; a file URL's path; and each part a <c>:</c> or a <c>;</c>
    /// separates - an option's value after its <c>:</c>, a container's source and target, curl's fields - a drive's colon
    /// kept with its path. A path read both whole and as a piece is whole. Red where any reading is passed over, a piece
    /// read whole or a whole path as a piece, or a drive's path split at its colon.
    /// </summary>
    [Fact]
    public void AWord_NamesEachPathItsTextMayGiveItsProgram_EachOnce()
    {
        static string Read(string word) => string.Join(" | ", WordPaths.Of(word).Select(path => path.Whole ? path.Path : $"{path.Path} (piece)"));

        Assert.Equal("a/b", Read("a/b"));
        Assert.Equal("--file=a/b | a/b", Read("--file=a/b"));
        Assert.Equal("-fa/b | a/b (piece)", Read("-fa/b"));
        Assert.Equal("-p:a/b | :a/b (piece) | -p | a/b", Read("-p:a/b"));
        Assert.Equal("@a/b | a/b", Read("@a/b"));
        Assert.Equal(
            "f=@a/b;type=text/plain | @a/b;type=text/plain | a/b;type=text/plain | f=@a/b | type=text/plain | @a/b | a/b",
            Read("f=@a/b;type=text/plain"));
        Assert.Equal("read a/b|c | read (piece) | a/b (piece) | c (piece)", Read("read a/b|c"));
        Assert.Equal(@"C:\x:/y | C:\x | /y", Read(@"C:\x:/y"));
        Assert.Equal("C:;x | C: | x", Read("C:;x"));

        const string Url = "file:///srv/a%20b/c.yml";
        var local = new Uri(Url).LocalPath;

        Assert.Contains("a b", local, StringComparison.Ordinal);
        Assert.Contains(WordPaths.Of(Url), path => path.Path == local && path.Whole);

        // Each character looked at a bounded number of times, however many parts and pieces a word holds.
        LinearWork.Holds(count => () => WordPaths.Of(string.Concat(Enumerable.Repeat("a:b c;", count))), 32, "steps of a word's readings");
    }
}
