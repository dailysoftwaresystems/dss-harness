using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The grammar of a path pattern the agent clients' rules take: gitignore's, read by
/// <see cref="GlobPattern"/> alone and never by the configured path lists' matcher, whose grammar
/// is poorer on purpose. Each rule of the grammar is pinned here, because nothing else reads a
/// pattern until the policy that renders these rules is built.
/// </summary>
public sealed class GlobPatternTests
{
    /// <summary>
    /// A trailing <c>/**</c> matches everything beneath what precedes it and not that path itself:
    /// a rule refuses what is written <em>in</em> a place, and the example the plan itself gives is
    /// <c>.github/**</c>.
    /// </summary>
    [Fact]
    public void ATrailingDoubleStar_MatchesEverythingBeneath_AndNotThePlaceItself()
    {
        var pattern = GlobPattern.Parse(".github/**");

        Assert.True(pattern.Matches(".github/workflows/ci.yml"));
        Assert.True(pattern.Matches(".github/a"));
        Assert.False(pattern.Matches(".github"));
        Assert.False(pattern.Matches("docs/.github/notes"));
    }

    /// <summary>A leading <c>**/</c> matches the name that follows at any depth, and at the root.</summary>
    [Fact]
    public void ALeadingDoubleStar_MatchesTheNameAtAnyDepth()
    {
        var pattern = GlobPattern.Parse("**/cache");

        Assert.True(pattern.Matches("cache"));
        Assert.True(pattern.Matches("src/cache"));
        Assert.True(pattern.Matches("src/cache/x.tmp"));

        // Matched on whole segments: a name that merely ends the same way is a different name.
        Assert.False(pattern.Matches("src/mycache"));
    }

    /// <summary>
    /// A <c>**</c> in the middle matches any number of segments, none included: gitignore's own
    /// example, where a zero-segment match is the case a reader would otherwise file as a bug.
    /// </summary>
    [Fact]
    public void AMiddleDoubleStar_MatchesAnyNumberOfSegments_NoneIncluded()
    {
        var pattern = GlobPattern.Parse("a/**/b");

        Assert.True(pattern.Matches("a/b"));
        Assert.True(pattern.Matches("a/x/b"));
        Assert.True(pattern.Matches("a/x/y/b"));
        Assert.False(pattern.Matches("a"));
        Assert.False(pattern.Matches("b"));
    }

    /// <summary>A path of many segments is matched in work linear in them: every depth it could be covered at is decided in one pass.</summary>
    [Fact]
    public void APathOfManySegments_IsMatchedInLinearWork()
    {
        static string Path(int segments) => string.Join('/', Enumerable.Repeat("a", segments));

        var outside = GlobPattern.Parse("**/private/**");
        var inside = GlobPattern.Parse("**/a/**");

        LinearWork.Holds(segments => () => outside.Matches(Path(segments)), 1_000);
        LinearWork.Holds(segments => () => inside.Matches(Path(segments)), 1_000);
        Assert.False(outside.Matches(Path(1_000)));
        Assert.True(inside.Matches(Path(1_000)));
    }

    /// <summary>
    /// A pattern of many <c>**</c> is matched in work linear in its places however many ways it could split a path among
    /// them - each place in the pattern against each in the path decided once - and a run of <c>**</c> is one, a trailing
    /// run one or more still.
    /// </summary>
    [Fact]
    public void APatternOfManyDoubleStars_IsMatchedInLinearWork()
    {
        static GlobPattern Spread(int stars) => GlobPattern.Parse(string.Concat(Enumerable.Repeat("**/a/", stars)) + "zzz");

        var path = string.Join('/', Enumerable.Repeat("a", 30));
        LinearWork.Holds(stars => () => Spread(stars).Matches(path), 15);
        LinearWork.Holds(segments => () => Spread(15).Matches(string.Join('/', Enumerable.Repeat("a", segments))), 30);
        Assert.False(Spread(15).Matches(path));
        Assert.True(Spread(15).Matches(path + "/zzz"));

        Assert.Equal("a/**/b", GlobPattern.Parse("a/**/**/**/b").ToString());
        Assert.Equal("a/**", GlobPattern.Parse("a/**/**").ToString());
        Assert.False(GlobPattern.Parse("a/**/**").Matches("a"));
        Assert.True(GlobPattern.Parse("a/**/**").Matches("a/b"));
    }

    /// <summary>
    /// A <c>*</c> matches any run of characters within one segment and never across a separator:
    /// the one difference from a shell glob that a rule's meaning turns on.
    /// </summary>
    [Fact]
    public void AStar_MatchesWithinASegment_AndNeverAcrossASeparator()
    {
        var pattern = GlobPattern.Parse("docs/*.md");

        Assert.True(pattern.Matches("docs/readme.md"));
        Assert.True(pattern.Matches("docs/a-b-c.md"));
        Assert.False(pattern.Matches("docs/inner/readme.md"));
        Assert.False(pattern.Matches("docs/readme.txt"));

        // A name may hold a '*' of its own, which the pattern's '*' runs over as any other character.
        Assert.True(GlobPattern.Parse("**/*.env").Matches("*prod.env"));
        Assert.True(GlobPattern.Parse("**/*.env").Matches("a/*x.env"));
        Assert.True(GlobPattern.Parse("**/secret*").Matches("secret*x"));
        Assert.False(GlobPattern.Parse("**/*.env").Matches("*prod.txt"));
    }

    /// <summary>A <c>?</c> matches one character of a segment, and nothing else does.</summary>
    [Fact]
    public void AQuestionMark_MatchesExactlyOneCharacter()
    {
        var pattern = GlobPattern.Parse("file?.txt");

        Assert.True(pattern.Matches("file1.txt"));
        Assert.True(pattern.Matches("fileX.txt"));
        Assert.False(pattern.Matches("file.txt"));
        Assert.False(pattern.Matches("file12.txt"));
    }

    /// <summary>
    /// A pattern holding a separator is matched from the root; one holding none matches that name
    /// at any depth - and everything beneath a matched name, as gitignore reads it.
    /// </summary>
    [Fact]
    public void APatternHoldingNoSeparator_MatchesTheNameAtAnyDepth_AndBeneathIt()
    {
        var name = GlobPattern.Parse("notes");

        Assert.True(name.Matches("notes"));
        Assert.True(name.Matches("src/notes"));
        Assert.True(name.Matches("src/notes/today.txt"));
        Assert.False(name.Matches("release-notes"));

        var rooted = GlobPattern.Parse("docs/README.md");

        Assert.True(rooted.Matches("docs/README.md"));
        Assert.False(rooted.Matches("en/docs/README.md"));
    }

    /// <summary>
    /// A pattern's backslashes are read as separators on every system, and a leading <c>./</c> or separator on a path is
    /// read past, so a pattern written one way matches a path written the other. A path's own names are parted as this
    /// system parts them: a backslash in it a separator on Windows, and on Linux and macOS a character of a name - which a
    /// question mark matches, beneath which no pattern of a directory reaches, and which holds no <c>..</c> to climb by.
    /// </summary>
    [Fact]
    public void APatternSpeltWithEitherSeparator_MatchesAllTheSame_AndAPathAsItsSystemPartsIt()
    {
        var pattern = GlobPattern.Parse(@"docs\**\*.md");

        Assert.True(pattern.Matches("docs/readme.md"));
        Assert.True(pattern.Matches("./docs/inner/readme.md"));

        // A leading separator is normalised away on the candidate's side as on the pattern's: what
        // the rule rules on is a relative path.
        Assert.True(GlobPattern.Parse("docs/**").Matches("/docs/readme.md"));

        Assert.Equal("docs/**/*.md", pattern.ToString());

        var windows = OperatingSystem.IsWindows();

        Assert.Equal(
            (windows, windows, !windows, windows, !windows),
            (pattern.Matches(@"docs\inner\readme.md"), GlobPattern.Parse("a/**").Matches(@"a\b"), GlobPattern.Parse("a?b").Matches(@"a\b"),
                GlobPattern.Parse("a/**").Refuses(@"a\b"), GlobPattern.Reads(@"a\..\b")));
    }

    /// <summary>
    /// A name of white space alone is read nowhere, wherever it stands in a path: so a file so named is read alike whichever
    /// directory a listing begins at - its own, where the path is the name alone, or one above it - and a name that only
    /// holds spaces among other characters is read as any. Why it is not read is answered as a cause of its own.
    /// </summary>
    [Fact]
    public void ANameOfWhiteSpaceAlone_IsReadNowhere_WhereverItStands()
    {
        string[] paths = ["   ", "names/   ", "names/\t/x", "   /x", "names/a b.txt"];

        Assert.Equal([false, false, false, false, true], paths.Select(GlobPattern.Reads));
        Assert.Equal<UnreadPath?>(
            [UnreadPath.WhiteSpaceName, UnreadPath.WhiteSpaceName, UnreadPath.WhiteSpaceName, UnreadPath.WhiteSpaceName, null],
            paths.Select(path => GlobPattern.Unread(path)));
    }

    /// <summary>
    /// A pattern that cannot be read is refused naming why, and brackets are ordinary characters:
    /// a reader who writes a character class is told what the matcher does with it rather than
    /// having it guessed at.
    /// </summary>
    [Fact]
    public void APatternThatCannotBeRead_IsRefusedNamingWhy()
    {
        Assert.Equal("is empty", GlobPattern.Problem(""));
        Assert.Equal("is empty", GlobPattern.Problem("/"));

        Assert.Equal(
            "holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments",
            GlobPattern.Problem("a**b"));
        Assert.Equal(
            "holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments",
            GlobPattern.Problem("***"));

        // A misspelling the file system would read past is refused by the one spelling rule this
        // shares with the configured path lists: a pattern that looks right and matches nothing is
        // a rule that silently protects nothing.
        Assert.Equal(
            "holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'a/b'",
            GlobPattern.Problem("a//b"));
        Assert.Equal(
            "holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'a/b'",
            GlobPattern.Problem("a/./b"));

        Assert.Null(GlobPattern.Problem("[a]/x"));
        Assert.Null(GlobPattern.Problem("**"));

        var refused = Assert.Throws<HarnessException>(() => GlobPattern.Parse("src/**cache"));
        Assert.Equal(
            "the pattern 'src/**cache' holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments",
            refused.Message);
        Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
    }

    /// <summary>
    /// A leading separator anchors the pattern to the root, exactly as a middle one does, though
    /// normalising the pattern takes the separator away: the anchoring is decided from the pattern
    /// as written.
    /// </summary>
    [Fact]
    public void ALeadingSeparator_AnchorsThePattern_AsAMiddleOneDoes()
    {
        var pattern = GlobPattern.Parse("/docs");

        Assert.True(pattern.Matches("docs"));
        Assert.True(pattern.Matches("docs/readme.md"));
        Assert.False(pattern.Matches("src/docs"));
    }

    /// <summary>
    /// The extreme shapes of the grammar, pinned because a rule turns on each: a pattern of only
    /// <c>**</c> matches every path; so does <c>**/**</c>, through a leading <c>**</c> that takes
    /// no segments; and brackets are a class, matched by their own letters too - and by those alone in another tool's pattern.
    /// </summary>
    [Fact]
    public void TheExtremeShapes_MatchAsTheGrammarSays()
    {
        foreach (var everything in new[] { "**", "**/**" })
        {
            Assert.True(GlobPattern.Parse(everything).Matches("a"));
            Assert.True(GlobPattern.Parse(everything).Matches("a/b/c"));
        }

        var brackets = GlobPattern.Parse("[a]");

        Assert.True(brackets.Matches("[a]"));
        Assert.True(brackets.Matches("a"));
        Assert.False(brackets.Matches("b"));

        var others = GlobPattern.OfFiles("[a]");

        Assert.True(others.Matches("[a]"));
        Assert.False(others.Matches("a"));
        Assert.Null(GlobPattern.ProblemOfFiles("a{b"));
    }

    /// <summary>
    /// A plain anchored pattern covers everything beneath what it matches, as the <c>**</c> shapes
    /// do: gitignore matches a directory by matching what is written inside it.
    /// </summary>
    [Fact]
    public void APlainAnchoredPattern_CoversEverythingBeneathItsMatch()
    {
        var pattern = GlobPattern.Parse("docs/README.md");

        Assert.True(pattern.Matches("docs/README.md"));
        Assert.True(pattern.Matches("docs/README.md/inner/note.txt"));
        Assert.False(pattern.Matches("docs/other.md"));
    }

    /// <summary>A <c>?</c> matches one character of a segment, and a whole segment may be only it.</summary>
    [Fact]
    public void AWholeSegmentOfQuestionMarks_MatchesThatManyCharacters()
    {
        var pattern = GlobPattern.Parse("docs/?");

        Assert.True(pattern.Matches("docs/a"));
        Assert.False(pattern.Matches("docs/ab"));
    }

    /// <summary>
    /// A trailing separator anchors nothing, as gitignore reads it - only a leading or middle one
    /// does - and says the pattern names a directory: <c>build/</c> matches what is beneath a
    /// <c>build</c> at any depth, and never a path whose last segment is <c>build</c>, which is all
    /// a rule asked about a path can know is not a directory. The rules are handed to a client as its
    /// own deny rules, which read the pattern so.
    /// </summary>
    [Fact]
    public void ATrailingSeparator_AnchorsNothing_AndMatchesOnlyWhatIsBeneathADirectory()
    {
        var directory = GlobPattern.Parse("build/");

        Assert.True(directory.Matches("build/out.o"));
        Assert.True(directory.Matches("src/build/out.o"));
        Assert.True(directory.Matches("src/build/obj/out.o"));
        Assert.False(directory.Matches("build"));
        Assert.False(directory.Matches("src/build"));
        Assert.False(directory.Matches("src/rebuild/out.o"));

        // A middle separator anchors it, the trailing one still naming a directory.
        var rooted = GlobPattern.Parse("src/build/");

        Assert.True(rooted.Matches("src/build/out.o"));
        Assert.False(rooted.Matches("src/build"));
        Assert.False(rooted.Matches("lib/src/build/out.o"));
    }

    /// <summary>
    /// A pattern's spelling reads back as the same matcher, so a rule rendered from it means what the
    /// pattern meant: anchoring and a trailing separator survive, where joining the segments alone
    /// once made <c>/docs</c> read as <c>docs</c> - a name at any depth.
    /// </summary>
    [Theory]
    [InlineData("/docs", "/docs")]
    [InlineData("./docs", "/docs")]
    [InlineData("docs", "docs")]
    [InlineData("build/", "build/")]
    [InlineData("/build/", "/build/")]
    [InlineData(@"src\build\", "src/build/")]
    [InlineData("/**", "/**")]
    [InlineData("**/cache", "**/cache")]
    [InlineData(".github/**", ".github/**")]
    public void APatternsSpelling_ReadsBackAsTheSameMatcher(string pattern, string spelled)
    {
        var once = GlobPattern.Parse(pattern);
        var twice = GlobPattern.Parse(once.ToString());

        Assert.Equal(spelled, once.ToString());
        Assert.Equal(spelled, twice.ToString());

        foreach (var path in new[] { "docs", "docs/a.md", "en/docs", "en/docs/a.md", "build", "build/x", "src/build/x", ".github/ci.yml", "a/cache/x" })
        {
            Assert.Equal(once.Matches(path), twice.Matches(path));
        }
    }

    /// <summary>
    /// A misspelling is asked of the pattern as written, by the one spelling rule the configured
    /// lists are held to, so a pattern refused there is refused here: <c>././x</c> once passed, read
    /// past one <c>./</c> at a time. A <c>..</c> segment is refused in its own words, since no path a
    /// pattern is matched against holds one - by the rule that refuses a configured path outside the
    /// tree, while the configured lists' spelling rule stays as it was released; and the root alone,
    /// which no path in it is.
    /// </summary>
    [Fact]
    public void AMisspelledPattern_IsRefusedByTheOneSpellingRuleBothMatchersShare()
    {
        const string Dotted = "holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'x'";
        const string Climbing = "holds a '..' segment, which no path inside the tree holds, so it would name nothing; name the path from the tree's root";

        Assert.Equal(Dotted, GlobPattern.Problem("././x"));
        Assert.Equal(Dotted, PathPatterns.Problem("././x"));
        Assert.Equal(Climbing, GlobPattern.Problem("../x/**"));
        Assert.Equal(Climbing, GlobPattern.Problem("a/../b"));
        Assert.Null(PathPatterns.Misspelling("../x"));

        foreach (var root in new[] { ".", "./", "/." })
        {
            Assert.Equal("is '.', the root itself, which no path in it is; write '**' for everything beneath it", GlobPattern.Problem(root));
        }
    }

    /// <summary>
    /// A path is compared by the case rule of the tree it is in: folded, where the tree's file system
    /// folds case - <c>Docs/README.MD</c> is <c>docs/readme.md</c> there - and exact where it does
    /// not, with <c>?</c> and <c>*</c> matching as ever.
    /// </summary>
    [Fact]
    public void APathInATreeThatFoldsCase_IsMatchedFolded_AndOnlyThere()
    {
        var pattern = GlobPattern.Parse("docs/*.md");

        Assert.True(pattern.Matches("Docs/README.MD", StringComparison.OrdinalIgnoreCase));
        Assert.False(pattern.Matches("Docs/README.MD"));
        Assert.False(pattern.Matches("Docs/README.MD", StringComparison.Ordinal));
        Assert.True(GlobPattern.Parse("**/Cach?").Matches("src/CACHE/x", StringComparison.OrdinalIgnoreCase));
        Assert.False(GlobPattern.Parse("**/Cach?").Matches("src/CACHE/x"));

        var refused = Assert.Throws<ArgumentException>(() => pattern.Matches("docs/a.md", StringComparison.InvariantCultureIgnoreCase));

        Assert.Equal("comparison", refused.ParamName);
    }

    /// <summary>
    /// A check that refuses matches a path over the key it compares names by (<c>GlobPattern.Refuses</c>), so every
    /// spelling a file system takes for a name the pattern matches is matched where the runtime's ignore-case comparison
    /// misses it: <c>ß</c> as <c>ss</c> and <c>ss</c> as <c>ß</c>, marks in another order and composed, one Georgian
    /// script as another - and a dotless i as I, as that comparison too takes it; no other path. A pattern the key cannot
    /// match soundly is said (<c>GlobPattern.RefusingProblem</c>), and a refusal asked of one is no answer.
    /// </summary>
    [Fact]
    public void ACheckThatRefuses_MatchesEverySpellingOfAName_OverTheKey()
    {
        var spellings = new[]
        {
            ("secrets/stra\u00DFe/**", "SECRETS/STRASSE/key"),
            ("**/strasse", "a/Stra\u00DFe/b"),
            ("e\u0316\u0301/*", "\u00E9\u0316/x"),
            ("\u10A0*.txt", "\u10D0a.txt"),
        };

        Assert.Equal([true, true, true, true], spellings.Select(pair => GlobPattern.Parse(pair.Item1).Refuses(pair.Item2)));
        Assert.Equal([false, false, false, false], spellings.Select(pair => GlobPattern.Parse(pair.Item1).Matches(pair.Item2, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(
            (true, false, false),
            (GlobPattern.Parse("f\u0131le.txt").Refuses("FILE.TXT"), GlobPattern.Parse("secrets/**").Refuses("public/x"), GlobPattern.Parse("stra\u00DFe").Refuses("strase")));

        const string Unsound = "holds '\u0301x' right after a wildcard, beginning with a mark of a canonical class other than 0 once decomposed (an accented letter's), an iota or half of a surrogate pair, which "
            + "the key a refusal compares names by may join to what the wildcard matches, so no match of it is sure";

        Assert.Equal((Unsound, (string?)null), (GlobPattern.RefusingProblem("docs/*\u0301x"), GlobPattern.RefusingProblem("docs/**/stra\u00DFe*")));
        Assert.Equal(
            $"the pattern 'docs/*\u0301x' {Unsound}",
            Assert.Throws<NotSupportedException>(() => GlobPattern.Parse("docs/*\u0301x").Refuses("docs/a\u0301x")).Message);
    }

    /// <summary>
    /// A lone <c>**</c> names a segment at any depth, any segment, and a check that refuses by it refuses every path, as
    /// the matcher it is read for matches each; a lone <c>**/</c> every path beneath a directory, and never a name of the
    /// root itself.
    /// </summary>
    [Fact]
    public void ALoneDoubleStar_RefusesWhatItMatches()
    {
        var asked = new[] { ("**", "a"), ("**", "x/b.txt"), ("**/", "a/b"), ("**/", "a") };

        Assert.Equal([true, true, true, false], asked.Select(pair => GlobPattern.Parse(pair.Item1).Refuses(pair.Item2)));
        Assert.Equal([true, true, true, false], asked.Select(pair => GlobPattern.Parse(pair.Item1).Matches(pair.Item2)));
    }

    /// <summary>
    /// A path that is not spelled as the tree's owner spells one - empty or the root alone, a <c>.</c> or
    /// <c>..</c> segment, a name of white space alone at any depth, a path of white space alone among them, a doubled
    /// separator - is the
    /// caller's mistake, refused rather than matched or missed, by a match and a refusal alike, its
    /// cause said: <c>docs/../secrets/key</c> once read as no match of <c>secrets/**</c>, which is
    /// the one path it names.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="cause">What the refusal says of it.</param>
    [Theory]
    [InlineData("/", "it is the root alone")]
    [InlineData(".", "it is the root alone")]
    [InlineData("./", "it is the root alone")]
    [InlineData("docs/../secrets/key", "it holds a '..' segment")]
    [InlineData("../secrets/key", "it holds a '..' segment")]
    [InlineData("secrets//key", "it holds a '.' segment or a doubled separator")]
    [InlineData("secrets/./key", "it holds a '.' segment or a doubled separator")]
    [InlineData("secrets/ /key", "it holds a name of white space alone")]
    [InlineData("secrets/\t", "it holds a name of white space alone")]
    [InlineData("", "it is the root alone")]
    [InlineData(" ", "it holds a name of white space alone")]
    [InlineData("   ", "it holds a name of white space alone")]
    public void APathNotSpelledAsTheTreeSpellsOne_IsRefused_NeverMatchedOrMissed(string path, string cause)
    {
        var pattern = GlobPattern.Parse("secrets/**");
        var refused = Assert.Throws<ArgumentException>(() => pattern.Matches(path));

        Assert.Equal("relativePath", refused.ParamName);
        Assert.Equal($"'{path}' is no path a pattern reads: {cause} (Parameter 'relativePath')", refused.Message);
        Assert.Equal(refused.Message, Assert.Throws<ArgumentException>(() => pattern.Refuses(path)).Message);
    }

    /// <summary>
    /// An entry of a list of a tree's own paths - a work item's owned paths, a step's writes - is read from the tree's root
    /// whatever it holds: a name with no separator is the root's own, a pattern is anchored there, and <c>**</c> is how an
    /// entry says any depth. The rules' reading of the same entries is the other one, at any depth, each for its own lists.
    /// </summary>
    [Fact]
    public void AnEntryReadFromTheRoot_IsAnchoredThere_WhateverItHolds()
    {
        var file = GlobPattern.FromRoot("calc.c", NoDirectories);
        var glob = GlobPattern.FromRoot("*.c", NoDirectories);

        Assert.True(file.Matches("calc.c"));
        Assert.False(file.Matches("src/calc.c"));
        Assert.True(glob.Matches("calc.c"));
        Assert.False(glob.Matches("src/calc.c"));
        Assert.True(GlobPattern.FromRoot("**/*.c", NoDirectories).Matches("src/calc.c"));
        Assert.True(GlobPattern.FromRoot(@"src\calc.c", NoDirectories).Matches("src/calc.c"));
        Assert.True(GlobPattern.Parse("calc.c").Matches("src/calc.c"));
    }

    /// <summary>
    /// A path read from the root names that one path, and holds what is beneath it only where it names a directory - one
    /// the tree holds, or one written with a trailing separator, which names what is beneath it alone; a path the tree does
    /// not hold names none. A pattern keeps its meaning: a directory it matches covers what is beneath it.
    /// </summary>
    [Fact]
    public void APathReadFromTheRoot_HoldsWhatIsBeneathIt_OnlyWhereItNamesADirectory()
    {
        Func<string, bool> directories = LiveTree.Writing;
        var file = GlobPattern.FromRoot("calc.c", directories);
        var directory = GlobPattern.FromRoot("src/click", directories);
        var notThere = GlobPattern.FromRoot("src/new", directories);
        var written = GlobPattern.FromRoot("src/new/", directories);

        Assert.True(file.Matches("calc.c"));
        Assert.False(file.Matches("calc.c/inner.c"));
        Assert.True(directory.Matches("src/click"));
        Assert.True(directory.Matches("src/click/testing.py"));
        Assert.True(notThere.Matches("src/new"));
        Assert.False(notThere.Matches("src/new/a.py"));
        Assert.True(written.Matches("src/new/a.py"));
        Assert.False(written.Matches("src/new"));
        Assert.True(GlobPattern.FromRoot("src/*", directories).Matches("src/click/testing.py"));
        Assert.True(directories("src/click"));
        Assert.False(directories("calc.c"));
        Assert.False(directories("src/new"));
    }

    /// <summary>
    /// Two entries read from the root overlap only where some path a tree can hold is matched by both: root-level names
    /// never meet each other or a nested file - the live runs' refusals of <c>calc.c</c> against <c>Makefile</c> and of
    /// <c>pyproject.toml</c> against <c>src/click/testing.py</c> met through paths beneath a file - nor a pattern that
    /// reaches beneath one; a directory the tree holds meets its files, a pattern what it matches, and a path the tree does
    /// not hold an entry that names only paths beneath it by its own names, which are real only where it is a directory.
    /// </summary>
    [Theory]
    [InlineData("calc.c", "Makefile", false)]
    [InlineData("Makefile", "src/a.c", false)]
    [InlineData("pyproject.toml", "src/click/testing.py", false)]
    [InlineData("uv.lock", "pyproject.toml", false)]
    [InlineData("README.md", "*/tests/**", false)]
    [InlineData("README.md", "**/bin/**", false)]
    [InlineData("NOTES.md", "**/*.lock", false)]
    [InlineData("calc.c", "calc.c", true)]
    [InlineData("calc.c", "/calc.c", true)]
    [InlineData("src/click", "src/click/testing.py", true)]
    [InlineData("src/click", "src/click/**", true)]
    [InlineData("src/click/", "src/click/testing.py", true)]
    [InlineData("src/click", "src/*/testing.py", true)]
    [InlineData("src/new", "src/new/a.py", true)]
    [InlineData("src/new", "src/new/**", true)]
    [InlineData("src/new", "src/new/", true)]
    [InlineData("src/new", "src/*/a.py", false)]
    [InlineData("*.toml", "pyproject.toml", true)]
    [InlineData("*.c", "src/calc.c", false)]
    [InlineData("**/*.py", "src/click/testing.py", true)]
    [InlineData("**/*.py", "pyproject.toml", false)]
    [InlineData("src/**", "src/click/testing.py", true)]
    [InlineData("src/**", "Makefile", false)]
    public void TwoEntriesReadFromTheRoot_OverlapWhereSomePathATreeCanHoldMatchesBoth(string left, string right, bool overlap)
    {
        Func<string, bool> directories = LiveTree.Meeting;

        Assert.Equal(overlap, GlobPattern.FromRoot(left, directories).Overlaps(GlobPattern.FromRoot(right, directories)));
        Assert.Equal(overlap, GlobPattern.FromRoot(right, directories).Overlaps(GlobPattern.FromRoot(left, directories)));
    }

    /// <summary>
    /// Overlap read from the root is what matching says it is: wherever a path matches two entries both, the two overlap -
    /// checked over every pair of a set of entries, against the tree they are read from, and a set of paths.
    /// </summary>
    [Fact]
    public void TwoEntriesReadFromTheRootThatMatchOnePath_Overlap()
    {
        Func<string, bool> directories = LiveTree.Meeting;
        string[] entries =
        [
            "calc.c", "Makefile", "src", "src/", "src/click", "src/click/testing.py", "src/*", "src/**", "**/*.py", "*.c",
            "src/new", "src/new/", "src/new/a.py", "**", "*/click/**", "pyproject.toml", "**/testing.py",
        ];
        string[] paths =
        [
            "calc.c", "Makefile", "src", "src/click", "src/click/testing.py", "src/click/types.py", "src/new", "src/new/a.py",
            "pyproject.toml", "lib/calc.c", "deep/src/click/testing.py",
        ];

        foreach (var left in entries)
        {
            foreach (var right in entries)
            {
                var (mine, theirs) = (GlobPattern.FromRoot(left, directories), GlobPattern.FromRoot(right, directories));

                if (paths.FirstOrDefault(path => mine.Matches(path) && theirs.Matches(path)) is { } both)
                {
                    Assert.True(mine.Overlaps(theirs), $"'{left}' and '{right}' both match '{both}'");
                }
            }
        }
    }

    /// <summary>
    /// Which lists of patterns meet, and at which pair, is found by the tree of their leading names
    /// (<see cref="GlobMeetings"/>) as a look through every pair of every two lists would find it: the first pattern of the
    /// first list that meets one of the second, and the first of those - over entries read from the root of a tree that
    /// holds some of their paths as directories and of one read as holding none, written out and holding wildcards, with a
    /// last <c>**</c>, a directory's separator, and patterns that are not anchored, in either case rule. Two that each name a
    /// path written out are told by the tree alone, never by matching (<see cref="GlobPattern.NamesAPath"/>). Red where two
    /// patterns on one way down the tree are never weighed, where a pattern holding a wildcard is told by the tree alone, or
    /// where the first pair found is not the first in the order written. Where one list alone is weighed against the others
    /// (<c>against</c>) - the first, and one in the middle - only its pairs are answered, each as that look finds it: red where
    /// two lists apart from it are weighed.
    /// </summary>
    [Fact]
    public void ListsOfPatterns_MeetAtTheFirstPairALookThroughEveryPairWouldFind()
    {
        string[] entries =
        [
            "src", "src/", "src/**", "src/click", "src/click/", "src/click/**", "src/click/testing.py", "src/click/testing.py/",
            "src/new", "src/new/", "src/new/a.py", "src/new/a.py/**", "Src/Click/Testing.py", "calc.c", "calc.c/**", "lib/calc.c",
            "src/*", "src/*/testing.py", "**/*.py", "*.c", "src/**/a.py", "lib", "lib/**",
        ];

        foreach (var (directories, comparison) in new (Func<string, bool> Directories, StringComparison Comparison)[]
        {
            (TreeDirectories.Of("live", ["src", "src/click", "lib"]).Meeting, StringComparison.Ordinal),
            (NoDirectories, StringComparison.Ordinal),
            (TreeDirectories.Of("live", ["src", "src/click", "lib"]).Meeting, StringComparison.OrdinalIgnoreCase),
        })
        {
            var read = entries.Select(entry => GlobPattern.FromRoot(entry, directories)).Concat([GlobPattern.Parse("*.py"), GlobPattern.Parse("click/")]).ToArray();

            // Lists of one and of two patterns each, every pattern in one, every two in another, so each pair is weighed alone and among others.
            IReadOnlyList<GlobPattern>[] lists =
            [
                .. read.Select(pattern => (IReadOnlyList<GlobPattern>)[pattern]),
                .. read.Select((pattern, at) => (IReadOnlyList<GlobPattern>)[pattern, read[(at + 7) % read.Length]]),
            ];
            var expected = new Dictionary<(int First, int Second), (int Mine, int Theirs)>();

            for (var first = 0; first < lists.Length; first++)
            {
                for (var second = first + 1; second < lists.Length; second++)
                {
                    var pair = lists[first].SelectMany((mine, at) => lists[second].Select((theirs, against) => (at, against, meets: mine.Overlaps(theirs, comparison))))
                        .FirstOrDefault(found => found.meets);

                    if (pair.meets)
                    {
                        expected[(first, second)] = (pair.at, pair.against);
                    }
                }
            }

            Assert.Equal(expected.OrderBy(pair => pair.Key), GlobMeetings.FirstOf(lists, comparison).OrderBy(pair => pair.Key));

            foreach (var one in new[] { 0, read.Length })
            {
                Assert.Equal(
                    expected.Where(pair => pair.Key.First == one || pair.Key.Second == one).OrderBy(pair => pair.Key),
                    GlobMeetings.FirstOf(lists, comparison, against: one).OrderBy(pair => pair.Key));
            }
        }
    }

    /// <summary>
    /// Lists of paths written out are weighed in work linear in how many there are: each name of each path one step into the
    /// tree of names, each two lists on one way down the tree settled in a step where they stand - never a look through every
    /// pair, nor matching one spelling against another. Red where every two lists are weighed by matching (a look through
    /// every pair).
    /// </summary>
    [Fact]
    public void ListsOfPathsWrittenOut_AreWeighedInWorkLinearInHowManyThereAre()
        => LinearWork.Holds(
            size =>
            {
                IReadOnlyList<GlobPattern>[] lists =
                [
                    .. Enumerable.Range(0, size).Select(at => (IReadOnlyList<GlobPattern>)
                    [
                        GlobPattern.FromRoot($"src/item{at}/**", NoDirectories),
                        GlobPattern.FromRoot($"tests/item{at}/OneTests.cs", NoDirectories),
                    ]),
                ];

                return () => Assert.Empty(GlobMeetings.FirstOf(lists, StringComparison.Ordinal));
            },
            20,
            "the lists of paths weighed");

    /// <summary>
    /// Paths written out are weighed in work linear in how deep they are, at 20, 200 and 2,000 names: the names of each are
    /// asked of it once (<see cref="GlobPattern.Literal"/>, a step each) and walked a step a name into the tree of names, and
    /// whether each names a path written out (<see cref="GlobPattern.NamesAPath"/>) is told by what was read as it was read.
    /// The two files beneath one directory meet the directory and not each other. Red where a path's names are asked of it
    /// again for each name read: work that grows as the square of its depth.
    /// </summary>
    [Fact]
    public void PathsWrittenOut_AreWeighedInWorkLinearInHowDeepTheyAre()
    {
        foreach (var depth in new[] { 20, 200, 2_000 })
        {
            _ = LinearWork.Holds(
                size =>
                {
                    var way = string.Join('/', Enumerable.Range(0, size).Select(at => $"d{at}"));
                    IReadOnlyList<GlobPattern>[] lists =
                    [
                        [GlobPattern.FromRoot($"{way}/a.cs", NoDirectories)],
                        [GlobPattern.FromRoot($"{way}/b.cs", NoDirectories)],
                        [GlobPattern.FromRoot($"{way}/**", NoDirectories)],
                    ];
                    var expected = new Dictionary<(int First, int Second), (int Mine, int Theirs)> { [(0, 2)] = (0, 0), [(1, 2)] = (0, 0) };

                    return () => Assert.Equal(expected.OrderBy(pair => pair.Key), GlobMeetings.FirstOf(lists, StringComparison.Ordinal).OrderBy(pair => pair.Key));
                },
                depth,
                "the paths weighed, by their depth");
        }
    }

    /// <summary>
    /// A path one list names again and again - in its own spelling, and in another case where names are compared without it -
    /// and a pattern holding a wildcard above it it names again and again, are weighed in work linear in how often they are
    /// named: each a few steps into the tree of names, never weighed against the list's own others standing with it or above
    /// it. Red where a pattern passes its own list's on the way down the tree: work that grows as the square of the repeats,
    /// with nothing to meet.
    /// </summary>
    [Fact]
    public void APathOneListNamesAgainAndAgain_IsWeighedInWorkLinearInHowOften()
        => LinearWork.Holds(
            size =>
            {
                IReadOnlyList<GlobPattern>[] lists =
                [
                    [.. Enumerable.Range(0, size).Select(at => GlobPattern.FromRoot((at % 3) switch { 0 => "src/a.c", 1 => "SRC/A.C", _ => "src/*.c" }, NoDirectories))],
                    [GlobPattern.FromRoot("lib/b.c", NoDirectories)],
                ];

                return () => Assert.Empty(GlobMeetings.FirstOf(lists, StringComparison.OrdinalIgnoreCase));
            },
            20,
            "the repeats weighed");

    /// <summary>
    /// A path two lists each name again and again - in their own spelling, and in another case where names are compared
    /// without it - is weighed in work linear in how often they name it, every two lists weighed and one list weighed against
    /// the other alone (<c>against</c>, as an item's owned paths are against its forbidden ones) alike: two lists naming a
    /// path written out on one way are settled by list as the walk goes up the tree, the pair a look through every pair would
    /// find - the first in the order written, though a later one stands above it, and though it stands below one written after
    /// it, and of two beneath a directory the first written. Red where a path written out is weighed against every one of the
    /// other list's on its way: work that grows as the square of the repeats, at one node; or where the pair kept is the last
    /// found going up, a node holds the last of a list's beneath it, or a pair is of a way the walk has left.
    /// </summary>
    [Fact]
    public void APathTwoListsNameAgainAndAgain_IsWeighedInWorkLinearInHowOften()
    {
        foreach (var against in new int?[] { null, 0, 1 })
        {
            IReadOnlyList<GlobPattern>[] nested =
            [
                [GlobPattern.FromRoot("lib/x.c", NoDirectories), GlobPattern.FromRoot("src", NoDirectories), GlobPattern.FromRoot("src/a", NoDirectories)],
                [GlobPattern.FromRoot("src/a/b.c", NoDirectories)],
            ];

            Assert.Equal(
                [new KeyValuePair<(int First, int Second), (int Mine, int Theirs)>((0, 1), (1, 0))],
                GlobMeetings.FirstOf(nested, StringComparison.Ordinal, against));

            // A path standing below one of its list's own that is written after it is the first of the list's there: the
            // pair it makes, found going up before the one above it, is the one kept.
            IReadOnlyList<GlobPattern>[] lower =
            [
                [GlobPattern.FromRoot("src/a", NoDirectories), GlobPattern.FromRoot("src", NoDirectories)],
                [GlobPattern.FromRoot("src/a/b.c", NoDirectories)],
            ];

            Assert.Equal(
                [new KeyValuePair<(int First, int Second), (int Mine, int Theirs)>((0, 1), (0, 0))],
                GlobMeetings.FirstOf(lower, StringComparison.Ordinal, against));

            // Of two files beneath the other list's directory, the first written is the one the pair names, whichever the
            // tree holds first.
            IReadOnlyList<GlobPattern>[] beside =
            [
                [GlobPattern.FromRoot("src/b.c", NoDirectories), GlobPattern.FromRoot("src/a.c", NoDirectories)],
                [GlobPattern.FromRoot("src", NoDirectories)],
            ];

            Assert.Equal(
                [new KeyValuePair<(int First, int Second), (int Mine, int Theirs)>((0, 1), (0, 0))],
                GlobMeetings.FirstOf(beside, StringComparison.Ordinal, against));

            // The way down to the second list's deeper path is left before the first list's path beside it is weighed.
            IReadOnlyList<GlobPattern>[] left =
            [
                [GlobPattern.FromRoot("src/b.c", NoDirectories)],
                [GlobPattern.FromRoot("src/a", NoDirectories), GlobPattern.FromRoot("src", NoDirectories)],
            ];

            Assert.Equal(
                [new KeyValuePair<(int First, int Second), (int Mine, int Theirs)>((0, 1), (0, 1))],
                GlobMeetings.FirstOf(left, StringComparison.Ordinal, against));

            _ = LinearWork.Holds(
                size =>
                {
                    IReadOnlyList<GlobPattern>[] lists =
                    [
                        [.. Enumerable.Range(0, size).Select(at => GlobPattern.FromRoot(at % 2 == 0 ? "src/a.c" : "SRC/A.C", NoDirectories))],
                        [.. Enumerable.Range(0, size).Select(at => GlobPattern.FromRoot(at % 2 == 0 ? "Src/A.c" : "src/a.c", NoDirectories))],
                    ];

                    return () => Assert.Equal(
                        [new KeyValuePair<(int First, int Second), (int Mine, int Theirs)>((0, 1), (0, 0))],
                        GlobMeetings.FirstOf(lists, StringComparison.OrdinalIgnoreCase, against));
                },
                20,
                $"the repeats of two lists weighed, against {against?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}");
        }
    }

    /// <summary>
    /// Lists that all name the same files, every two weighed, are settled in work as the files times the square of the lists
    /// and no faster, the exception to the linear rule the owner named (2026-12-21): linear in the files at each count of
    /// lists, for at each file each list is settled once with each other there. Red where a list at a node looks through what
    /// another holds there again for each two: work as the cube of the lists.
    /// </summary>
    [Fact]
    public void ListsNamingTheSameFiles_AreSettledInWorkAsTheFilesTimesTheSquareOfTheLists()
        => LinearWork.HoldsTimesSquare(
            (files, count) =>
            {
                var lists = Enumerable.Range(0, count)
                    .Select(_ => (IReadOnlyList<GlobPattern>)[.. Enumerable.Range(0, files).Select(at => GlobPattern.FromRoot($"src/f{at}.c", NoDirectories))])
                    .ToArray();
                var expected = Enumerable.Range(0, count)
                    .SelectMany(first => Enumerable.Range(first + 1, count - first - 1).Select(second => (first, second)))
                    .ToDictionary(pair => pair, _ => (Mine: 0, Theirs: 0));

                return () => Assert.Equal(expected.OrderBy(pair => pair.Key), GlobMeetings.FirstOf(lists, StringComparison.Ordinal).OrderBy(pair => pair.Key));
            },
            10,
            10,
            "the files and the lists that each name them all");

    /// <summary>
    /// Lists that each own a wildcard and a file in a directory of their own, every two weighed, are weighed in work linear in
    /// how many there are, with nothing to meet: once the walk leaves a directory its list is off the way, so no wildcard and
    /// no file further on is passed a list the walk has left. Red where a list is left on the way, among the lists with a
    /// pattern on it or among those with a wildcard: work that grows as the square of the lists.
    /// </summary>
    [Fact]
    public void ListsWithAWildcardInADirectoryOfTheirOwn_AreWeighedInWorkLinearInHowManyThereAre()
        => LinearWork.Holds(
            size =>
            {
                IReadOnlyList<GlobPattern>[] lists =
                [
                    .. Enumerable.Range(0, size).Select(at => (IReadOnlyList<GlobPattern>)
                    [
                        GlobPattern.FromRoot($"src/item{at}/*.c", NoDirectories),
                        GlobPattern.FromRoot($"src/item{at}/a.h", NoDirectories),
                    ]),
                ];

                return () => Assert.Empty(GlobMeetings.FirstOf(lists, StringComparison.Ordinal));
            },
            20,
            "the lists of a wildcard and a file weighed");

    /// <summary>
    /// A list naming files beneath a directory other lists name is weighed in work linear in the files, every two lists
    /// weighed and the files' list weighed against the others alone (<c>against</c>): the lists at the directory are settled
    /// there once with each list beneath it, so a file of the one list costs the same steps however many lists name the
    /// directory above it, and where the files' list alone is weighed against the others the work is linear in both grown
    /// together. Where every two are weighed, the lists naming the directory meet each other too - pairs that grow as the
    /// square of how many there are (<see cref="ListsNamingTheSameFiles_AreSettledInWorkAsTheFilesTimesTheSquareOfTheLists"/>) -
    /// so there the work is counted over the files alone. Red where each file is weighed against each list on its way: work
    /// as the files times the lists.
    /// </summary>
    [Fact]
    public void ListsNamingADirectoryAndFilesBeneathIt_AreWeighedInWorkLinearInBoth()
    {
        static Action Weighed(int files, int directories, int? against)
        {
            IReadOnlyList<GlobPattern>[] lists =
            [
                [.. Enumerable.Range(0, files).Select(at => GlobPattern.FromRoot($"src/f{at}.c", NoDirectories))],
                .. Enumerable.Range(0, directories).Select(_ => (IReadOnlyList<GlobPattern>)[GlobPattern.FromRoot("src/**", NoDirectories)]),
            ];
            var expected = Enumerable.Range(0, directories + 1)
                .SelectMany(first => Enumerable.Range(first + 1, directories - first).Select(second => (first, second)))
                .Where(pair => against is null || pair.first == against)
                .ToDictionary(pair => pair, _ => (Mine: 0, Theirs: 0));

            return () => Assert.Equal(expected.OrderBy(pair => pair.Key), GlobMeetings.FirstOf(lists, StringComparison.Ordinal, against).OrderBy(pair => pair.Key));
        }

        foreach (var against in new int?[] { null, 0 })
        {
            var mode = against is null ? "every two" : "against the files' list";
            var few = LinearWork.Holds(files => Weighed(files, 1, against), 20, $"the files beneath one list's directory, {mode}");
            var many = LinearWork.Holds(files => Weighed(files, 40, against), 20, $"the files beneath forty lists' directory, {mode}");

            Assert.Equal(few[1] - few[0], many[1] - many[0]);
        }

        _ = LinearWork.Holds(size => Weighed(size, size, 0), 20, "the files and the lists naming their directory, against the files' list");
    }

    /// <summary>
    /// Every read of a pattern's segments is a counted step (<see cref="DssHarness.Core.Work"/>), by whatever member reads them: its names
    /// written out (<see cref="GlobPattern.Literal"/>) a step each, and its spelling a step a segment. So a reader that scans
    /// them again for each name it reads is counted as the work it does. Red where a segment is read uncounted.
    /// </summary>
    [Fact]
    public void EachReadOfAPatternsSegments_IsACountedStep()
    {
        var pattern = GlobPattern.FromRoot("src/lib/*.c", NoDirectories);

        Assert.Equal(2, DssHarness.Core.Work.Counted(() => Assert.Equal(["src", "lib"], pattern.Literal)));
        Assert.Equal(3, DssHarness.Core.Work.Counted(() => Assert.Equal("src/lib/*.c", pattern.ToString())));
    }

    /// <summary>
    /// Where one list alone is weighed against the others (<c>against</c>), the others' patterns are never weighed against each
    /// other, though they stand at one node: each holding a wildcard beneath one directory, each weighed against the one
    /// list's path beneath it alone - work linear in how many there are - and the one that meets it found. Red where every two
    /// lists are weighed: the others' patterns matched against each other, work that grows as the square of how many there
    /// are.
    /// </summary>
    [Fact]
    public void PatternsOfListsWeighedAgainstOneAlone_AreNeverWeighedAgainstEachOther()
        => LinearWork.Holds(
            size =>
            {
                IReadOnlyList<GlobPattern>[] lists =
                [
                    [GlobPattern.FromRoot("lib/a.k0", NoDirectories)],
                    .. Enumerable.Range(0, size).Select(at => (IReadOnlyList<GlobPattern>)[GlobPattern.FromRoot($"lib/*.k{at}", NoDirectories)]),
                ];

                return () => Assert.Equal([new KeyValuePair<(int First, int Second), (int Mine, int Theirs)>((0, 1), (0, 0))], GlobMeetings.FirstOf(lists, StringComparison.Ordinal, against: 0));
            },
            20,
            "the patterns weighed against one list");

    /// <summary>
    /// Two patterns, one a hundred thousand names deep, are weighed (<see cref="GlobPattern.Overlaps"/>) on a stack of a
    /// megabyte, which a walk calling itself for each pair of places of the two would pass in a few thousand: the path written
    /// out meets a name it holds at any depth.
    /// </summary>
    [Fact]
    public async Task PatternsAHundredThousandNamesDeep_AreWeighed()
        => Assert.Equal(new ChildRunAnswer(0, "meets", ""), await ChildRun.MethodAsync(typeof(GlobPatternTests), nameof(PatternsAHundredThousandNamesDeepWeighed), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="PatternsAHundredThousandNamesDeep_AreWeighed"/>: whether the two meet.</summary>
    internal static string PatternsAHundredThousandNamesDeepWeighed() => SmallStack.Run(() =>
        GlobPattern.FromRoot(string.Join('/', Enumerable.Repeat("a", 100_000)), NoDirectories).Overlaps(GlobPattern.Parse("a"), StringComparison.Ordinal) ? "meets" : "does not meet");

    /// <summary>A tree that reads no path as a directory.</summary>
    private static bool NoDirectories(string path) => false;
    /// <summary>The directories of a tree laid out as the live runs' were: files at its root - a C program's and a Python package's - and a package beneath, src/click.</summary>

    /// <summary>A tree laid out as the live runs' were: files at its root - a C program's and a Python package's - and a package beneath.</summary>
    private static readonly TreeDirectories LiveTree = TreeDirectories.Of("live", ["src", "src/click"]);

    /// <summary>
    /// A pattern of files' own paths is matched against the whole of a path from where the paths begin, in its own case:
    /// never by a folder above a file, nor by its name alone, and by everything below a folder only where it says so. One
    /// no pattern is read from is refused.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="path">A file's path.</param>
    /// <param name="matches">Whether it is matched.</param>
    [Theory]
    [InlineData("data/*.json", "data/a.json", true)]
    [InlineData("data/*.json", "data/in/a.json", false)]
    [InlineData("data/*.json", "data/in.json/a.txt", false)]
    [InlineData("data/*.json", "Data/a.json", false)]
    [InlineData(@"data\*.json", "data/a.json", true)]
    [InlineData("data/?.json", "data/ab.json", false)]
    [InlineData("*.json", "a.json", true)]
    [InlineData("*.json", "data/a.json", false)]
    [InlineData("a.json", "data/a.json", false)]
    [InlineData("data", "data", true)]
    [InlineData("data", "data/a.json", false)]
    [InlineData("data/**", "data/in/a.json", true)]
    [InlineData("data/**", "data", false)]
    [InlineData("data/**", "other/data/a.json", false)]
    [InlineData("data/**/a.json", "data/a.json", true)]
    [InlineData("data/**/a.json", "data/in/in/a.json", true)]
    [InlineData("**/a.json", "a.json", true)]
    [InlineData("**/a.json", "a.json/b", false)]
    public void APatternOfFiles_MatchesWholePathsAlone(string pattern, string path, bool matches)
    {
        Assert.Equal(matches, GlobPattern.OfFiles(pattern).Matches(path));
        Assert.Equal(HarnessExit.ConfigInvalid, Assert.Throws<HarnessException>(() => GlobPattern.OfFiles($"../{pattern}")).ExitCode);

        // A path is met by each pattern of files that matches it, and where one names a folder the other is below: the two are one place.
        var meets = matches || path.StartsWith($"{pattern}/", StringComparison.Ordinal) || pattern.StartsWith($"{path}/", StringComparison.Ordinal);
        Assert.Equal(meets, GlobPattern.OfFiles(pattern).Overlaps(GlobPattern.OfFiles(path)));
        Assert.Equal(meets, GlobPattern.OfFiles(path).Overlaps(GlobPattern.OfFiles(pattern)));
    }

    /// <summary>
    /// The one wording of a changed meaning: a path beneath an entry that names a file is told a directory to be made is
    /// written with a trailing separator; one at a depth an entry of one name - a wildcard or a name - no longer reaches is
    /// told '**/' reaches any depth; a path the entry matches, or one it would not have reached before either, is told
    /// nothing; and a list says each sentence once, joined.
    /// </summary>
    [Fact]
    public void AnEntryWhoseMeaningTheReadingFromTheRootChanged_SaysHowToWriteWhatItMeant()
    {
        Assert.Equal(
            "'docs/generated' names a file: a directory to be made is written 'docs/generated/'",
            GlobPattern.FromRoot("docs/generated", NoDirectories).WrittenFor("docs/generated", "docs/generated/index.md"));
        Assert.Equal(
            @"'.harness-config\skills\new' names a file: a directory to be made is written '.harness-config/skills/new/'",
            GlobPattern.FromRoot(@".harness-config\skills\new", NoDirectories).WrittenFor(@".harness-config\skills\new", ".harness-config/skills/new/SKILL.md"));
        Assert.Equal("'*.md' names the root's own: '**/*.md' names any depth", GlobPattern.FromRoot("*.md", NoDirectories).WrittenFor("*.md", "docs/a.md"));
        Assert.Equal("'Makefile' names the root's own: '**/Makefile' names any depth", GlobPattern.FromRoot("Makefile", NoDirectories).WrittenFor("Makefile", "lib/Makefile"));
        Assert.Equal("'notes' names a file: a directory to be made is written 'notes/'", GlobPattern.FromRoot("notes", NoDirectories).WrittenFor("notes", "notes/a.md"));
        Assert.Equal("'notes' names the root's own: '**/notes' names any depth", GlobPattern.FromRoot("notes", NoDirectories).WrittenFor("notes", "x/notes/a.md"));
        Assert.Equal("'build/' names the root's own: '**/build/' names any depth", GlobPattern.FromRoot("build/", NoDirectories).WrittenFor("build/", "src/build/out.o"));

        Assert.Null(GlobPattern.FromRoot("*.md", NoDirectories).WrittenFor("*.md", "a.md"));
        Assert.Null(GlobPattern.FromRoot("docs/generated", LiveDocs).WrittenFor("docs/generated", "docs/generated/index.md"));
        Assert.Null(GlobPattern.FromRoot("docs/*.md", NoDirectories).WrittenFor("docs/*.md", "docs/deep/a.md"));
        Assert.Null(GlobPattern.FromRoot("src/a.py", NoDirectories).WrittenFor("src/a.py", "lib/src/a.py"));
        Assert.Null(GlobPattern.FromRoot("calc.c", NoDirectories).WrittenFor("calc.c", "main.c"));

        Assert.Equal(
            "'docs' names a file: a directory to be made is written 'docs/'; '*.md' names the root's own: '**/*.md' names any depth",
            GlobPattern.WrittenFor([(GlobPattern.FromRoot("docs", NoDirectories), "docs"), (GlobPattern.FromRoot("*.md", NoDirectories), "*.md"), (GlobPattern.FromRoot("src/**", NoDirectories), "src/**")], ["docs/a.md"]));
        Assert.Null(GlobPattern.WrittenFor([(GlobPattern.FromRoot("src/**", NoDirectories), "src/**")], ["docs/a.md"]));

        // Of many paths, each sentence once.
        Assert.Equal(
            "'docs' names a file: a directory to be made is written 'docs/'",
            GlobPattern.WrittenFor([(GlobPattern.FromRoot("docs", NoDirectories), "docs")], ["docs/a.md", "docs/b.md", "src/c.md"]));
    }

    /// <summary>A tree that holds the directory docs/generated.</summary>
    private static bool LiveDocs(string path) => path is "docs" or "docs/generated";
}
