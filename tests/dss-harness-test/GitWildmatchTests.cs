using System.Text;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// git's own wildmatch, with names parted by slashes, as a conditional include on the git directory is weighed by it
/// (<see cref="GitWildmatch"/>), held to what git's own tests of it say (<c>t3070-wildmatch</c>), and the weighing of such a
/// condition (<see cref="GitMirrorSettings.GitDirectoryMatches"/>) to what git does with its pattern.
/// </summary>
public sealed class GitWildmatchTests
{
    /// <summary>
    /// Each pattern matches the whole path as git's wildmatch says, case folded where asked: <c>?</c> and <c>*</c> never
    /// across a slash; <c>**</c> across them only as a name of its own, <c>**/</c> nothing as well where it begins, never a
    /// run that ends elsewhere than at a slash; a set, negated, with ranges and named classes, a first <c>]</c> itself; a
    /// <c>\</c> the next byte as itself; a set left open, or a class of no name git knows, nothing at all.
    /// </summary>
    [Theory]
    [InlineData("foo", "foo", false, true)]
    [InlineData("foo", "bar", false, false)]
    [InlineData("", "", false, true)]
    [InlineData("???", "foo", false, true)]
    [InlineData("??", "foo", false, false)]
    [InlineData("*", "foo", false, true)]
    [InlineData("f*", "foo", false, true)]
    [InlineData("*f", "foo", false, false)]
    [InlineData("*foo*", "foo", false, true)]
    [InlineData("*ob*a*r*", "foobar", false, true)]
    [InlineData("*ab", "aaaaaaabababab", false, true)]
    [InlineData("foo\\*", "foo*", false, true)]
    [InlineData("foo\\*bar", "foobar", false, false)]
    [InlineData("f\\\\oo", "f\\oo", false, true)]
    [InlineData("*[al]?", "ball", false, true)]
    [InlineData("[ten]", "ten", false, false)]
    [InlineData("**[!te]", "ten", false, true)]
    [InlineData("**[!ten]", "ten", false, false)]
    [InlineData("t[a-g]n", "ten", false, true)]
    [InlineData("t[!a-g]n", "ten", false, false)]
    [InlineData("t[!a-g]n", "ton", false, true)]
    [InlineData("t[^a-g]n", "ton", false, true)]
    [InlineData("a[]]b", "a]b", false, true)]
    [InlineData("a[]-]b", "a-b", false, true)]
    [InlineData("a[]-]b", "a]b", false, true)]
    [InlineData("a[]-]b", "aab", false, false)]
    [InlineData("a[]a-]b", "aab", false, true)]
    [InlineData("]", "]", false, true)]
    [InlineData("foo*bar", "foo/baz/bar", false, false)]
    [InlineData("foo**bar", "foo/baz/bar", false, false)]
    [InlineData("foo/**/bar", "foo/baz/bar", false, true)]
    [InlineData("foo/**/bar", "foo/bar", false, true)]
    [InlineData("foo/**/bar", "foo/b/a/z/bar", false, true)]
    [InlineData("foo/**/bar", "foo/bazbar", false, false)]
    [InlineData("foo/**\\/bar", "foo/bar", false, false)]
    [InlineData("foo/**\\/bar", "foo/baz/bar", false, true)]
    [InlineData("foo/**/**/bar", "foo/b/a/z/bar", false, true)]
    [InlineData("foo?bar", "foo/bar", false, false)]
    [InlineData("foo[/]bar", "foo/bar", false, false)]
    [InlineData("**/foo", "foo", false, true)]
    [InlineData("**/foo", "XXX/foo", false, true)]
    [InlineData("**/foo", "bar/baz/foo", false, true)]
    [InlineData("*/foo", "bar/baz/foo", false, false)]
    [InlineData("**/bar*", "foo/bar/baz", false, false)]
    [InlineData("**/bar/*", "deep/foo/bar/baz", false, true)]
    [InlineData("**/bar/*", "deep/foo/bar/baz/", false, false)]
    [InlineData("**/bar/**", "deep/foo/bar/baz/", false, true)]
    [InlineData("**/bar/*", "deep/foo/bar", false, false)]
    [InlineData("**/bar/**", "deep/foo/bar/", false, true)]
    [InlineData("a/**", "a", false, false)]
    [InlineData("a/**", "a/", false, true)]
    [InlineData("[[:alpha:]][[:digit:]][[:upper:]]", "a1B", false, true)]
    [InlineData("[[:digit:][:upper:][:space:]]", "a", false, false)]
    [InlineData("[[:digit:][:upper:][:space:]]", "A", false, true)]
    [InlineData("[[:digit:][:upper:][:space:]]", " ", false, true)]
    [InlineData("[[:xdigit:]]", "5", false, true)]
    [InlineData("[[:xdigit:]]", "g", false, false)]
    [InlineData("[a-c[:digit:]x-z]", "5", false, true)]
    [InlineData("[a-c[:digit:]x-z]", "q", false, false)]
    [InlineData("[[:digit:]", "1", false, false)]
    [InlineData("[[:nothing:]]", "1", false, false)]
    [InlineData("[abc", "a", false, false)]
    [InlineData("[abc", "[abc", false, false)]
    [InlineData("[![:nothing:]]", "1", false, false)]
    [InlineData("abc\\", "abc", false, false)]
    [InlineData("[A-Z]", "a", true, true)]
    [InlineData("[a-z]", "A", true, true)]
    [InlineData("[[:upper:]]", "a", true, true)]
    [InlineData("/R/.GIT", "/r/.git", true, true)]
    [InlineData("/R/.GIT", "/r/.git", false, false)]
    public void APattern_MatchesAsGitsWildmatchSays(string pattern, string text, bool caseFold, bool matches)
        => Assert.Equal(matches, GitWildmatch.Matches(Encoding.UTF8.GetBytes(pattern), Encoding.UTF8.GetBytes(text), caseFold));

    /// <summary>
    /// A condition on the git directory is weighed as git weighs it: a whole pattern as it is, the git directory as named or
    /// whole; one not from the root at any depth; one that ends in a slash with everything below it; <c>~/</c> from the home
    /// directory, and as written where none is set; <c>./</c> from the configuration's own directory, which the git directory
    /// must start with whole, a slash after it; one from another user's home or git's own prefix not weighed at all.
    /// </summary>
    [Fact]
    public void AConditionOnTheGitDirectory_IsWeighedAsGitWeighsIt()
    {
        var names = new GitDirectoryNames("/link/r/.git", "/real/r/.git", "/real/r/.git", "/home/u");
        var homeless = names with { Home = null, Named = "/home/u/src/r/.git" };

        Assert.Equal(
            new bool?[] { true, true, false, true, true, true, false, false, true, false, true, true, true, null, null },
            new[]
            {
                GitMirrorSettings.GitDirectoryMatches("/link/r/.git", caseFold: false, names),
                GitMirrorSettings.GitDirectoryMatches("/real/r/.git", caseFold: false, names),
                GitMirrorSettings.GitDirectoryMatches("/real/r", caseFold: false, names),
                GitMirrorSettings.GitDirectoryMatches("/real/r/", caseFold: false, names),
                GitMirrorSettings.GitDirectoryMatches("r/.git", caseFold: false, names),
                GitMirrorSettings.GitDirectoryMatches("/REAL/R/", caseFold: true, names),
                GitMirrorSettings.GitDirectoryMatches("/REAL/R/", caseFold: false, names),
                GitMirrorSettings.GitDirectoryMatches("./", caseFold: false, names),
                GitMirrorSettings.GitDirectoryMatches("~/src/", caseFold: false, names with { Named = "/home/u/src/r/.git" }),
                GitMirrorSettings.GitDirectoryMatches("~/src/", caseFold: false, homeless),
                GitMirrorSettings.GitDirectoryMatches("./*", caseFold: false, names with { ConfigurationDirectory = "/real/r" }),
                GitMirrorSettings.GitDirectoryMatches("./.git", caseFold: false, names with { ConfigurationDirectory = "/real/r" }),
                GitMirrorSettings.GitDirectoryMatches("./.GIT", caseFold: true, names with { ConfigurationDirectory = "/REAL/R" }),
                GitMirrorSettings.GitDirectoryMatches("~other/", caseFold: false, names),
                GitMirrorSettings.GitDirectoryMatches("%(prefix)/r/", caseFold: false, names),
            });
    }

    /// <summary>
    /// As git weighs a condition on the git directory, the whole name first: where a <c>./</c>'s start fails on it, nothing more
    /// is weighed, though the name as named would pass; where its start passes and the rest fails, the name as named is
    /// weighed. And as git for Windows weighs one, where the system parts names by <c>\</c>: every name with <c>/</c>; a
    /// drive's root a root, weighed as it is; the home from <c>~</c> with <c>/</c>; a <c>.</c> before <c>\</c> kept so, its
    /// separator compared byte for byte with the <c>/</c> of the whole name, which it never meets.
    /// </summary>
    [Fact]
    public void AConditionOnTheGitDirectory_IsWeighedTheWholeNameFirst_EveryNameWithSlashes_AsGitForWindowsWeighsIt()
    {
        var linked = new GitDirectoryNames("/home/u/D/sub/r/.git", "/mnt/r/.git", "/home/u/D", "/home/u");
        var below = new GitDirectoryNames("/home/u/D/link/.git", "/home/u/D/real/.git", "/home/u/D", null);

        Assert.Equal(
            new bool?[] { false, true, true },
            new[]
            {
                GitMirrorSettings.GitDirectoryMatches("./sub/", caseFold: false, linked),
                GitMirrorSettings.GitDirectoryMatches("./link/", caseFold: false, below),
                GitMirrorSettings.GitDirectoryMatches("./real/", caseFold: false, below),
            });

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var windows = new GitDirectoryNames(@"C:\work\agent\.git", @"C:\work\agent\.git", @"C:\work", @"C:\Users\u");

        Assert.Equal(
            new bool?[] { true, true, true, true, true, false, false },
            new[]
            {
                GitMirrorSettings.GitDirectoryMatches("C:/work/", caseFold: false, windows),
                GitMirrorSettings.GitDirectoryMatches("C:/work/agent/.git", caseFold: false, windows),
                GitMirrorSettings.GitDirectoryMatches("work/agent/.git", caseFold: false, windows),
                GitMirrorSettings.GitDirectoryMatches("~/x/", caseFold: false, windows with { Named = @"C:\Users\u\x\r\.git", Whole = @"C:\Users\u\x\r\.git" }),
                GitMirrorSettings.GitDirectoryMatches("./agent/", caseFold: false, windows),
                GitMirrorSettings.GitDirectoryMatches(@".\agent/", caseFold: false, windows),
                GitMirrorSettings.GitDirectoryMatches("C:/other/", caseFold: false, windows),
            });
    }

    /// <summary>
    /// A <c>~</c> in a condition on the git directory is the home's real path, each link on the way followed, as git weighs it
    /// (its <c>interpolate_path</c> with the real home): a tree below a home reached through a link included; the home as
    /// named, which the git directory is not below, never; and where the real path cannot be told, nothing weighed.
    /// </summary>
    [Fact]
    public void AHomeInACondition_IsTheHomesRealPath()
    {
        var names = new GitDirectoryNames("/var/home/u/src/r/.git", "/var/home/u/src/r/.git", "/var/home/u/src/r/.git", "/home/u") { RealHome = "/var/home/u" };

        Assert.Equal(
            new bool?[] { true, false, null },
            new[]
            {
                GitMirrorSettings.GitDirectoryMatches("~/src/", caseFold: false, names),
                GitMirrorSettings.GitDirectoryMatches("~/src/", caseFold: false, names with { RealHome = null }),
                GitMirrorSettings.GitDirectoryMatches("~/src/", caseFold: false, names with { RealHome = string.Empty }),
            });
    }

    /// <summary>
    /// The home directory git reads <c>~</c> as (<see cref="GitHome"/>): <c>HOME</c> where it is set; else, on Windows alone,
    /// as git for Windows sets it as it starts - <c>HOMEDRIVE</c> and <c>HOMEPATH</c> where both name a directory, else
    /// <c>USERPROFILE</c> - and none elsewhere.
    /// </summary>
    [Fact]
    public void TheHomeGitReads_IsHome_ElseOnWindowsTheOneGitForWindowsSets()
    {
        static Func<string, string?> Of(params (string Name, string Value)[] variables)
            => name => variables.FirstOrDefault(variable => variable.Name == name).Value;

        var windows = OperatingSystem.IsWindows();

        Assert.Equal("/h", GitHome.Of(Of(("HOME", "/h"), ("USERPROFILE", "/p")), _ => true));
        Assert.Equal(windows ? @"C:\d" : null, GitHome.Of(Of(("HOMEDRIVE", "C:"), ("HOMEPATH", @"\d"), ("USERPROFILE", "/p")), _ => true));
        Assert.Equal(windows ? "/p" : null, GitHome.Of(Of(("HOMEDRIVE", "C:"), ("HOMEPATH", @"\d"), ("USERPROFILE", "/p")), _ => false));
        Assert.Equal(windows ? "/p" : null, GitHome.Of(Of(("HOME", ""), ("HOMEDRIVE", "C:"), ("USERPROFILE", "/p")), _ => true));
        Assert.Null(GitHome.Of(Of(), _ => true));
    }
}
