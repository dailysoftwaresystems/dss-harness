using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// The one way a reader works out a path its code makes (<see cref="PathText"/>): how its pieces are joined, how a path's
/// directory is gone up to, what a text names, and how any language's glob is one of files. A test writes a value the
/// reader does not see as <c>#</c> and the file's own directory as <c>@</c>.
/// </summary>
public sealed class PathTextTests
{
    /// <summary>What is joined goes below what it is joined to, alone where there is nothing, or where it begins at the file's own directory.</summary>
    /// <param name="left">What it is joined to.</param>
    /// <param name="right">What is joined.</param>
    /// <param name="joined">The path.</param>
    [Theory]
    [InlineData("a", "b", "a/b")]
    [InlineData("a/", "b", "a//b")]
    [InlineData("", "b", "b")]
    [InlineData("#", "b", "#/b")]
    [InlineData("a", "@/b", "@/b")]
    public void WhatIsJoined_IsBelowWhatItIsJoinedTo_OrWhereTheFileStands(string left, string right, string joined)
        => Assert.Equal(Marked(joined), PathText.Join(Marked(left), Marked(right)));

    /// <summary>
    /// Going up takes a path's last names away, and climbs once for each past its first - after a climb, and from the
    /// file's own directory, too - and never past a name that is not seen, which may be any number of names.
    /// </summary>
    /// <param name="path">A path.</param>
    /// <param name="levels">How many directories up.</param>
    /// <param name="above">Where that is.</param>
    [Theory]
    [InlineData("a/b", 1, "a")]
    [InlineData("a/b/", 1, "a")]
    [InlineData(@"a\b\c", 2, "a")]
    [InlineData("a/b", 0, "a/b")]
    [InlineData("a", 1, ".")]
    [InlineData("a", 3, "../..")]
    [InlineData("", 1, "..")]
    [InlineData(".", 1, "./..")]
    [InlineData("../a", 2, "../..")]
    [InlineData("@/a", 1, "@")]
    [InlineData("@/a", 2, "@/..")]
    [InlineData("@", 2, "@/../..")]
    [InlineData("#/a/b", 2, "#")]
    [InlineData("#/a", 9, "#")]
    [InlineData("a/x#", 1, "a/x#")]
    public void GoingUp_TakesNamesAway_ThenClimbs_AndStopsAtOneNotSeen(string path, int levels, string above)
        => Assert.Equal(Marked(above), PathText.Up(Marked(path), levels));

    /// <summary>
    /// A text names the names it says, cleaned. A value not seen is any directory before the first - as the rest of that
    /// name is, and what stands before it in a name of its own - any names between two, and the rest of a name, or any
    /// file, after the last; what climbs out again is below any directory once more. What begins at the file's own
    /// directory is there alone, and may be told by how a name ends. Where no name is seen, it names nothing, and neither
    /// does an address nor a text that is no path's.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="names">The names it says, after <c>@/</c> where they begin at the file's own directory; none where it names nothing.</param>
    /// <param name="within">What may be below them; none where they are the whole path.</param>
    [Theory]
    [InlineData("data/a.json", "data/a.json", null)]
    [InlineData(@".\data\\x\..\a.json", "data/a.json", null)]
    [InlineData("../data", "../data", null)]
    [InlineData("@/data/a.json", "@/data/a.json", null)]
    [InlineData("@/../data", "@/../data", null)]
    [InlineData("#/data/a.json", "data/a.json", null)]
    [InlineData("/#/#/a.json", "a.json", null)]
    [InlineData("/#/in/#", "in", "**")]
    [InlineData("#data/a.json", "a.json", null)]
    [InlineData("x#/a.json", "a.json", null)]
    [InlineData("/x#/in/a.json", "in/a.json", null)]
    [InlineData("../x#/a.json", "a.json", null)]
    [InlineData("#/x#/#/a.json", "a.json", null)]
    [InlineData("data/#", "data", "**")]
    [InlineData("data/x#", "data", "**")]
    [InlineData("data/#/", "data", "**")]
    [InlineData("data/#.json", "data", "**/*.json")]
    [InlineData("data/#/in/a.json", "data", "**/in/a.json")]
    [InlineData("data/x#y/a.json", "data", "**/a.json")]
    [InlineData("data/#/in/#", "data", "**")]
    [InlineData("data/#/in/#.json", "data", "**/*.json")]
    [InlineData("#/data/#", "data", "**")]
    [InlineData("data/#/../a.json", "a.json", null)]
    [InlineData("data/#/..x/a.json", "data", "**/..x/a.json")]
    [InlineData("@/#/../../a.json", "a.json", null)]
    [InlineData("@/#/a.json", "@/.", "**/a.json")]
    [InlineData("@/#Test.js", "@/.", "**/*Test.js")]
    [InlineData("@/#", null, null)]
    [InlineData("@/../#.js", null, null)]
    [InlineData("@", null, null)]
    [InlineData("@/..", null, null)]
    [InlineData("", null, null)]
    [InlineData(".", null, null)]
    [InlineData("../..", null, null)]
    [InlineData("#", null, null)]
    [InlineData("#/#", null, null)]
    [InlineData("x#", null, null)]
    [InlineData("x#/..", null, null)]
    [InlineData("data/#/..", null, null)]
    [InlineData("http://x/a.json", null, null)]
    [InlineData("a/@/b", null, null)]
    [InlineData("a\nb", null, null)]
    public void AText_NamesTheNamesItSays(string text, string? names, string? within)
        => Assert.Equal((names, within), Said(text));

    /// <summary>
    /// A text that begins at a value not seen - before its first name, in it, or past one it climbs out of - is open: the
    /// tree's file at its names is what it reads only where that value is the tree. One that begins where the code runs,
    /// below a name it says, or at its file's own directory, is not.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="open">Whether it begins at a value not seen.</param>
    [Theory]
    [InlineData("#/data/a.json", true)]
    [InlineData("#data/a.json", true)]
    [InlineData("x#/a.json", true)]
    [InlineData("data/#/../a.json", true)]
    [InlineData("@/#/../../a.json", true)]
    [InlineData("data/#/a.json", false)]
    [InlineData("data/a.json", false)]
    [InlineData("@/data/a.json", false)]
    public void AText_ThatBeginsAtAValueNotSeen_IsOpen(string text, bool open)
        => Assert.Equal(open, PathText.Of(Marked(text), 1, node: null)!.Open);

    /// <summary>
    /// A directory the code lists is what it lists of it, below whatever is not seen of it: one no name is seen of too
    /// where the code runs or the file stands, and never one that is not seen. What no glob says is everything.
    /// </summary>
    /// <param name="text">The directory's text.</param>
    /// <param name="below">What the code lists of it.</param>
    /// <param name="names">The names it says; none where it names nothing.</param>
    /// <param name="within">What is read below them.</param>
    [Theory]
    [InlineData("data", "*.json", "data", "*.json")]
    [InlineData("data", @"sub\[ab].sql", "data", "sub/*.sql")]
    [InlineData("data/#", "*.json", "data", "**/*.json")]
    [InlineData("data/#/in", "*.json", "data", "**/*.json")]
    [InlineData("data/#", "**/*.json", "data", "**/*.json")]
    [InlineData(".", "*.json", ".", "*.json")]
    [InlineData("..", "*", "..", "*")]
    [InlineData("x#", "*", ".", "**/*")]
    [InlineData("@", "**", "@/.", "**")]
    [InlineData("#/data", "*", "data", "*")]
    [InlineData("#", "*", null, null)]
    [InlineData("data/#/..", "*", null, null)]
    [InlineData("data", "", "data", "**")]
    [InlineData("data", "../*", "data", "**")]
    public void ADirectoryTheCodeLists_IsWhatItListsOfIt(string text, string below, string? names, string? within)
        => Assert.Equal((names, within), Said(text, below));

    /// <summary>
    /// A glob the code looks for is the directory it begins with and what it matches below that - where the code runs,
    /// where it begins with none, and never below one that is not seen; one a <c>!</c> begins leaves files out and names
    /// none, but where that marks a group; and one that matches one file is that file's path.
    /// </summary>
    /// <param name="text">The glob.</param>
    /// <param name="names">The directory it begins with; none where it names nothing.</param>
    /// <param name="within">What it matches below it.</param>
    [Theory]
    [InlineData("data/in/*.json", "data/in", "*.json")]
    [InlineData(@"./data/**\a?.json", "data", "**/a?.json")]
    [InlineData("*.json", ".", "*.json")]
    [InlineData("../*.json", "..", "*.json")]
    [InlineData("@/*.json", "@/.", "*.json")]
    [InlineData("#/data/*.json", "data", "*.json")]
    [InlineData("#/*.json", null, null)]
    [InlineData("x#/*.json", ".", "**/*.json")]
    [InlineData("data/#/*.json", "data", "**/*.json")]
    [InlineData("data/*/#.json", "data", "*/**/*.json")]
    [InlineData("data/a.json", "data/a.json", null)]
    [InlineData("!data/*.json", null, null)]
    [InlineData("!(a).json", ".", "*.json")]
    public void AGlobTheCodeLooksFor_IsWhatItMatchesBelowWhereItBegins(string text, string? names, string? within)
        => Assert.Equal((names, within), Said(text, pattern: true));

    /// <summary>A path is kept where its code makes it, by what makes it, with a character a file cuts in two replaced.</summary>
    [Fact]
    public void APath_IsKeptWhereItsCodeMakesIt()
    {
        var path = PathText.Of("data/a\uD83D", 7, "toy:A")!;

        Assert.Equal(("data/a\uFFFD", 7, "toy:A"), (path.Names, path.Line, path.Node?.Whole()));
        Assert.Null(path.Problem(7));

        var listed = PathText.Of("data", 7, node: null, below: "a\uD83D*")!;

        Assert.Equal(("data", "a\uFFFD*"), (listed.Names, listed.Within));
        Assert.Null(listed.Problem(7));
        Assert.Null(PathText.Of("data", 7, node: null)!.Node);
    }

    /// <summary>
    /// A glob any language writes is made one that matches whatever it does: a class of characters, alternatives within
    /// alternatives and a marked group are any text - any names, where they hold a separator - and what nothing closes is
    /// itself; a run of stars is names of its own, and any text beside another. A long one is made in time to its length.
    /// </summary>
    /// <param name="written">The glob, as its language writes it.</param>
    /// <param name="made">It, as one of files.</param>
    [Theory]
    [InlineData("data/*/a?.json", "data/*/a?.json")]
    [InlineData("./data//*.json", "data/*.json")]
    [InlineData("data/[ab].json", "data/*.json")]
    [InlineData("data/[a/b]x", "data/**/*x")]
    [InlineData("a]b[c", "a]b[c")]
    [InlineData("data/{a,{b,c}}.json", "data/*.json")]
    [InlineData("{a/b,c}.json", "**/*.json")]
    [InlineData("data/{a/b,c}", "data/**")]
    [InlineData("a{b", "a{b")]
    [InlineData("+(a|(b)).js", "*.js")]
    [InlineData("(a|b).js", "(a|b).js")]
    [InlineData("***/a", "**/a")]
    [InlineData("a/**b", "a/**/*b")]
    [InlineData("a/x**", "a/**")]
    [InlineData("", "")]
    public void AGlobOfAnyLanguage_MatchesWhateverItDoes(string written, string made)
        => Assert.Equal(made, PathText.Glob(written));

    /// <summary>
    /// A long text is made a path, and a long glob one of files, in work linear in their length - each character read and
    /// each level climbed a counted step (<see cref="LinearWork.Holds"/>) - whatever they open and never close.
    /// </summary>
    [Fact]
    public void ALongText_AndALongGlob_AreReadInWorkLinearInTheirLength()
    {
        static void Read(int length)
        {
            var open = 20 * length;

            Assert.Equal(("data", "**"), Said("data/" + string.Concat(Enumerable.Repeat("#/in/", length)) + "#"));
            Assert.Equal((null, null), Said(string.Concat(Enumerable.Repeat("#/", length))));
            Assert.Equal(new string('{', length), PathText.Glob(new string('{', length)));
            Assert.Equal("*" + new string('[', open), PathText.Glob("[a]" + new string('[', open)));
            Assert.Equal("*", PathText.Glob(new string('{', length) + new string('}', length)));
            Assert.Equal(string.Join('/', Enumerable.Repeat("..", length)), PathText.Up(string.Empty, length));
        }

        LinearWork.Holds(length => () => Read(length), 2_000, "a long text and a long glob");

        const int Length = 200_000;
        const int Open = 4_000_000;

        Assert.Equal(("data", "**"), Said("data/" + string.Concat(Enumerable.Repeat("#/in/", Length)) + "#"));
        Assert.Equal((null, null), Said(string.Concat(Enumerable.Repeat("#/", Length))));
        Assert.Equal(new string('{', Length), PathText.Glob(new string('{', Length)));
        Assert.Equal("*" + new string('[', Open), PathText.Glob("[a]" + new string('[', Open)));
        Assert.Equal("*", PathText.Glob(new string('{', Length) + new string('}', Length)));
        Assert.Equal(string.Join('/', Enumerable.Repeat("..", Length)), PathText.Up(string.Empty, Length));
    }

    /// <summary>What <paramref name="text"/> names, with its marks: its names, after <c>@/</c> where they begin at the file's own directory, and what may be below them.</summary>
    private static (string? Names, string? Within) Said(string text, string? below = null, bool pattern = false)
        => PathText.Of(Marked(text), 1, node: null, below, pattern) is { } path ? (path.Beside ? $"@/{path.Names}" : path.Names, path.Within) : (null, null);

    private static string Marked(string text)
        => text.Replace("@", PathText.Here, StringComparison.Ordinal).Replace("#", PathText.Unseen, StringComparison.Ordinal);
}
