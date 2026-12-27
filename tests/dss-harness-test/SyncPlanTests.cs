using DssHarness.Core.Configuration;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// What a sync decides before it touches a host: what to write, what to delete, what it must never
/// touch, and when it refuses to go on.
/// </summary>
public sealed class SyncPlanTests
{
    private static readonly SyncExclusions Default = new(new SyncConfig(), ".harness-config/worktrees");

    /// <summary>
    /// A file the copy already had, holding something else, is a loss; a file it never had is not.
    /// Both are writes, and telling them apart is what lets a refusal say which is which.
    /// </summary>
    [Fact]
    public void APathTheCopyAlreadyHeld_IsAnOverwrite_AndOneItNeverHadIsNot()
    {
        var source = Manifest(("kept.c", "one"), ("fresh.c", "two"));
        var destination = Manifest(("kept.c", "something else"));

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Equal(["kept.c"], plan.Overwrites);
        Assert.Contains(plan.Writes, entry => entry.Path == "fresh.c");
        Assert.Equal(2, plan.Writes.Count);

        // And the loss report names it as what it is, ahead of the deletions.
        Assert.Contains("overwrite kept.c", plan.DescribeLoss(SyncPlan.DryRunList));

        // So does the listing a refusal sends the reader to for the whole of it. Spelled the same as
        // a write there, the lossy half would arrive looking like the half that costs nothing.
        var described = plan.Describe(SyncVerb.Planned);
        Assert.Contains("would overwrite  kept.c", described);
        Assert.Contains("would write  fresh.c", described);
    }

    /// <summary>
    /// A refusal over thirty thousand overwrites names every one its message's room holds, worst first, and for the rest
    /// how many there are and that the dry run's list has them all - which it does, every one by name. Cut at twenty and
    /// a count, the refusal named twenty files of a copy about to lose thirty thousand, and said nowhere where the rest were.
    /// </summary>
    [Fact]
    public void ThirtyThousandOverwrites_AreNamedWhereTheyFit_AndAllInTheDryRunsList()
    {
        const int Files = 30_000;
        var paths = Enumerable.Range(0, Files).Select(file => $"src/kept-{file:D5}.c").ToList();
        var plan = SyncPlan.Between(
            Manifest([.. paths.Select(path => (path, "this tree's"))]),
            Manifest([.. paths.Select(path => (path, "their own edit"))]),
            Default);

        var loss = plan.DescribeLoss(SyncPlan.DryRunList);
        var named = loss.Take(loss.Count - 1).ToList();
        var rest = Files - named.Count;

        Assert.Equal(Files, plan.Overwrites.Count);
        Assert.True(named.Count > 20, $"the refusal named {named.Count} of {Files}");
        Assert.Equal([.. paths.Take(named.Count).Select(path => $"overwrite {path}")], named);
        Assert.True(named.Sum(line => line.Length + 1) <= DssHarness.Core.Pages.PageRoom.Line, "the names took more than the line's room");
        Assert.Equal($"and {rest} more (all in {SyncPlan.DryRunList})", loss[^1]);

        var describedSet = plan.Describe(SyncVerb.Planned).ToHashSet(StringComparer.Ordinal);
        Assert.Subset(
            paths.Select(path => $"would overwrite  {path}").Append("unchanged 0 file(s)").ToHashSet(StringComparer.Ordinal),
            describedSet);
    }

    [Fact]
    public void AFileWithTheSameContent_IsNeitherWrittenNorDeleted()
    {
        // An unchanged file that is rewritten gets a new modification time, and an incremental build
        // decides what is stale by ordering timestamps. This is the rule that keeps a remote
        // incremental build correct after a sync.
        var source = Manifest(("src/a.c", "aaa"), ("src/b.c", "bbb"));
        var destination = Manifest(("src/a.c", "aaa"), ("src/b.c", "xxx"));

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Equal(1, plan.Unchanged);
        Assert.Equal("src/b.c", Assert.Single(plan.Writes).Path);
        Assert.Empty(plan.Deletes);
    }

    [Fact]
    public void AFileTheSourceNoLongerHas_IsDeletedFromTheCopy()
    {
        // A copy that only ever gains files is not a copy of the tree: a deleted source file keeps
        // compiling and a renamed one exists twice, and the leg's verdict then describes a tree that
        // no longer exists.
        var plan = SyncPlan.Between(Manifest(("src/a.c", "aaa")), Manifest(("src/a.c", "aaa"), ("src/gone.c", "zzz")), Default);

        Assert.Equal("src/gone.c", Assert.Single(plan.Deletes));
        Assert.Empty(plan.Writes);
    }

    /// <summary>
    /// A deletion empties a directory only where the source keeps nothing in it, at any depth: one still
    /// holding the source's own files is not emptied however many of its files went, and a file at the
    /// root empties no directory at all.
    /// </summary>
    [Fact]
    public void ADeletion_EmptiesOnlyADirectoryTheSourceKeepsNothingIn()
    {
        var source = Manifest(("docs/kept.md", "k"), ("lib/deep/kept.c", "d"));
        var destination = Manifest(
            ("docs/kept.md", "k"),
            ("docs/gone.md", "g"),
            ("lib/gone.c", "g"),
            ("lib/deep/kept.c", "d"),
            ("retired/one.c", "1"),
            ("retired/nested/two.c", "2"),
            ("top.txt", "t"));

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Equal(5, plan.Deletes.Count);
        Assert.Equal(["retired", "retired/nested"], plan.Emptied.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What the copy holds where the source has the other kind of thing goes before the writes: a file where the source has
    /// a directory, and every file in a directory where the source has a file, with the directories they were in to clear.
    /// Nothing else of the deletions does - a file the source no longer has anywhere, one the source keeps - and no directory
    /// cleared first is among those the deletions after the writes leave emptied.
    /// </summary>
    [Fact]
    public void WhatTheCopyHoldsAsTheOtherKind_GoesBeforeTheWrites_AndNothingElse()
    {
        var source = Manifest(("lib", "now a file"), ("src/one.c/inner.c", "i"), ("src/two.c", "2"), ("top.txt", "t"));
        var destination = Manifest(
            ("lib/a.c", "a"),
            ("lib/deep/b.c", "b"),
            ("lib/deep/c.c", "c"),
            ("src/one.c", "1"),
            ("src/two.c", "2"),
            ("gone/x.c", "x"));

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Equal(["gone/x.c", "lib/a.c", "lib/deep/b.c", "lib/deep/c.c", "src/one.c"], plan.Deletes.Order(StringComparer.Ordinal));
        Assert.Equal(["lib/a.c", "lib/deep/b.c", "lib/deep/c.c", "src/one.c"], plan.Displaced.Order(StringComparer.Ordinal));
        Assert.Equal(["lib", "lib/deep"], plan.Cleared.Order(StringComparer.Ordinal));
        Assert.Equal(["gone"], plan.Emptied);
    }

    /// <summary>
    /// The paths a plan names for its copy's machine to admit are in the order its carrying acts on them: each way renamed,
    /// as the copy spells it and as the tree does, the files deleted before the writes, the directories cleared, the writes,
    /// the rest of the deletions, and the directories those empty - so the first path the machine refuses is the first the
    /// carrying would have met. Red where the deletions were named all before the writes, or a part of the plan was left
    /// out.
    /// </summary>
    [Fact]
    public void ThePathsAPlanNames_AreInTheOrderItsCarryingActsOnThem()
    {
        var source = Manifest(("lib", "now a file"), ("Docs/x.c", "x"), ("top.txt", "t"));
        var destination = Manifest(("lib/a.c", "a"), ("docs/y.c", "y"), ("gone/x.c", "x")) with { NamesIgnoreCase = true };

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Equal([new RespeltDirectory("docs", "Docs")], plan.Respelt);
        Assert.Equal(["lib/a.c"], plan.Displaced);
        Assert.Equal(["lib"], plan.Cleared);
        Assert.Equal(["Docs/y.c", "gone/x.c"], plan.DeletedAfterTheWrites.Order(StringComparer.Ordinal));
        Assert.Equal(["gone"], plan.Emptied);
        Assert.Equal(
            ["docs", "Docs", "lib/a.c", "lib", .. plan.Writes.Select(write => write.Path), .. plan.DeletedAfterTheWrites, "gone"],
            plan.Named);
        Assert.Equal(["Docs/x.c", "lib", "top.txt"], plan.Writes.Select(write => write.Path).Order(StringComparer.Ordinal));
        Assert.Equal(["Docs/y.c", "gone/x.c", "lib/a.c"], plan.Deletes.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// On a copy whose file system finds names in any case (<see cref="SyncManifest.NamesIgnoreCase"/>), a name the copy
    /// holds in another case than the source's is the place the source's file goes: a file there, or a file on the way to
    /// one, is removed before the write - which would land in it, and which its deletion after would take away, failing the
    /// sync - and a directory the source keeps a file in, in another case, is renamed to the source's spelling, what it holds
    /// read in it. On a copy that heeds case, each is a name of its own, as before. Red where the plan compared the copy's
    /// names exactly on either.
    /// </summary>
    /// <param name="ignoresCase">Whether the copy's file system finds names in any case.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANameInAnotherCase_IsOnePlaceOnACopyThatFindsNamesInAnyCase_RemovedBeforeItsWrite(bool ignoresCase)
    {
        var source = Manifest(("Readme.md", "r"), ("src/a.c", "a"), ("Docs/x.c", "x"));
        var destination = Manifest(("README.md", "r"), ("Src", "a file"), ("docs/y.c", "y")) with { NamesIgnoreCase = ignoresCase };

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Equal(["Docs/x.c", "Readme.md", "src/a.c"], plan.Writes.Select(write => write.Path).Order(StringComparer.Ordinal));
        Assert.Equal(ignoresCase ? ["Docs/y.c", "README.md", "Src"] : ["README.md", "Src", "docs/y.c"], plan.Deletes.Order(StringComparer.Ordinal));
        Assert.Equal(ignoresCase ? ["README.md", "Src"] : [], plan.Displaced.Order(StringComparer.Ordinal));
        Assert.Empty(plan.Cleared);
        Assert.Equal(ignoresCase ? [] : ["docs"], plan.Emptied);
        Assert.Equal(ignoresCase ? [new RespeltDirectory("docs", "Docs")] : [], plan.Respelt);
    }

    /// <summary>
    /// On a copy whose file system finds names in any case, each directory the copy spells otherwise than the tree, in case
    /// alone, on the way to a file of the tree - at any depth, those above it first - is renamed to the tree's spelling before
    /// anything else (<see cref="SyncPlan.Respelt"/>), and the plan reads the copy as it then is: what it holds there that the
    /// tree holds is unchanged, never written and deleted again, and what it holds there that the tree does not is deleted
    /// in the tree's spelling. A directory the copy holds in two spellings - its own file system heeding case - is renamed
    /// nowhere at or below it. On a copy that heeds case, nothing is renamed. Red where the plan left the copy's spelling: the
    /// writes landed under it, and the copy differed from the tree on every run.
    /// </summary>
    /// <param name="ignoresCase">Whether the copy's file system finds names in any case.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADirectoryTheCopySpellsOtherwiseInCaseAlone_IsRenamedToTheTreesSpelling_BeforeAnythingElse(bool ignoresCase)
    {
        var source = Manifest(("src/a.c", "a"), ("src/new.c", "n"), ("Docs/Api/x.md", "x"), ("Both/b.c", "b"));
        var destination = Manifest(("Src/a.c", "a"), ("Src/old.c", "o"), ("docs/api/x.md", "x"), ("both/b.c", "b"), ("BOTH/c.c", "c"))
            with { NamesIgnoreCase = ignoresCase };

        var plan = SyncPlan.Between(source, destination, Default);

        if (ignoresCase)
        {
            Assert.Equal([new RespeltDirectory("docs/api", "Docs/Api"), new RespeltDirectory("Src", "src")], plan.Respelt);
            Assert.Equal(["Both/b.c", "src/new.c"], plan.Writes.Select(write => write.Path));
            Assert.Equal(["BOTH/c.c", "both/b.c", "src/old.c"], plan.Deletes);
            Assert.Equal(2, plan.Unchanged);
            Assert.Equal(
                ["would rename docs/api/ to Docs/Api/", "would rename Src/ to src/", "would write  Both/b.c", "would write  src/new.c", "would delete BOTH/c.c",
                    "would delete both/b.c", "would delete src/old.c", "unchanged 2 file(s)"],
                plan.Describe(SyncVerb.Planned));
        }
        else
        {
            Assert.Empty(plan.Respelt);
            Assert.Equal(["Both/b.c", "Docs/Api/x.md", "src/a.c", "src/new.c"], plan.Writes.Select(write => write.Path));
            Assert.Equal(0, plan.Unchanged);
        }

        Assert.False(plan.IsUpToDate);
    }

    /// <summary>
    /// A tree that spells one directory two ways in case alone settles it on a copy that finds names in any case the first
    /// time any of its paths walks it, renamed or not: the copy renamed to the first spelling once, and the next plan, of
    /// the copy as the first left it, renames nothing - the same on every run - and the plan names both spellings
    /// (<see cref="SyncPlan.SpeltTwice"/>). The way's tree spelling is each directory's settled one, never the later path's.
    /// Red where a place was settled only by a rename: the second spelling renamed it back, and every run flipped it.
    /// </summary>
    [Fact]
    public void ATreeSpellingOneDirectoryTwoWays_SettlesItOnce_TheNextPlanRenamingNothing()
    {
        var source = Manifest(("Src/b.c", "b"), ("src/a.c", "a"), ("src/Sub/c.c", "c"));
        var copy = Manifest(("src/b.c", "b"), ("src/a.c", "a"), ("src/sub/c.c", "c")) with { NamesIgnoreCase = true };

        var first = SyncPlan.Between(source, copy, Default);

        Assert.Equal([new RespeltDirectory("src", "Src"), new RespeltDirectory("Src/sub", "Src/Sub")], first.Respelt);
        Assert.Equal(("Src/", "src/"), Said(first.SpeltTwice));

        var renamed = Manifest(("Src/b.c", "b"), ("Src/a.c", "a"), ("Src/Sub/c.c", "c")) with { NamesIgnoreCase = true };
        var second = SyncPlan.Between(source, renamed, Default);

        Assert.Empty(second.Respelt);
        Assert.Equal(("Src/", "src/"), Said(second.SpeltTwice));
        Assert.Null(SyncPlan.Between(source, renamed with { NamesIgnoreCase = false }, Default).SpeltTwice);
    }

    /// <summary>The two spellings as a refusal prints them.</summary>
    private static (string First, string Second)? Said(SyncPlan.LandingTwice.TwoSpellings? twice) => twice is null ? null : (twice.FirstSaid, twice.SecondSaid);

    /// <summary>
    /// A tree that spells a file's own name two ways in case alone - two files, or a file and a directory - is found as one
    /// place on a copy that finds names in any case, naming both, a directory's way ending in '/', as a directory spelt two
    /// ways is: such a copy holds them as one, one over the other, and could never read back as the tree. On a copy that
    /// heeds case nothing is found. Red where only the directories on a file's way were walked: the plan wrote both files
    /// to one place.
    /// </summary>
    /// <param name="first">The first file of the tree.</param>
    /// <param name="second">The second file of the tree.</param>
    /// <param name="expected">The two spellings the plan names, as said.</param>
    [Theory]
    [InlineData("a.txt", "A.TXT", "A.TXT|a.txt")]
    [InlineData("src/A.c", "src/a.c", "src/A.c|src/a.c")]
    [InlineData("a", "A/x.c", "A/|a")]
    public void ATreeSpellingAFilesNameTwoWays_IsFoundOnACopyThatFindsNamesInAnyCase_NamingBoth(string first, string second, string expected)
    {
        var source = Manifest((first, "1"), (second, "2"));
        var copy = Manifest() with { NamesIgnoreCase = true };

        Assert.Equal(expected, SyncPlan.Between(source, copy, Default).SpeltTwice is { } twice ? $"{twice.FirstSaid}|{twice.SecondSaid}" : null);
        Assert.Null(SyncPlan.Between(source, copy with { NamesIgnoreCase = false }, Default).SpeltTwice);
    }

    /// <summary>
    /// On a copy whose file system takes the two Unicode forms of a name for one (<see cref="SyncManifest.Taken"/>), a file the
    /// copy holds in the other form than the tree's is removed before the write that lands at its place, a directory it holds
    /// so is renamed to the tree's form with what it holds unchanged, and a tree holding both forms is found to spell one place
    /// two ways. On a copy that keeps the two apart each is a place of its own. Red where the plan compared by case alone: the
    /// removal, after the write, took away what had just been written.
    /// </summary>
    /// <param name="takes">Whether the copy's file system takes the two forms for one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANameInAnotherUnicodeForm_IsOnePlace_OnACopyThatTakesTheTwoForOne(bool takes)
    {
        const string Directory = "r\u00e9p";
        const string DirectoryThere = "re\u0301p";

        var taken = new Dictionary<string, string>(StringComparer.Ordinal) { [FormsOf.Decomposed] = FormsOf.Composed, [DirectoryThere] = Directory };
        var copy = Manifest(("docs/" + FormsOf.Decomposed, "old"), (DirectoryThere + "/a.c", "a")) with { Taken = takes ? taken : NamesTaken.None };
        var plan = SyncPlan.Between(Manifest(("docs/" + FormsOf.Composed, "new"), (Directory + "/a.c", "a")), copy, Default);
        var both = SyncPlan.Between(Manifest(("docs/" + FormsOf.Composed, "1"), ("docs/" + FormsOf.Decomposed, "2")), copy, Default);

        Assert.Equal(takes ? [new RespeltDirectory(DirectoryThere, Directory)] : [], plan.Respelt);
        Assert.Equal(takes ? ["docs/" + FormsOf.Decomposed] : [], plan.Displaced);
        Assert.Equal(takes ? 1 : 0, plan.Unchanged);
        Assert.Null(plan.SpeltTwice);
        Assert.Equal(takes ? ("docs/" + FormsOf.Decomposed, "docs/" + FormsOf.Composed) : null, Said(both.SpeltTwice));
    }

    /// <summary>
    /// Of files carried, one place is two files' or a file's and a directory's, whichever name on the way is spelt otherwise,
    /// and whichever is walked first; a directory spelt two ways on the way to different files is none, where a tree synced is
    /// found to spell it so. Red where two such directories were one place to a carry, or where a file reached through them in
    /// two spellings was read as one file.
    /// </summary>
    /// <param name="first">The first path.</param>
    /// <param name="second">The second.</param>
    /// <param name="carried">What is found of them carried, or none.</param>
    /// <param name="synced">What is found of them in a tree synced.</param>
    [Theory]
    [InlineData("Out/a.bin", "out/b.bin", null, "Out/|out/")]
    [InlineData("Out/a.bin", "out/a.bin", "Out/a.bin|out/a.bin", "Out/|out/")]
    [InlineData("out/a.bin", "out/A.bin", "out/a.bin|out/A.bin", "out/a.bin|out/A.bin")]
    [InlineData("Out/x", "out/x/y.bin", "Out/x|out/x/", "Out/|out/")]
    [InlineData("Out/x/y.bin", "out/x", "Out/x/|out/x", "Out/|out/")]
    public void OfFilesCarried_OnePlaceIsOneAFileEndsAt_NeverADirectoryInTwoSpellings(string first, string second, string? carried, string synced)
    {
        Assert.Equal(carried, Found(filesAlone: true));
        Assert.Equal(synced, Found(filesAlone: false));

        string? Found(bool filesAlone)
        {
            var places = new SyncPlan.SpeltPlaces(StringComparer.OrdinalIgnoreCase, filesAlone);

            places.Walk(first);
            places.Walk(second);

            return places.SpeltTwice is { } twice ? $"{twice.FirstSaid}|{twice.SecondSaid}" : null;
        }
    }

    /// <summary>
    /// Two names taken for one are found as one place though they are of two lengths, whichever is walked first, at the root
    /// as below it. Red where the first one's spelling was read by the second one's length: the walk ended as a defect.
    /// </summary>
    /// <param name="above">The way above the names.</param>
    /// <param name="shorterFirst">Whether the shorter of the two is walked first.</param>
    [Theory]
    [InlineData("", true)]
    [InlineData("", false)]
    [InlineData("docs/", true)]
    [InlineData("docs/", false)]
    public void TwoNamesTakenForOne_AreOnePlace_WhicheverLengthIsWalkedFirst(string above, bool shorterFirst)
    {
        var (first, second) = shorterFirst ? (FormsOf.Composed, FormsOf.Decomposed) : (FormsOf.Decomposed, FormsOf.Composed);
        var places = new SyncPlan.SpeltPlaces(NamesTaken.Comparer(StringComparer.Ordinal, new Dictionary<string, string>(StringComparer.Ordinal) { [second] = first }));

        places.Walk(above + first);
        places.Walk(above + first);

        Assert.Null(places.SpeltTwice);

        places.Walk(above + second);

        Assert.Equal((above + first, above + second), Said(places.SpeltTwice));
    }

    /// <summary>
    /// A file system is asked after the names that could be one to some file system though they differ in more than case, and
    /// no others: two Unicode forms of one name, a letter beside the two it folds to; never two that differ in case alone,
    /// which are told otherwise, nor any of a tree whose names are all apart. Red where every name was asked after, or none.
    /// </summary>
    /// <param name="paths">The paths, parted by a comma.</param>
    /// <param name="asked">The names asked after, parted by a comma.</param>
    [Theory]
    [InlineData("a/b.c,A/B.c", "")]
    [InlineData("r\u00e9p/a,R\u00c9P/b", "")]
    [InlineData("r\u00e9p/a,other/b", "")]
    [InlineData("r\u00e9p/a,x/re\u0301p", "r\u00e9p,re\u0301p")]
    [InlineData("R\u00c9P/a,re\u0301p/a,r\u00e9p/a", "R\u00c9P,re\u0301p,r\u00e9p")]
    [InlineData("stra\u00dfe,STRASSE", "stra\u00dfe,STRASSE")]
    public void TheNamesAskedAfter_AreThoseSomeFileSystemMayTakeForOne_DifferingInMoreThanCase(string paths, string asked)
        => Assert.Equal(asked, string.Join(',', NamesTaken.ToAsk(paths.Split(','))));

    /// <summary>
    /// Which names are asked after is found in work linear in the names, however many there are: as many apart from every
    /// other as the size, as many pairs of two forms, and as many of one key that differ in case alone, each name read once
    /// and compared once. Red where each name was compared with every other of its key.
    /// </summary>
    [Fact]
    public void TheNamesAskedAfter_AreFoundInWorkLinearInTheNames()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                // The folding's table is made once a process, by whoever asks first: not counted here.
                _ = NamesTaken.ToAsk(["\u00e9"]);

                string[] paths =
                [
                    .. Enumerable.Range(0, size).Select(name => $"\u00e9{name:D6}"),
                    .. Enumerable.Range(0, size).SelectMany(name => new[] { $"r\u00e9p{name:D6}/a", $"x/re\u0301p{name:D6}" }),
                    .. Enumerable.Range(0, size).Select(name => "\u00e9" + string.Concat(Enumerable.Range(0, 20).Select(bit => (name >> bit & 1) == 0 ? 'a' : 'A'))),
                ];

                return () => Assert.Equal(2 * size, NamesTaken.ToAsk(paths).Count);
            },
            "the names a file system is asked after");

    /// <summary>
    /// The places a pull walks where its files land (<see cref="SyncPlan.SpeltPlaces"/>) take work linear in the names its
    /// paths hold, however wide and however deep: as many files from two hosts as the size, each name looked up once, and a
    /// path as deep as the size from each host, spelt in case alone the other way, found as one place once - never a way
    /// made again at each name below it. Red where the way to each place was made as text at each name: work that grew with
    /// the square of the depth.
    /// </summary>
    [Fact]
    public void ThePlacesAPullWalks_TakeWorkLinearInTheNamesItsPathsHold()
    {
        LinearWork.HoldsAtAnySize(
            size =>
            {
                // Each name as long as every other: the characters of a name are counted, and no more are to come with the size.
                var files = Enumerable.Range(0, size).Select(file => $"out/{file:D6}.bin").ToList();
                var deep = string.Join('/', Enumerable.Repeat("d", size)) + "/x.bin";
                var other = deep.ToUpperInvariant();

                return () =>
                {
                    var landing = new SyncPlan.SpeltPlaces(StringComparer.OrdinalIgnoreCase);

                    for (var file = 0; file < files.Count; file++)
                    {
                        landing.Walk(files[file], from: file % 2);
                    }

                    landing.Walk(deep, from: 0);
                    landing.Walk(other, from: 1);

                    var twice = Assert.IsType<SyncPlan.LandingTwice.TwoSpellings>(landing.Twice);

                    Assert.Equal(("d", 0, "D", 1), (twice.First, twice.FirstFrom, twice.Second, twice.SecondFrom));
                };
            },
            "the walk of a pull's landing");
    }

    /// <summary>
    /// A link of the tree spelt in case alone as a file of it is, or as a directory on a file's way, is found as one place
    /// with it on a copy that finds names in any case, naming both, as two files are. Red where the tree's links were not
    /// walked: the plan wrote the file and made the link at one place.
    /// </summary>
    [Fact]
    public void ATreesLinkSpeltAsAFileOrADirectoryInCaseAlone_IsFoundOnACopyThatFindsNamesInAnyCase()
    {
        var copy = Manifest() with { NamesIgnoreCase = true };

        Assert.Equal(("a.txt", "A.TXT"), Said(SyncPlan.Between(Manifest(("a.txt", "1")) with { Links = ["A.TXT"] }, copy, Default).SpeltTwice));
        Assert.Equal(("src/", "SRC"), Said(SyncPlan.Between(Manifest(("src/a.c", "1")) with { Links = ["SRC"] }, copy, Default).SpeltTwice));
    }

    /// <summary>
    /// The links a plan writes through are the copy's as the plan reads it, found as the copy's file system finds names: on a
    /// copy that finds names in any case a write spelt otherwise than the link is through it, and is warned of and left out
    /// of the index; on one that heeds case it is another place. A file at a link's own name is never beyond it. Red where
    /// the plan compared the copy's links with its writes exactly: the write through the link went unsaid.
    /// </summary>
    /// <param name="ignoresCase">Whether the copy's file system finds names in any case.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWriteSpeltOtherwiseThanALink_IsThroughIt_WhereTheCopyFindsNamesInAnyCase(bool ignoresCase)
    {
        var source = Manifest(("out/a.txt", "a"));
        var destination = Manifest() with { Links = ["Out"], NamesIgnoreCase = ignoresCase };
        string[] through = ignoresCase ? ["Out"] : [];

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Equal(through, plan.WritesThrough());
        Assert.Equal((ignoresCase, false), (plan.IsBeyondALink("out/a.txt"), plan.IsBeyondALink("Out")));
    }

    /// <summary>
    /// A link below a directory the plan renames to the tree's spelling is said as the plan reads the copy, renamed: a write
    /// below it, spelt as the tree spells it, is through it. Red where the plan read the copy's links as the copy spelt them
    /// before the rename: the write was found beyond no link, indexed, and went unsaid.
    /// </summary>
    [Fact]
    public void ALinkBelowARenamedDirectory_IsReadRenamed_AndAWriteThroughItSaid()
    {
        var source = Manifest(("src/keep.c", "k"), ("src/out/x.c", "x"));
        var destination = Manifest(("Src/keep.c", "k")) with { Links = ["Src/out"], NamesIgnoreCase = true };

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Equal([new RespeltDirectory("Src", "src")], plan.Respelt);
        Assert.Equal(["src/out"], plan.WritesThrough());
        Assert.True(plan.IsBeyondALink("src/out/x.c"));
    }

    /// <summary>
    /// A directory of a copy that finds names in any case holding only what its reading withholds
    /// (<see cref="SyncManifest.Withholding"/>) is known by its spelling: spelt otherwise than the tree in case alone, it is
    /// renamed before the tree's file is written below it. Red where the plan knew only the directories on the way to the
    /// copy's files, links and hollow directories: the write landed under the copy's spelling, and the verification failed.
    /// </summary>
    [Fact]
    public void ADirectoryHoldingOnlyWhatIsWithheld_IsRenamedBeforeAWriteBelowIt()
    {
        var source = Manifest(("src/new.c", "n"), ("top.c", "t"));
        var destination = Manifest(("top.c", "t")) with { Withholding = ["Src"], NamesIgnoreCase = true };

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Equal([new RespeltDirectory("Src", "src")], plan.Respelt);
        Assert.Equal(["src/new.c"], plan.Writes.Select(write => write.Path));
        Assert.Empty(plan.Deletes);
    }

    /// <summary>
    /// The copy read once its directories are renamed matches the tree: the next plan renames nothing and is up to date. Red
    /// where a renamed directory was named again.
    /// </summary>
    [Fact]
    public void ACopyItsDirectoriesRenamedToTheTreesSpelling_IsUpToDate()
    {
        var source = Manifest(("src/a.c", "a"), ("Docs/Api/x.md", "x"));
        var destination = Manifest(("src/a.c", "a"), ("Docs/Api/x.md", "x")) with { NamesIgnoreCase = true };

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Empty(plan.Respelt);
        Assert.True(plan.IsUpToDate);
    }

    /// <summary>
    /// A way renamed at every depth is named once, as deep as it goes, and found in work linear in how deep a path goes:
    /// one look per name, never a path made again for each directory above another. Red where each directory was named
    /// by a way of its own.
    /// </summary>
    [Fact]
    public void ADirectoryRenamedAtEveryDepth_IsNamedByOneWay_FoundInWorkLinearInHowDeepAPathGoes()
    {
        foreach (var levels in new[] { 10, 100, 1_000 })
        {
            LinearWork.Holds(
                size =>
                {
                    var copy = string.Join('/', Enumerable.Repeat("A", size));
                    var tree = string.Join('/', Enumerable.Repeat("a", size));
                    var source = Manifest((tree + "/x.c", "x"));
                    var destination = Manifest((copy + "/x.c", "x")) with { NamesIgnoreCase = true };

                    return () =>
                    {
                        var plan = SyncPlan.Between(source, destination, Default);

                        // Renamed alone, the copy is not yet the tree.
                        Assert.Equal([new RespeltDirectory(copy, tree)], plan.Respelt);
                        Assert.Equal(1, plan.Unchanged);
                        Assert.False(plan.IsUpToDate);
                    };
                },
                levels,
                "finding the directories a copy spells otherwise");
        }
    }

    /// <summary>
    /// A directory of the copy that holds nothing at all - what a removal cut off part way left - is the sync's to remove:
    /// at or below a written file's place it is cleared before the write; where the source keeps nothing at any depth the
    /// deletions leave it emptied; where the source keeps a file below it, it stays, as one deletion protects does. Red
    /// where the plan read the copy's files alone: such a directory met the tree's file on every run, or stayed.
    /// </summary>
    [Fact]
    public void ADirectoryOfTheCopyHoldingNothing_IsClearedOrEmptied_WhereTheSourceKeepsNothingThere()
    {
        var source = Manifest(("lib", "now a file"), ("x", "a file"), ("kept/x.c", "k"), ("top.txt", "t"));
        var destination = Manifest(("top.txt", "t")) with { Hollow = [".git/refs/old", "gone/deep", "kept", "lib/a", "lib/b/c", "x"] };

        var plan = SyncPlan.Between(source, destination, Default);

        Assert.Empty(plan.Deletes);
        Assert.Empty(plan.Displaced);
        Assert.Equal(["lib/a", "lib/b/c", "x"], plan.Cleared.Order(StringComparer.Ordinal));
        Assert.Equal(["gone/deep"], plan.Emptied);
    }

    /// <summary>
    /// The writes through the copy's links are found in work linear in the writes and the links: as many links as the size,
    /// half the writes below one, in another case on a copy that finds names in any case, and half beside them, cost steps
    /// that grow evenly with them - one walk of each write's names down one trie of the links, never each write against
    /// each link. Red where every write was compared with every link: the steps grew with the square of the size.
    /// </summary>
    [Fact]
    public void TheWritesThroughTheCopysLinks_AreFoundInWorkLinearInTheWritesAndTheLinks()
        => LinearWork.Holds(
            size =>
            {
                var source = Manifest(
                [
                    .. Enumerable.Range(0, size).Select(index => ($"out{index:D6}/a.c", "a")),
                    .. Enumerable.Range(0, size).Select(index => ($"src/f{index:D6}.c", "f")),
                ]);
                var destination = Manifest() with
                {
                    Links = [.. Enumerable.Range(0, size).Select(index => $"Out{index:D6}")],
                    NamesIgnoreCase = true,
                };

                return () =>
                {
                    var plan = SyncPlan.Between(source, destination, Default);

                    Assert.Equal(size, plan.WritesThrough().Count);
                    Assert.Equal((true, false), (plan.IsBeyondALink($"out{size - 1:D6}/a.c"), plan.IsBeyondALink("src/f000000.c")));
                };
            },
            100,
            "finding the writes through the copy's links");

    /// <summary>
    /// What stands as the other kind is found in work linear in the names the plan holds: a file of the source over a
    /// directory of the copy as deep as the size, a directory of the copy holding as many files where the source has a file,
    /// and as many files of the source below a file of the copy cost steps that grow evenly with them - never a step for
    /// each directory a path's way passes, made again for each deeper one.
    /// </summary>
    [Fact]
    public void WhatStandsAsTheOtherKind_IsFoundInWorkLinearInTheNamesThePlanHolds()
        => LinearWork.Holds(
            size =>
            {
                var deep = string.Join('/', Enumerable.Repeat("a", size));
                var source = Manifest(
                [
                    (deep, "a file"),
                    ("d", "a file"),
                    .. Enumerable.Range(0, size).Select(index => ($"w/f{index:D6}", "x")),
                ]);
                var destination = Manifest(
                [
                    (deep + "/x", "under"),
                    ("w", "a file"),
                    .. Enumerable.Range(0, size).Select(index => ($"d/f{index:D6}", "x")),
                ]);

                return () => Assert.Equal(size + 2, SyncPlan.Between(source, destination, Default).Displaced.Count);
            },
            100,
            "finding what stands as the other kind");

    /// <summary>
    /// The directories the deletions leave emptied are found in work linear in how deep a path goes: a source file and a
    /// deletion beside it below as many directories as the size, two deletions as deep under a directory the source keeps
    /// nothing in, a directory holding nothing below them, and one as deep at a written file's place, cost steps that grow
    /// evenly with the depth, at ten, a hundred and a thousand levels - never a text for each directory a path passes, each
    /// as long as the path up to it. What is emptied and what is cleared are each named exactly.
    /// </summary>
    [Fact]
    public void TheDirectoriesDeletionsEmpty_AreFoundInWorkLinearInHowDeepAPathGoes()
    {
        foreach (var levels in new[] { 10, 100, 1_000 })
        {
            LinearWork.Holds(
                size =>
                {
                    var deep = string.Join('/', Enumerable.Repeat("a", size));
                    var source = Manifest((deep + "/kept.c", "k"), ("spot", "now a file"));
                    var destination = Manifest(
                        (deep + "/kept.c", "k"),
                        (deep + "/gone.c", "g"),
                        ("retired/" + deep + "/gone.c", "g"),
                        ("retired/" + deep + "/also.c", "a")) with { Hollow = ["retired/" + deep + "/empty", "spot/" + deep] };

                    return () =>
                    {
                        var plan = SyncPlan.Between(source, destination, Default);

                        // Named once, though two deletions empty it; the directory the source still keeps a file in, never;
                        // then the directory holding nothing below it. The one as deep at the written file's place is cleared
                        // before the write, and nothing else is.
                        Assert.Equal(["retired/" + deep, "retired/" + deep + "/empty"], plan.Emptied);
                        Assert.Equal(["spot/" + deep], plan.Cleared);
                        Assert.Empty(plan.Displaced);
                        Assert.Equal(3, plan.Deletes.Count);
                    };
                },
                levels,
                "finding the directories deletions empty");
        }
    }

    [Theory]
    [InlineData(".git/config")]
    [InlineData(".harness-config/config.json")]
    [InlineData("build/release/main.o")]
    [InlineData(".harness-config/worktrees/feature/src/a.c")]
    [InlineData(".orchestrators/o1/agents/a1/agent.json")]
    [InlineData(".orchestrators/o1/logs/a1.jsonl")]
    [InlineData(".m/357e24cw-1/src/a.c")]
    [InlineData(".m/357e24cw-1.claim.json")]
    [InlineData(".m/.gitkeep")]
    [InlineData(".mutations/357e24cw-1/src/a.c")]
    [InlineData(".mutations/357e24cw-1.claim.json")]
    [InlineData(".mutations/.gitkeep")]
    [InlineData(".legs/357e24c/src/a.c")]
    [InlineData(".legs/.gitkeep")]
    [InlineData(".side-tasks/2026-10-31-120000-fix-it/task.json")]
    [InlineData(".side-tasks/fix-it.owner.json")]
    [InlineData(".downloads/r1-20261225-123005/0123456789abcdef0123456789abcdef-tool.zip")]
    [InlineData(".downloads/.gitkeep")]
    public void TheNeverTransferFloor_IsAlsoANeverDeleteFloor(string path)
    {
        // A path the harness will not write is one it cannot know the source lacks. Deleting it
        // would remove the host's own state, not a file the source gave up.
        var plan = SyncPlan.Between(Manifest(), Manifest((path, "zzz")), Default);

        Assert.Empty(plan.Deletes);
        Assert.False(Default.IsWithheldFromTransfer("src/a.c"));
        Assert.True(Default.IsWithheldFromTransfer(path));
        Assert.True(Default.IsProtectedFromDeletion(path));
    }

    [Fact]
    public void AnExcludedPath_IsNotTransferred_ButIsStillDeletable()
    {
        // sync.exclude says the source chooses not to send a path, which is not the same as saying
        // the host owns it. A copy that keeps an excluded file for ever is a copy of a tree that no
        // longer exists.
        var exclusions = new SyncExclusions(
            new SyncConfig { Exclude = ["docs/generated"] },
            ".harness-config/worktrees");

        Assert.True(exclusions.IsWithheldFromTransfer("docs/generated/index.html"));
        Assert.False(exclusions.IsProtectedFromDeletion("docs/generated/index.html"));

        var plan = SyncPlan.Between(Manifest(), Manifest(("docs/generated/index.html", "zzz")), exclusions);

        Assert.Equal("docs/generated/index.html", Assert.Single(plan.Deletes));
    }

    [Fact]
    public void ASyncThatWouldEmptyTheCopy_StopsAndSaysSo()
    {
        // A mistyped repository path makes the source look empty, which is indistinguishable from a
        // source that deleted everything. Without the bound, that empties a host.
        var destination = Manifest(
            ("a.c", "1"), ("b.c", "2"), ("c.c", "3"), ("d.c", "4"),
            ("e.c", "5"), ("f.c", "6"), ("g.c", "7"), ("h.c", "8"));

        var plan = SyncPlan.Between(Manifest(("a.c", "1")), destination, Default);

        var refusal = Assert.Throws<HarnessException>(
            () => plan.RefuseWhenDeletingTooMuch(destination, SyncConfig.DefaultMaxDeleteFraction));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("would delete 7", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed", refusal.Message, StringComparison.Ordinal);

        // Which of the two mistakes this is decides what to check. For a copy this tool already
        // owns, the source is what is wrong; the takeover's remedy would send the reader to inspect
        // a tree they never doubted.
        Assert.Contains("source tree is the one", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("directory you meant to take over", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADeletionInsideTheBound_IsAllowed()
    {
        var destination = Manifest(("a.c", "1"), ("b.c", "2"), ("c.c", "3"), ("d.c", "4"));
        var plan = SyncPlan.Between(Manifest(("a.c", "1"), ("b.c", "2"), ("c.c", "3")), destination, Default);

        plan.RefuseWhenDeletingTooMuch(destination, SyncConfig.DefaultMaxDeleteFraction);

        Assert.Single(plan.Deletes);
    }

    /// <summary>
    /// What one sync's own caller keeps in the copy it is syncing - a sweep's build in its own worker - is withheld
    /// and protected by that sync alone, whatever the configuration says; everything else the copy holds is judged
    /// as always, and the configuration's own statements are untouched by the asking.
    /// </summary>
    [Fact]
    public void WhatOneSyncWithholdsForItsOwnCopy_IsProtectedFromDeletion_WhateverTheConfigurationSays()
    {
        // Measured on a consumer: a neverTransfer of its own replaced the default build entry, and on
        // a host whose leg copy held no build directory for git's ignore listing to cover, the
        // worker's own build outputs were counted as deletions and every sweep after the first was
        // refused.
        var configured = new SyncExclusions(new SyncConfig { NeverTransfer = ["**/.secrets"] }, ".harness-config/worktrees");
        var forAWorker = configured.With(["build"]);

        Assert.False(configured.IsProtectedFromDeletion("build/x86_64-gcc-debug/a.o"));
        Assert.True(forAWorker.IsProtectedFromDeletion("build/x86_64-gcc-debug/a.o"));
        Assert.True(forAWorker.IsWithheldFromTransfer("build/x86_64-gcc-debug/a.o"));
        Assert.False(forAWorker.IsProtectedFromDeletion("extra/a.c"));

        // The asking changes nothing about the policy it was asked of.
        Assert.Equal(configured.Excluded, forAWorker.Excluded);
        Assert.Equal(configured.IsProtectedFromDeletion(".git/objects/aa"), forAWorker.IsProtectedFromDeletion(".git/objects/aa"));

        var destination = Manifest(("src/a.c", "a"), ("build/x86_64-gcc-debug/a.o", "object"), ("build/x86_64-gcc-debug/b.o", "object"));
        var plan = SyncPlan.Between(Manifest(("src/a.c", "a")), destination, forAWorker);

        Assert.Empty(plan.Deletes);
    }

    /// <summary>
    /// A sweep's worker is refused over the delete bound where check-mutations was typed, which takes no
    /// --dry-run: its refusal names raising the bound and removing the workers, never a list to run with
    /// --dry-run for. The sync command's own reader is still told about --dry-run, which is the way to the list.
    /// </summary>
    [Fact]
    public void OverTheBound_ForASweepsWorker_NamesWhatCheckMutationsTakes_NeverADryRun()
    {
        var destination = Manifest(("a.c", "1"), ("b.c", "2"), ("c.c", "3"), ("d.c", "4"));
        var plan = SyncPlan.Between(Manifest(("a.c", "1")), destination, Default);

        var refusal = plan.OverTheBound(destination, SyncConfig.DefaultMaxDeleteFraction, reader: SyncBoundReader.Sweep);

        Assert.NotNull(refusal);
        Assert.Contains("would delete 3", refusal, StringComparison.Ordinal);
        Assert.Contains("sync.maxDeleteFraction allows", refusal, StringComparison.Ordinal);
        Assert.Contains("clean --legs <leg>", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("--dry-run", refusal, StringComparison.Ordinal);

        var forTheSyncCommand = plan.OverTheBound(destination, SyncConfig.DefaultMaxDeleteFraction);

        Assert.NotNull(forTheSyncCommand);
        Assert.Contains("--dry-run", forTheSyncCommand, StringComparison.Ordinal);
    }

    [Fact]
    public void AFractionOfZero_AllowsAnyDeletion()
    {
        var destination = Manifest(("a.c", "1"), ("b.c", "2"));
        var plan = SyncPlan.Between(Manifest(), destination, Default);

        plan.RefuseWhenDeletingTooMuch(destination, 0);

        Assert.Equal(2, plan.Deletes.Count);
    }

    [Fact]
    public void AFirstSyncToAnEmptyCopy_IsNeverOverTheBound()
    {
        // Nothing to delete, and nothing to measure a share against. A bound that refused here would
        // make a host impossible to set up.
        var destination = SyncManifest.Empty("/host/repo");
        var plan = SyncPlan.Between(Manifest(("a.c", "1")), destination, Default);

        plan.RefuseWhenDeletingTooMuch(destination, SyncConfig.DefaultMaxDeleteFraction);

        Assert.Single(plan.Writes);
    }

    [Fact]
    public void ADryRun_ListsEveryDeletionByName()
    {
        // What a sync removed from a host is the one thing running it again cannot recover, so a
        // deletion is never summarised away.
        var plan = SyncPlan.Between(
            Manifest(("keep.c", "1")),
            Manifest(("keep.c", "1"), ("gone-a.c", "2"), ("gone-b.c", "3")),
            Default);

        var lines = plan.Describe(SyncVerb.Planned);

        Assert.Contains("would delete gone-a.c", lines);
        Assert.Contains("would delete gone-b.c", lines);
        Assert.Contains("unchanged 1 file(s)", lines);
    }

    [Theory]
    [InlineData("build")]
    [InlineData("build/")]
    [InlineData("./build")]
    [InlineData("build\\nested")]
    public void PathsAreComparedInOneSpelling_BecauseTheTwoSidesRarelyAgree(string path)
    {
        // A Windows source and a Linux copy otherwise share no spelling, and every comparison misses:
        // the whole tree is rewritten on every run and nothing is ever deleted.
        Assert.True(Default.IsWithheldFromTransfer(path));
    }

    [Fact]
    public void APathThatMerelyStartsWithAWithheldName_IsNotWithheld()
    {
        // "buildings" is not "build". Matching by prefix rather than by path segment would withhold
        // a source directory nobody excluded.
        Assert.False(Default.IsWithheldFromTransfer("buildings/plan.md"));
        Assert.False(Default.IsWithheldFromTransfer(".gitattributes"));
    }

    /// <summary>
    /// A refusal over the delete bound names every deletion and says how to go on: the files it would delete, in order,
    /// and the share sync.maxDeleteFraction would have to allow for the sync to go on. Where the deletions outrun a line,
    /// the sync command's reader is given those that fit and sent to the dry run's list for the rest; a sweep's reader,
    /// who has no dry run, is given every one.
    /// </summary>
    [Fact]
    public void AFractionRefusal_ListsEveryDeletion()
    {
        var destination = Manifest(("a.c", "1"), ("b.c", "2"), ("c.c", "3"), ("d.c", "4"));
        var plan = SyncPlan.Between(Manifest(("a.c", "1")), destination, Default);

        Assert.Equal(
            $"This sync would delete 3 of the 4 file(s) in '/tree': b.c, c.c, d.c. That is {0.75:P0} of it, over the "
            + $"{SyncConfig.DefaultMaxDeleteFraction:P0} sync.maxDeleteFraction allows, which would have to be 0.75 or more for it to go on. "
            + "Nothing was changed. Confirm the source tree is the one you meant, then raise sync.maxDeleteFraction or run with --dry-run to see the list.",
            plan.OverTheBound(destination, SyncConfig.DefaultMaxDeleteFraction));

        var files = Enumerable.Range(0, 3000).Select(file => ($"src/file{file:D4}.c", "x")).ToArray();
        var many = Manifest(files);
        var emptied = SyncPlan.Between(Manifest(), many, Default);
        var refused = emptied.OverTheBound(many, SyncConfig.DefaultMaxDeleteFraction)!;
        var swept = emptied.OverTheBound(many, SyncConfig.DefaultMaxDeleteFraction, reader: SyncBoundReader.Sweep)!;

        Assert.StartsWith("This sync would delete 3000 of the 3000 file(s) in '/tree': src/file0000.c, src/file0001.c, ", refused, StringComparison.Ordinal);
        Assert.Matches(@"src/file\d{4}\.c and \d+ more \(all in the list --dry-run prints\)\. That is ", refused);
        Assert.All(files, file => Assert.Contains(file.Item1, swept, StringComparison.Ordinal));
        Assert.Contains("which would have to be 1 or more for it to go on", swept, StringComparison.Ordinal);
    }

    private static SyncManifest Manifest(params (string Path, string Content)[] files)
    {
        var entries = files.ToDictionary(
            file => file.Path,
            file => new SyncEntry(file.Path, file.Content.Length, Hash(file.Content)),
            StringComparer.Ordinal);

        return new SyncManifest("/tree", entries);
    }

    private static string Hash(string content)
        => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(content)));
}
