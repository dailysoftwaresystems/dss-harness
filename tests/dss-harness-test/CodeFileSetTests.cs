using DssHarness.Core.Codebase;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The sets of files of a graph (<see cref="CodeFileSet"/>): how each is named, what makes one none, and which hold a
/// file, by its path, where a project copies it and the names projects embed it by (<see cref="CodeFileSets"/>).
/// </summary>
public sealed class CodeFileSetTests
{
    /// <summary>A set is one node for what it holds, whatever made it, and an answer says what that is.</summary>
    [Fact]
    public void ASet_IsNamedByWhatItHolds()
    {
        Assert.Equal(("files:data/*.json", "data/*.json"), Named(new CodeFileSet("data/*.json")));
        Assert.Equal(
            ("files:data/**//data/a.json//data/old/**", "data/** except data/a.json, data/old/**"),
            Named(new CodeFileSet("data/**") { Except = ["data/a.json", "data/old/**"] }));
        Assert.Equal(("files:/App.Texts.*", "embedded as App.Texts.*"), Named(new CodeFileSet("App.Texts.*") { Embedded = true }));

        Assert.Equal("**/*.json", CodeFileSet.Under(string.Empty, "**/*.json").Pattern);
        Assert.Equal("data/*", CodeFileSet.Under("data", "*").Pattern);
        Assert.Equal("**/a/b.json", CodeFileSet.Ending(string.Empty, "a/b.json").Pattern);
        Assert.Equal("src/**/a/b/*.md", CodeFileSet.Ending("src", "a/b", "*.md").Pattern);
        Assert.Equal("data/a.json", CodeFileSet.At("data/a.json").Pattern);

        // A name that holds what no glob's name does is still matched.
        Assert.Equal("d*a/a*.json", CodeFileSet.At("d***a/a**.json").Pattern);
        Assert.Equal("d*a/**", CodeFileSet.Under("d**a", "**").Pattern);
        Assert.Equal("d*a/**/a*/*", CodeFileSet.Ending("d**a", "a****", "*").Pattern);
        Assert.All([CodeFileSet.At("d***a/a**.json"), CodeFileSet.Under("d**a", "**"), CodeFileSet.Ending("d**a", "a****", "*")], set => Assert.Null(set.Problem()));

        static (string Id, string Said) Named(CodeFileSet set) => (set.Id, set.Said);
    }

    /// <summary>
    /// A set of several patterns, which begin in one directory, writes each of them and each it leaves out once in its
    /// id; a file is in it by any of its patterns, but what it leaves out, and those that may be
    /// in it are found by the names its patterns end with, else below their directory, once. A pattern that begins in
    /// another directory is no set with the first: the join makes one set for each directory an item's globs begin in.
    /// </summary>
    [Fact]
    public void ASetOfSeveralPatterns_SaysEachInItsId_AndHoldsWhatAnyOfThemMatches()
    {
        var set = new CodeFileSet("data/a*") { Also = ["data/b*", "data/**/e.txt"], Except = ["data/b2.txt", "data/old/**"] };

        Assert.Equal(("files:data/a*///data/b*///data/**/e.txt//data/b2.txt//data/old/**", "data/a*, data/b*, data/**/e.txt except data/b2.txt, data/old/**"), (set.Id, set.Said));
        Assert.Null(set.Problem());

        var index = new CodeFileSets([set]);

        Assert.Equal(
            [[set.Id], [set.Id], [set.Id], [], [], []],
            new[] { "data/a1.txt", "data/b1.txt", "data/c/d/e.txt", "data/b2.txt", "data/old/e.txt", "other/a1.txt" }.Select(path => index.Holding(path, null).ToArray()));

        var seen = new CodeFilesSeen([("data/a.json", null), ("data/b.txt", null), ("data/c.txt", null), ("other/a.json", null)]);

        // By the last names of its patterns, wherever a file so named stands - the directory is not asked until a file is held
        // or not (above); by the directory once where a last name is a glob.
        Assert.Equal(["data/a.json", "data/b.txt", "other/a.json"], seen.MayBeIn(new CodeFileSet("data/a.json") { Also = ["data/b.txt"] }).Order(StringComparer.Ordinal));
        Assert.Equal(["data/a.json", "data/b.txt", "data/c.txt"], seen.MayBeIn(new CodeFileSet("data/a.json") { Also = ["data/*.txt"] }).Order(StringComparer.Ordinal));
        Assert.Equal((true, false), (new CodeFilesLeft(["data/*.tmp", "data/x.txt"]).Holds("data/a.tmp"), new CodeFilesLeft(["data/*.tmp", "data/x.txt"]).Holds("data/a.txt")));

        Assert.Equal("its pattern 'other/b*' begins in another directory than 'data/a*' does", new CodeFileSet("data/a*") { Also = ["other/b*"] }.Problem());
        Assert.Equal("another pattern it holds is empty, or it lists none", new CodeFileSet("data/a*") { Also = [] }.Problem());
        Assert.Equal("its pattern 'App.*' is of the names files are embedded by, and it holds other patterns", new CodeFileSet("App.*") { Embedded = true, Also = ["App.b*"] }.Problem());
    }

    /// <summary>A set's folder is what its pattern begins with before anything that may be several names, and its last name is never one's.</summary>
    [Theory]
    [InlineData("data/in/*.json", "data/in")]
    [InlineData("data/in/a.json", "data/in")]
    [InlineData("data/*/a/b.json", "data")]
    [InlineData("data/**", "data")]
    [InlineData("**/data/a.json", "")]
    [InlineData("a.json", "")]
    public void ASetsFolder_IsWhatItsPatternBeginsWith(string pattern, string folder) => Assert.Equal(folder, new CodeFileSet(pattern).Directory);

    /// <summary>A set that could match nothing, or that no glob or embedded name is, is refused, with why.</summary>
    [Fact]
    public void ASetThatMatchesNothing_IsRefused()
    {
        Assert.Null(new CodeFileSet("data/**") { Except = ["data/a"] }.Problem());
        Assert.All(["App.a.json", "App.*", "*.json", "a*b"], pattern => Assert.Null(new CodeFileSet(pattern) { Embedded = true }.Problem()));

        Assert.Equal("it matches nothing: its pattern is empty", new CodeFileSet(string.Empty).Problem());
        Assert.StartsWith("its pattern 'a/../b' ", new CodeFileSet("a/../b").Problem(), StringComparison.Ordinal);
        Assert.StartsWith("its pattern 'a/../b' ", new CodeFileSet("a") { Except = ["b", "a/../b"] }.Problem(), StringComparison.Ordinal);
        Assert.Equal("a pattern it leaves out is empty, or it lists none", new CodeFileSet("a") { Except = [] }.Problem());
        Assert.Equal("a pattern it leaves out is empty, or it lists none", new CodeFileSet("a") { Except = ["a/b", string.Empty] }.Problem());
        Assert.Equal("its pattern 'a' is of the names files are embedded by, and leaves paths out", new CodeFileSet("a") { Embedded = true, Except = ["b"] }.Problem());
        Assert.All(["*", "**", "*a*", "**a"], pattern => Assert.StartsWith($"its pattern '{pattern}' is of the names files are embedded by, and is no such name", new CodeFileSet(pattern) { Embedded = true }.Problem(), StringComparison.Ordinal));
    }

    /// <summary>
    /// The sets that hold a file are those whose pattern matches its whole path and that leave it out by none, whatever
    /// shape each is of: found by its folders and its names - a run of names found inside another the path holds, and one
    /// at the end of another; of the folders a run is named below, only those the path goes through, the shallowest first,
    /// whether they are fewer than those or more - they are the ones matching each set alone gives.
    /// </summary>
    [Fact]
    public void TheSetsThatHoldAFile_AreThoseThatMatchIt()
    {
        CodeFileSet[] sets =
        [
            new("data/in/**/in/k/**"), new("**"), new("*"), new("*.json"), new("data/**"), new("data/*"), new("data/*.json"), new("data/a.json"), new("data/*/a.json"), new("data/?.json"),
            new("**/a.json"), new("**/data/a.json"), new("data/**/a.json"), new("data/in/**/a.json"), new("**/data/**"), new("**/in/*.json"), new("data/**/in/**"),
            new("data/**/*.json"), new("data/**/in/*.j*"), new("**/*"), new("data/**/a*"), new("**/in/**/a.json"), new("data/*/in/a.json"), new("*/in/*"),
            new("data/**") { Except = ["data/a.json"] }, new("**/a.json") { Except = ["**/in/**", "other/*"] }, new("data/*.json") { Except = ["data/*"] },
            new("**/src/bin/**"), new("**/bin/obj/*.dll"), new("**/a/b/*.x"), new("**/b/*.x"), new("p/**/bin/*.x"), new("q/**/bin/*.x"), new("r/**/bin/*.x"),
            new("x/**/bin/*.dll"), new("x/**/deep/*.x"), new("x/**/deep/f.x"), new("data/**/in/k/**"), new("**/n/*.x"), new("**/n/**/m/*.x") { Except = ["n/n/n/m/f.x"] },
        ];
        string[] paths =
        [
            "a.json", "b.txt", "data", "data/a.json", "data/b.json", "data/ab.json", "data/in/a.json", "data/in/in/a.json", "data/x/in/a.json", "data/x/in/y/b.json",
            "other/a.json", "other/data/a.json", "other/data/in/a.txt", "in/a.json", "in/x/a.json", "Data/a.json", "data/a.json.txt",
            "src/bin/obj/f.dll", "src/bin/f.dll", "a/b/f.x", "b/f.x", "p/bin/f.x", "p/q/bin/f.x", "p/a/deep/f.x", "x/a/deep/f.x", "n/n/n/f.x", "n/n/n/m/f.x", "n/m/f.x", "data/in/k/x.y",
        ];
        var index = new CodeFileSets(sets);

        foreach (var path in paths)
        {
            Assert.Equal(
                sets.Where(set => GlobPattern.OfFiles(set.Pattern).Matches(path) && !(set.Except ?? []).Any(except => GlobPattern.OfFiles(except).Matches(path))).Select(set => set.Id).Order(StringComparer.Ordinal),
                index.Holding(path, names: null));
        }

        Assert.Equal(["files:*", "files:**", "files:**/*", "files:*.json"], index.Holding("z.json", names: null));
        Assert.Empty(new CodeFileSets([]).Holding("a.json", names: null));
        Assert.True(new CodeFileSets([]).None);
        Assert.False(index.None);
    }

    /// <summary>
    /// A file is asked of the sets that may hold it in work linear in its names, however deep it stands and however often
    /// its path holds a run of names sets go on with: its names are read once along the folders sets begin with and once by
    /// the runs - never each run of its names, of which a path two thousand names deep has two million - each set of a run
    /// asked the first time the run stands past its folder, its last name read once along what globs end with, and a name
    /// it is embedded by read once each way. Asking allocates about one megabyte, 529 bytes a name (measured for two
    /// thousand), where the work it was wrote gigabytes; and what may leave out a file of a directory as deep allocates 77
    /// kilobytes for the directory, once - nothing the next time it is asked.
    /// </summary>
    [Fact]
    public void AFile_IsAskedInWorkLinearInItsNames_HoweverDeepItStands()
    {
        var deep = string.Join('/', Enumerable.Repeat("n", 2_000)) + "/f.x";
        var embedded = string.Join('.', Enumerable.Repeat("n", 2_000)) + ".x";
        var index = new CodeFileSets(
        [
            new("**/n/*.x"), new("**/n/**/m/*.x"), new("**/n/n/x/*.x"), new("n/n/**/n/*.x"), new("n/**/n/**"),
            new("App.*") { Embedded = true }, new("*n.x") { Embedded = true },
        ]);

        // Once before, so what a first ask makes once is not counted.
        Assert.Equal(["files:**/n/*.x"], index.Holding("n/f.x", names: null));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var holding = index.Holding(deep, new CodeFileNames([], [embedded]));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(["files:**/n/*.x", "files:/*n.x", "files:n/**/n/**", "files:n/n/**/n/*.x"], holding);
        Assert.True(allocated < 4 * 1024 * 1024, $"asking of a file 2,000 names deep allocated {allocated} bytes");

        // What may leave out a file of a directory as deep: the folders above it walked once from the root.
        var left = new CodeFilesLeft(["**/*.tmp", "n/n/**/x/*", "n/a.txt"]);

        before = GC.GetAllocatedBytesForCurrentThread();
        var below = left.Below(deep[..deep.LastIndexOf('/')]).Globs;
        allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(["**/*.tmp", "n/n/**/x/*"], below);
        Assert.True(allocated < 256 * 1024, $"what may leave out a file of a directory 2,000 names deep allocated {allocated} bytes");
    }

    /// <summary>
    /// A path asked of sets whose runs of names stand one inside the next - <c>**/a/**</c>, <c>**/a/a/**</c> and on, as many as
    /// the path has names, each a run the path holds at nearly every place - is asked in steps linear in its names and the runs
    /// together, and held by every one of them: each run told once, where it stands last before the file's own name. Red where
    /// each place tells every run that ends there, the names times the runs.
    /// </summary>
    [Fact]
    public void APathThatHoldsRunsOneInsideTheNext_IsAskedInStepsLinearInItsNamesAndTheRuns()
        => LinearWork.Holds(
            size =>
            {
                CodeFileSet[] sets = [.. Enumerable.Range(1, size).Select(count => new CodeFileSet($"**/{string.Join('/', Enumerable.Repeat("a", count))}/**"))];
                var index = new CodeFileSets(sets);
                var path = string.Join('/', Enumerable.Repeat("a", size)) + "/f.x";
                List<string> holding = [.. sets.Select(set => set.Id).Order(StringComparer.Ordinal)];

                return () => Assert.Equal(holding, index.Holding(path, names: null));
            },
            10);

    /// <summary>
    /// What may leave a file out of a directory, or of one below it, is what begins there, and each glob that begins above:
    /// not a path of another directory, nor what begins in one whose name only begins alike. It is made once for the
    /// directory, however often it is asked.
    /// </summary>
    [Theory]
    [InlineData("", "**/*.tmp a.txt src/**/bin/** src/a.txt src/app/*.cs src/app/b.txt src/app/deep/** src/apple/**")]
    [InlineData("src", "**/*.tmp src/**/bin/** src/a.txt src/app/*.cs src/app/b.txt src/app/deep/** src/apple/**")]
    [InlineData("src/app", "**/*.tmp src/**/bin/** src/app/*.cs src/app/b.txt src/app/deep/**")]
    [InlineData("src/app/deep/in", "**/*.tmp src/**/bin/** src/app/*.cs src/app/deep/**")]
    [InlineData("docs", "**/*.tmp")]
    public void WhatMayBeLeftOutOfADirectory_IsFound_AndNoOther(string directory, string below)
    {
        var left = new CodeFilesLeft(["src/apple/**", "src/app/deep/**", "src/app/b.txt", "src/app/*.cs", "src/a.txt", "src/**/bin/**", "a.txt", "**/*.tmp"]);

        Assert.Equal(below, string.Join(' ', left.Below(directory).Globs));
        Assert.Same(left.Below(directory), left.Below(directory));
    }

    /// <summary>
    /// A file is in a set by where a project copies it too, and what a set leaves out is told by where the file stands; a
    /// set of embedded names holds it by one it is embedded by - whole, by what that begins with and by what it ends with,
    /// at a dot or a separator alone - and by no path.
    /// </summary>
    [Fact]
    public void ACopiedFile_AndAnEmbeddedOne_AreInTheSetsOfTheirNames()
    {
        static CodeFileSet Embedded(string pattern) => new(pattern) { Embedded = true };

        var index = new CodeFileSets(
        [
            new("app/seen/*"), new("app/seen/**") { Except = ["shared/a.json"] }, new("app/seen/a.json") { Except = ["app/seen/*"] }, new("shared/*"),
            Embedded("App.Texts.a.json"), Embedded("App.*"), Embedded("App.Te*"), Embedded("*Texts.a.json"), Embedded("*xts.a.json"), Embedded("*json"), Embedded("texts/*"), Embedded("shared/*"),
        ]);

        Assert.Equal(
            ["files:app/seen/*", "files:app/seen/a.json//app/seen/*", "files:shared/*"],
            index.Holding("shared/a.json", new CodeFileNames(["app/seen/a.json"], [])));
        Assert.Equal(
            ["files:/*Texts.a.json", "files:/*json", "files:/App.*", "files:/App.Texts.a.json", "files:/texts/*", "files:shared/*"],
            index.Holding("shared/a.json", new CodeFileNames([], ["App.Texts.a.json", "texts/b"])));
    }

    /// <summary>
    /// The files that may be in a set are found, and no other is asked: by the last name its pattern says, else by the
    /// directory it begins with - a file at its path and wherever a project copies it - and, of embedded names, by the
    /// text they begin or end with.
    /// </summary>
    [Theory]
    [InlineData("**/a.json", false, "data/a.json,src/a.json,src/b.txt")]
    [InlineData("none/a.json", false, "data/a.json,src/a.json,src/b.txt")]
    [InlineData("data/*.json", false, "data/a.json,data/deep/c.json")]
    [InlineData("out/*", false, "src/b.txt")]
    [InlineData("*.json", false, "data/a.json,data/deep/c.json,database.json,src/a.json,src/b.txt,src/z.txt")]
    [InlineData("none/*", false, "")]
    [InlineData("**/none.json", false, "")]
    [InlineData("App.a", true, "src/a.json,src/b.txt")]
    [InlineData("App.*", true, "data/deep/c.json,src/a.json,src/b.txt")]
    [InlineData("*.json", true, "data/deep/c.json,src/z.txt")]
    [InlineData("*none", true, "")]
    public void TheFilesThatMayBeInASet_AreFound_AndNoOther(string pattern, bool embedded, string files)
    {
        var seen = new CodeFilesSeen(
        [
            ("data/a.json", null),
            ("data/deep/c.json", new CodeFileNames([], ["App.c.json"])),
            ("database.json", null),
            ("src/a.json", new CodeFileNames([], ["App.a"])),
            ("src/b.txt", new CodeFileNames(["out/a.json"], ["App.ab"])),
            ("src/z.txt", new CodeFileNames([], ["Other.json"])),
        ]);

        Assert.Equal(
            files.Split(',', StringSplitOptions.RemoveEmptyEntries),
            seen.MayBeIn(new CodeFileSet(pattern) { Embedded = embedded }).Distinct().Order(StringComparer.Ordinal));
    }
}
