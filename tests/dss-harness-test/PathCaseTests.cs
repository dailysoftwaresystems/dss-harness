using NSubstitute;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// How paths compare is asked of the file system, never assumed from the operating system: macOS's
/// default volume finds a file by its name in any case, and Linux's do not.
/// </summary>
public sealed class PathCaseTests
{
    /// <summary>
    /// A file system that finds a directory by its name in another case compares paths ignoring
    /// case - asked in lower case of one named all in upper case - and one that does not compares
    /// them exactly.
    /// </summary>
    [Fact]
    public void PathsCompare_AsTheFileSystemFindsADirectoryByItsNameInAnotherCase()
    {
        var folding = Substitute.For<IFileSystem>();
        folding.DirectoryExists(Arg.Any<string>()).Returns(true);

        var exact = Substitute.For<IFileSystem>();
        exact.DirectoryExists("/work/Build").Returns(true);

        var upper = Substitute.For<IFileSystem>();
        upper.DirectoryExists("/work/build").Returns(true);

        Assert.Same(StringComparer.OrdinalIgnoreCase, PathCase.In(folding, "/work/Build"));
        Assert.Same(StringComparer.OrdinalIgnoreCase, PathCase.In(upper, "/WORK/BUILD"));
        Assert.Same(StringComparer.Ordinal, PathCase.In(exact, "/work/Build"));
    }

    /// <summary>
    /// Where the file system cannot say how names compare - the directory holds no name with a letter whose case can change,
    /// and its path has none - paths compare as the system finds names, where the place is and where it is to be made
    /// (<see cref="PathCase.Nearest"/>) alike: ignoring case on Windows and macOS, so two spellings that would land as one
    /// are taken for one, never silently told apart; exactly on Linux. A check that permits still compares exactly there, of
    /// a place that is there and of one not yet made alike. Red where cannot-say was read as exact on a system that finds
    /// names in any case; and where a check that permits, of a place not yet made, took the system's rule for an answer.
    /// </summary>
    [Fact]
    public void WhereTheFileSystemCannotSay_PathsCompareAsTheSystemFindsNames()
    {
        var path = OperatingSystem.IsWindows() ? @"\\1\2\3" : "/1/2/3";
        var made = Path.Combine(path, "4");
        var unsaid = Substitute.For<IFileSystem>();
        unsaid.DirectoryExists(Arg.Any<string>()).Returns(call => !call.Arg<string>().TrimEnd('/', '\\').EndsWith('4'));
        unsaid.EnumerateDirectories(Arg.Any<string>()).Returns([]);
        unsaid.EnumerateFiles(Arg.Any<string>(), false).Returns([]);
        var system = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        Assert.Equal(
            (system, system, system, StringComparison.Ordinal, StringComparison.Ordinal),
            (PathCase.In(unsaid, path), PathCase.Nearest(unsaid, made), PathCase.InListed(unsaid, path, ["1", "2"]), PathCase.Permitting(unsaid, path),
                PathCase.Permitting(unsaid, made)));
    }

    /// <summary>
    /// A check that lets something through compares a path with a place in any case only where every directory that looks
    /// up a name of the place finds a name in another case - the place's own name by the directory above it, never by the
    /// place's own rule - and the place finds the names beneath it so too: a root that folds below a directory that does
    /// not is compared exactly, and so is one that does not fold below directories that all do, or holds no name to be asked
    /// by. A place to be made is asked of the directory it is to be made in, and is compared exactly where a directory that
    /// would hold a name of it is not there to be asked, or nothing is. Its names are read from its root as the system reads
    /// every root: on Windows a share by a device's prefix and a lower-case unc is that share, whose own name no directory
    /// looks up, and a place from a root its text cannot place - a pipe's - is compared exactly, as no directory of it can be
    /// asked.
    /// </summary>
    [Fact]
    public void ACheckThatPermits_ComparesAsEachDirectoryOnTheWayLooksUpItsName_ExactlyWhereOneCannotSay()
    {
        var top = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        var w = Path.Combine(top, "w");
        var tree = Path.Combine(w, "tree");
        var folding = Volume((top, "w", true), (w, "tree", true), (tree, "x", true));
        var foldsBelowExact = Volume((top, "w", true), (w, "tree", false), (tree, "x", true));
        var exactBelowFolding = Volume((top, "w", true), (w, "tree", true), (tree, "x", false));
        var nothing = Substitute.For<IFileSystem>();

        Assert.Equal(StringComparison.OrdinalIgnoreCase, PathCase.Permitting(folding, tree));
        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(foldsBelowExact, tree));
        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(exactBelowFolding, tree));
        Assert.Equal(StringComparison.OrdinalIgnoreCase, PathCase.Permitting(exactBelowFolding, Path.Combine(w, "made")));
        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(exactBelowFolding, Path.Combine(tree, "made")));
        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(folding, Path.Combine(w, "to", "be")));
        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(nothing, tree));

        // A place not there yet takes after the nearest directory of it that is, though no name of it asks that one.
        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(exactBelowFolding, Path.Combine(tree, "1")));

        // A name with no letter to change asks nothing of the directory that holds it, which may have no name to be asked by.
        Assert.Equal(StringComparison.OrdinalIgnoreCase, PathCase.Permitting(Volume((top, "1", true), (Path.Combine(top, "1"), "w", true)), Path.Combine(top, "1", "w")));

        // A root that is there answers for the names beneath it alone: one holding no name to ask by is compared exactly,
        // though the directory above it finds it by its own path in another case.
        var emptyRoot = Volume((top, "w", true), (w, "tree", true));
        emptyRoot.DirectoryExists(tree).Returns(true);
        emptyRoot.EnumerateDirectories(tree).Returns([]);
        emptyRoot.EnumerateFiles(tree, false).Returns([]);
        emptyRoot.DirectoryExists(PathCase.OtherCase(tree)!).Returns(true);
        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(emptyRoot, tree));

        if (OperatingSystem.IsWindows())
        {
            const string Share = @"\\?\unc\machine.invalid\share";

            Assert.Equal(StringComparison.OrdinalIgnoreCase, PathCase.Permitting(Volume((Share, "Abc", true)), Path.Combine(Share, "Abc")));
            Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(Volume((@"\\.\pipe\", "Abc", true)), @"\\.\pipe\Abc"));
        }
    }

    /// <summary>
    /// A name gone since its directory was listed says nothing of how names compare: the next name listed is asked by, in
    /// any case where that one is found so and exactly where it is not, and a directory all of whose names are gone cannot
    /// say. Red where a name gone was read as one told apart by its case: a directory whose names come and go, as the
    /// system's temporary one, then compared exactly by chance, and an agent was not started.
    /// </summary>
    [Theory]
    [InlineData(true, true, StringComparison.OrdinalIgnoreCase)]
    [InlineData(true, false, StringComparison.Ordinal)]
    [InlineData(false, true, StringComparison.Ordinal)]
    public void ANameGoneSinceItsDirectoryWasListed_IsNotAskedBy(bool anotherIsThere, bool folds, StringComparison compared)
    {
        var top = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        var files = Volume((top, "w", folds));
        files.EnumerateDirectories(top).Returns([Path.Combine(top, "gone"), .. anotherIsThere ? [Path.Combine(top, "w")] : Array.Empty<string>()]);

        Assert.Equal(compared, PathCase.Permitting(files, top));

        if (anotherIsThere)
        {
            Assert.Equal(folds, PathCase.In(files, top).Equals("a", "A"));
        }
    }

    /// <summary>
    /// A name found in its other case and gone while its directory was listed anew says nothing either: the next is asked by. Red
    /// where the look after that listing read a name gone as one told apart: in a temporary directory other work makes and deletes
    /// entries in, a launch's settings then held a deny rule over a root it writes, now and then.
    /// </summary>
    [Theory]
    [InlineData(true, StringComparison.OrdinalIgnoreCase)]
    [InlineData(false, StringComparison.Ordinal)]
    public void ANameGoneWhileItsDirectoryIsListedAnew_IsNotAskedBy(bool folds, StringComparison compared)
    {
        var top = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        var files = Volume((top, "w", folds));
        var listings = 0;
        files.EnumerateDirectories(top).Returns(_ =>
        {
            listings++;
            return new[] { "going", "w" }.Skip(listings == 1 ? 0 : 1).Select(name => Path.Combine(top, name));
        });
        files.KindOf(Path.Combine(top, "going")).Returns(_ => listings < 2 ? PathKind.Directory : PathKind.None);
        files.KindOf(Path.Combine(top, "GOING")).Returns(_ => listings < 2 ? PathKind.Directory : PathKind.None);

        Assert.Equal(compared, PathCase.Permitting(files, top));
    }

    /// <summary>
    /// A directory that lists a name in both its spellings tells names apart by their case, whichever it lists first, a file
    /// or a directory, and though each spelling is found - as it is where both are there, two hard links of one file among
    /// them, which no number of a file tells from one name found in any case. A check that permits then compares exactly, so
    /// no write is let through to the other place. Red where a name found in its other case is taken for folded with the rest
    /// of the listing unread.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADirectoryHoldingANameInBothItsSpellings_TellsThemApart_WhicheverIsListedFirst(bool lowerFirst)
    {
        var top = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        string[] names = lowerFirst ? ["tree", "a", "TREE"] : ["TREE", "a", "tree"];
        var files = Substitute.For<IFileSystem>();
        files.DirectoryExists(top).Returns(true);
        files.EnumerateDirectories(top).Returns([]);
        files.EnumerateFiles(top, false).Returns(names.Select(name => Path.Combine(top, name)));
        files.KindOf(Arg.Any<string>()).Returns(PathKind.File);

        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(files, top));
        Assert.False(PathCase.In(files, top).Equals("a", "A"));
        Assert.False(PathCase.InListed(files, top, names).Equals("a", "A"));

        // Both listed, the first gone since: the directory held the two apart all the same.
        files.KindOf(Path.Combine(top, names[0])).Returns(PathKind.None);
        files.KindOf(Path.Combine(top, names[2])).Returns(PathKind.None);
        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(files, top));
    }

    /// <summary>
    /// A directory that tells names apart and changes as it is read never answers that it finds them in any case: neither
    /// where a name's other spelling is taken away once it was found, before the listing that would hold it, nor where it is
    /// made after the listing passed its place. Red where the first look at the other spelling is the last, or where the
    /// listing it is held to began before it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASpellingMadeOrTakenAwayAsADirectoryIsRead_LeavesNamesComparedExactly(bool takenAway)
    {
        var top = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        var (build, other) = (Path.Combine(top, "build"), Path.Combine(top, "BUILD"));
        var otherIsThere = takenAway;
        var files = Substitute.For<IFileSystem>();
        files.DirectoryExists(top).Returns(true);
        files.EnumerateFiles(top, false).Returns([]);
        files.EnumerateDirectories(top).Returns(_ => Listed());
        files.KindOf(build).Returns(PathKind.Directory);
        files.KindOf(other).Returns(_ =>
        {
            var found = otherIsThere;
            otherIsThere = !takenAway;
            return found ? PathKind.Directory : PathKind.None;
        });

        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(files, top));

        IEnumerable<string> Listed()
        {
            yield return build;

            if (otherIsThere)
            {
                yield return other;
            }

            // Made once the first listing passed the place it would have had.
            otherIsThere |= !takenAway;
        }
    }

    /// <summary>
    /// A name listed in the other case of one gone since, though its own other case was never listed, says the directory
    /// held the two apart: the next name that is found in any case decides nothing. Red where only a name's own other case is
    /// held to the listing.
    /// </summary>
    [Fact]
    public void TheOtherCaseOfANameGoneSince_SaysTheDirectoryHeldTheTwoApart()
    {
        var top = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        var files = Substitute.For<IFileSystem>();
        files.DirectoryExists(top).Returns(true);
        files.EnumerateFiles(top, false).Returns([]);
        files.EnumerateDirectories(top).Returns(new[] { "Tree", "TREE", "a" }.Select(name => Path.Combine(top, name)));
        files.KindOf(Path.Combine(top, "a")).Returns(PathKind.Directory);
        files.KindOf(Path.Combine(top, "A")).Returns(PathKind.Directory);

        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(files, top));
    }

    /// <summary>
    /// A directory is read no further than its answer needs: one that does not find the first name it lists in another case
    /// answers by it, whatever it holds besides, and one that finds it so is read to its end for the other spelling, and says
    /// nothing where the rest cannot be read. Red where a directory of tens of thousands is listed whole to ask one name.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADirectoryIsRead_NoFurtherThanItsAnswerNeeds(bool folds)
    {
        var top = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        var files = Volume((top, "w", folds));
        var past = false;
        files.EnumerateDirectories(top).Returns(_ => Listed());

        Assert.Equal(StringComparison.Ordinal, PathCase.Permitting(files, top));
        Assert.Equal(folds, past);

        IEnumerable<string> Listed()
        {
            yield return Path.Combine(top, "w");
            past = true;
            throw new IOException("the rest could not be read");
        }
    }

    /// <summary>
    /// One decision of the places an agent may reach - its policy and its roots - asks each directory once, however many of
    /// its roots stand beneath it, and the next decision asks anew, for a directory can be made to tell names apart
    /// meanwhile. Red where each root asks the directories above it again.
    /// </summary>
    [Fact]
    public void ADecisionAsksEachDirectoryOnce_HoweverManyRootsStandBeneathIt_AndTheNextAsksAnew()
    {
        var top = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        var w = Path.Combine(top, "w");
        var asked = new List<string>();
        var files = Volume((top, "w", true), (w, "one", true));
        files.ResolveLinks(Arg.Any<string>()).Returns(call => call.Arg<string>());
        files.EnumerateDirectories(top).Returns(_ => Asked(top, w));
        files.EnumerateDirectories(w).Returns(_ => Asked(w, Path.Combine(w, "one")));
        string[] roots = [Path.Combine(w, "one"), Path.Combine(w, "two"), Path.Combine(w, "three")];
        var ground = PolicyGrounds.Of(roots[0], roots, roots, [], [], []);

        _ = DssHarness.Core.Agents.Runtime.DecidedPlaces.On(files, HostDoubles.Platform(), ground);
        // Each finds names in any case, so each is listed as far as its first name, and then whole.
        Assert.Equal([top, top, w, w], asked);

        _ = DssHarness.Core.Agents.Runtime.DecidedPlaces.On(files, HostDoubles.Platform(), ground);
        Assert.Equal([top, top, w, w, top, top, w, w], asked);

        IEnumerable<string> Asked(string directory, string holds)
        {
            asked.Add(directory);
            return [holds];
        }
    }

    /// <summary>
    /// A conversation handed no red entry asks the file system nothing of its step's roots: what decides how it reaches an
    /// entry's log is made for the first log asked about. Red where every step's start pays for it.
    /// </summary>
    [Fact]
    public void AConversationHandedNoRedEntry_AsksNothingOfItsStepsRoots()
    {
        var top = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        var tree = Path.Combine(top, "tree");
        var files = Substitute.For<IFileSystem>();

        _ = new DssHarness.Core.Orchestration.Flow.RedHands(
            files,
            HostDoubles.Platform(),
            new DssHarness.Core.Orchestration.OrchestratorLayout("r1", Path.Combine(top, "r1")),
            Path.Combine(top, "r1", "step"),
            PolicyGrounds.Of(tree, [tree], [tree], [], [], []));

        files.DidNotReceive().EnumerateDirectories(Arg.Any<string>());
        files.DidNotReceive().ResolveLinks(Arg.Any<string>());
    }

    /// <summary>
    /// A file system whose directories each hold one directory of their own, and find it by its name in another case, or
    /// not, as each says.
    /// </summary>
    internal static IFileSystem Volume(params (string Directory, string Holds, bool Folds)[] directories)
    {
        var files = Substitute.For<IFileSystem>();

        foreach (var (directory, holds, folds) in directories)
        {
            files.DirectoryExists(directory).Returns(true);
            files.EnumerateDirectories(directory).Returns([Path.Combine(directory, holds)]);
            files.EnumerateFiles(directory, false).Returns([]);
            files.KindOf(Path.Combine(directory, holds)).Returns(PathKind.Directory);

            if (PathCase.OtherCase(holds) is { } other)
            {
                files.KindOf(Path.Combine(directory, other)).Returns(folds ? PathKind.Directory : PathKind.None);
            }
        }

        return files;
    }

    /// <summary>The start of one path compares with another's as two whole ones do.</summary>
    [Fact]
    public void TheStartsOfPathsCompare_AsWholeOnesDo()
    {
        Assert.Equal(StringComparison.OrdinalIgnoreCase, PathCase.ComparisonOf(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(StringComparison.Ordinal, PathCase.ComparisonOf(StringComparer.Ordinal));
    }

    /// <summary>
    /// A check that refuses takes a path for a place, or for one below it, by their keys (<see cref="PathCase.Refusing"/>), on
    /// every system: folded in full, as a folded directory on Linux finds a name where the runtime's ignore-case comparison
    /// tells <c>ß</c> from <c>ss</c>; in another Unicode form and another case, as macOS finds one; below a root; and a
    /// sibling whose name begins with the place's, or the place's own directory, is no place at or below it.
    /// </summary>
    [Fact]
    public void ACheckThatRefuses_TakesAPathForAPlace_ByTheirKeys()
    {
        static bool Refused(string place, string path) => PathCase.RefusingAtOrBelow(PathCase.Refusing(place), PathCase.Refusing(path));

        Assert.Equal(
            (true, true, true, true, false, false),
            (Refused("/w/Straße", "/w/strasse"), Refused("/w/Café", "/W/CAFÉ/x"), Refused("/", "/x"), Refused("/w/a", "/w/A/b"), Refused("/w/a", "/w/ab"), Refused("/w/a/b", "/w/a")));
    }

    /// <summary>
    /// What of a path lies beneath a place, where a check that refuses finds it there by their keys
    /// (<see cref="PathCase.RefusingBeneath"/>), is the path's own spelling past the place's names: beneath a place spelled
    /// apart from it, and beneath a root; nothing for the place itself, a sibling whose name begins with the place's, or a
    /// name holding a fullwidth solidus - no separator - nor for one the key reads as a name holding one, <c>U+2100</c>,
    /// which keys as <c>a／c</c> and is beneath what <c>a／c</c> names.
    /// </summary>
    [Fact]
    public void ACheckThatRefuses_FindsWhatOfAPathLiesBeneathAPlace_ByTheirKeys()
    {
        var asked = new[]
        {
            ("/w/Stra\u00DFe", "/w/STRASSE/\u00C4/b"), ("/", "/x/y"), ("/w/\u2100", "/w/A\uFF0FC/d"),
            ("/w/a", "/w/A"), ("/w/a", "/w/ab"), ("/w/a", "/w/a\uFF0Fb"), ("/w/a", "/w/\u2100"),
        };

        Assert.Equal(["\u00C4/b", "x/y", "d", null, null, null, null], asked.Select(pair => PathCase.RefusingBeneath(pair.Item1, pair.Item2)));
    }

    /// <summary>
    /// A key is taken after its own names alone (<see cref="RefusingKey.After"/>): what follows a separator of it is the key
    /// of what of the path follows the same names; taken where no separator of it follows - inside a name, past its end, or
    /// before it begins - it is refused, never a name of it cut in two.
    /// </summary>
    [Fact]
    public void AKey_IsTakenAfterItsOwnNamesAlone()
    {
        var key = PathCase.Refusing("/System/Volumes/Data/Users/Stra\u00DFe");

        Assert.Equal(PathCase.Refusing("/Users/Stra\u00DFe"), key.After("/System/Volumes/Data".Length));
        Assert.Throws<ArgumentOutOfRangeException>(() => key.After("/System/Vol".Length));
        Assert.Throws<ArgumentOutOfRangeException>(() => key.After(key.Text.Length));
        Assert.Throws<ArgumentOutOfRangeException>(() => key.After(-1));
    }

    /// <summary>
    /// The directory itself is asked, by a name it holds: one made case-sensitive under folders that are not - found under
    /// its own path in another case, never under a name of its own in another case - compares exactly, as does one that
    /// holds a name in both cases; one that finds a name of its own in another case ignores case, whatever the folders
    /// above it do.
    /// </summary>
    [Fact]
    public void TheDirectoryItself_IsAskedByANameItHolds_NotTheFoldersAboveIt()
    {
        var sensitiveInside = Substitute.For<IFileSystem>();
        sensitiveInside.DirectoryExists(Arg.Any<string>()).Returns(true);
        sensitiveInside.EnumerateDirectories("/work/repo").Returns([]);
        sensitiveInside.EnumerateFiles("/work/repo", false).Returns(["/work/repo/a.txt"]);
        sensitiveInside.KindOf(Path.Combine("/work/repo", "A.TXT")).Returns(PathKind.None);
        sensitiveInside.KindOf(Path.Combine("/work/repo", "a.txt")).Returns(PathKind.File);

        var both = Substitute.For<IFileSystem>();
        both.DirectoryExists(Arg.Any<string>()).Returns(true);
        both.EnumerateDirectories("/work/repo").Returns([]);
        both.EnumerateFiles("/work/repo", false).Returns(["/work/repo/a.txt", "/work/repo/A.TXT"]);
        both.KindOf(Arg.Any<string>()).Returns(PathKind.File);

        var foldingInside = Substitute.For<IFileSystem>();
        foldingInside.DirectoryExists("/work/repo").Returns(true);
        foldingInside.EnumerateDirectories("/work/repo").Returns(["/work/repo/.git"]);
        foldingInside.EnumerateFiles("/work/repo", false).Returns([]);
        foldingInside.KindOf(Path.Combine("/work/repo", ".GIT")).Returns(PathKind.Directory);

        Assert.Same(StringComparer.Ordinal, PathCase.In(sensitiveInside, "/work/repo"));
        Assert.Same(StringComparer.Ordinal, PathCase.In(both, "/work/repo"));
        Assert.Same(StringComparer.OrdinalIgnoreCase, PathCase.In(foldingInside, "/work/repo"));
    }

    /// <summary>
    /// On this machine's own file system the answer is the one a file there gives: found by its name
    /// in another case on Windows and on macOS's default volume, and not on Linux.
    /// </summary>
    [Fact]
    public void ThisMachinesFileSystem_AnswersAsAFileOnItDoes()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("probe.txt", "probe");

        var folds = File.Exists(temp.Combine("PROBE.TXT"));

        Assert.Same(
            folds ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal,
            PathCase.In(new PhysicalFileSystem(FilePermissionsFactory.Create()), temp.Path));
    }
}
