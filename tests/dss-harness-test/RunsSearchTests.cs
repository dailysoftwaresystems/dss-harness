using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>
/// The one search for where any of many runs of items stands in a longer sequence, all of them at once: every run found where
/// it first ends, in one pass linear in the runs and the sequence however they overlap - and its readers, a file's key paths
/// and a test's names.
/// </summary>
public sealed class RunsSearchTests
{
    /// <summary>The machine's own file system.</summary>
    private static readonly IFileSystem Disk = new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create());

    /// <summary>
    /// Over seeded random runs and sequences of small alphabets - where runs overlap and repeat their own starts most - the
    /// runs found, each where it first ends, are those a comparison at each place finds, in the order they first end; at each
    /// place the longest run that ends there is the one said, and the longest shorter than the match there below its own place
    /// (<see cref="RunsSearch{T}.Shorter"/>). Red where a match carried on past a run's end, or failing into a shorter start,
    /// leaves out a run that ends inside another, or where the run said below a match's own place is not the longest there; and
    /// marks a sequence keeps are taken only of their own search (<see cref="RunsSearch{T}.NewMarks"/>), red where another
    /// search's are read as this one's places.
    /// </summary>
    [Fact]
    public void EveryRun_IsFoundWhereItFirstEnds_AndTheLongestEndingAtAPlaceIsSaid()
    {
        var random = new Random(20261221);

        foreach (var alphabet in new[] { 1, 2, 3 })
        {
            for (var round = 0; round < 300; round++)
            {
                var runs = Enumerable.Range(0, 1 + random.Next(5)).Select(_ => Letters(random, 1 + random.Next(6), alphabet)).ToList();
                var sequence = Letters(random, random.Next(40), alphabet);
                var search = new RunsSearch<char>([.. runs.Select(run => (ReadOnlyMemory<char>)run)]);
                var told = search.NewMarks();
                var ended = new List<int>();
                var firstEnds = new List<(int Run, int End)>();
                var matched = 0;

                for (var at = 0; at < sequence.Length; at++)
                {
                    matched = search.Next(matched, sequence[at]);

                    var standing = Enumerable.Range(0, runs.Count).Where(run => EndsAt(runs[run], sequence, at)).ToList();
                    var longest = standing.Count == 0 ? -1 : standing.MaxBy(run => (runs[run].Length, -run));

                    Assert.Equal(longest, search.Longest(matched));

                    // Below the match's own place: the longest run that ends there shorter than the match.
                    var within = standing.Where(run => runs[run].Length < search.Depth(matched)).ToList();

                    Assert.Equal(within.Count == 0 ? -1 : within.MaxBy(run => (runs[run].Length, -run)), search.Longest(search.Shorter(matched)));

                    ended.Clear();
                    search.Ended(matched, told, ended);
                    firstEnds.AddRange(ended.Select(run => (run, at)));
                }

                var expected = Enumerable.Range(0, runs.Count)
                    .Select(run => (Run: run, End: Enumerable.Range(0, sequence.Length).FirstOrDefault(at => EndsAt(runs[run], sequence, at), -1)))
                    .Where(run => run.End >= 0)
                    .OrderBy(run => run.End)
                    .ToList();

                Assert.Equal(expected.Select(run => (run.Run, run.End)).OrderBy(run => run.End).ThenBy(run => run.Run), firstEnds.OrderBy(run => run.End).ThenBy(run => run.Run));
            }
        }

        Assert.Throws<ArgumentException>(() => new RunsSearch<char>([ReadOnlyMemory<char>.Empty]));

        // What a sequence told is kept by marks made for its own search alone: another search's places are not this one's.
        var one = new RunsSearch<char>(["ab".AsMemory()]);
        var other = new RunsSearch<char>(["ab".AsMemory()]);

        Assert.Equal("marks", Assert.Throws<ArgumentException>(() => one.Ended(one.Next(0, 'a'), other.NewMarks(), [])).ParamName);
    }

    /// <summary>
    /// Two runs that repeat their start - one all but once, one half - sought in a sequence of that start alone take steps that
    /// grow evenly with the runs and the sequence: each item looked at once, each failed match taken up again once. Red where
    /// each run is sought in a pass of its own from each place.
    /// </summary>
    [Fact]
    public void ASearch_TakesStepsLinearInTheRunsAndTheSequence()
    {
        LinearWork.Holds(
            size =>
            {
                ReadOnlyMemory<char>[] runs = [(new string('a', size - 1) + "b").AsMemory(), (new string('a', size / 2) + "c").AsMemory()];
                var sequence = new string('a', 2 * size);

                return () =>
                {
                    var search = new RunsSearch<char>(runs);
                    var matched = 0;

                    foreach (var item in sequence)
                    {
                        matched = search.Next(matched, item);
                        Assert.Equal(-1, search.Longest(matched));
                    }
                };
            },
            100);
    }

    /// <summary>
    /// Which of a test's names a file writes is sought for every name at once in one pass of the file: as many names as the file
    /// is long, none written, take steps that grow evenly with the two. Red where each name is sought in a pass of the file of
    /// its own (a search a name, each its own pass): the steps grow with the names times the file.
    /// </summary>
    [Fact]
    public void ATestsNames_AreSoughtAllAtOnce_InStepsLinearInTheFileAndTheNames()
    {
        LinearWork.Holds(
            size =>
            {
                IReadOnlyList<string> names = [.. Enumerable.Range(0, size).Select(at => $"q{at:D6}z")];
                var text = CodeText.Of(new string('q', 4 * size));

                return () => Assert.Empty(new ClassClosureStepRunner.WrittenNames(names).InText(text));
            },
            100);
    }

    /// <summary>
    /// A check's search of the test names it seeks is made once and asked of each holder file in turn, for the names still sought,
    /// as the check asks its files (ClassClosureStepRunner.TextsAsync): as many files as names, none written, take steps that grow
    /// evenly with the two - a file's match let go place by place, the places its own match went through. Red where each file
    /// makes the names' search afresh, or lets go of every place of it: the files times the names.
    /// </summary>
    [Fact]
    public async Task AChecksNamesSearch_IsMadeOnceAndAskedOfEachFile_InStepsLinearInTheFilesAndTheNames()
    {
        using var temp = new TempDirectory();

        await LinearWork.HoldsAsync(
            size =>
            {
                var tree = temp.Combine($"tree{size}");
                IReadOnlyList<string> names = [.. Enumerable.Range(0, size).Select(at => $"q{at:D6}z")];
                List<string> holders = [.. Enumerable.Range(0, size).Select(at => $"src/file{at}.txt")];

                foreach (var holder in holders)
                {
                    temp.WriteFile(Path.Combine($"tree{size}", holder), "q1 ");
                }

                // Each file looked at and read as an agent's read of it is decided, on a ground whose one root is the tree.
                var reach = DssHarness.Core.Agents.Runtime.AgentValuePlaces.Of(Disk, new DssHarness.Core.Platform.HostPlatform(), () => PolicyGrounds.Of(tree, [tree], [tree], [], [], []));

                return async () =>
                {
                    var written = new HashSet<string>(StringComparer.Ordinal);
                    var sought = names.ToHashSet(StringComparer.Ordinal);

                    await ClassClosureStepRunner.TextsAsync(reach, tree, holders, new Dictionary<string, List<ClassClosureStepRunner.SiteSearch>>(StringComparer.Ordinal), sought, new Dictionary<(string Path, string Symbol), ClassClosureDeclares>(), written, TestContext.Current.CancellationToken);

                    Assert.Empty(written);
                    Assert.Equal(size, sought.Count);
                };
            },
            100);

        // A file is asked only for the names still sought, and what one file's match told of is let go before the next: a name
        // a file wrote unsought is found in the next that seeks it.
        var named = new ClassClosureStepRunner.WrittenNames(["Test_One", "Test_Two", ""]);

        Assert.Equal(["Test_Two"], named.InText(CodeText.Of("Test_One Test_Two"), new HashSet<string>(["Test_Two"], StringComparer.Ordinal)));
        Assert.Equal(["", "Test_One"], named.InText(CodeText.Of("Test_One Test_One"), new HashSet<string>(["", "Test_One"], StringComparer.Ordinal)));
    }

    /// <summary>
    /// The deletions one file is asked of are asked of its text together (ClassClosureStepRunner.TextsAsync): as many symbols as the
    /// file has words, none it holds, take steps that grow evenly with the two - the file's first line, which says what runs a
    /// file whose name says no language, growing with it too. Red where each symbol is asked by a pass over the
    /// text of its own, or has the first line read again for it: the symbols times the text.
    /// </summary>
    /// <param name="runs">Whether the file's first line says what runs it, its options as many as the symbols.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFilesDeletions_AreAskedOfItsTextTogether_InStepsLinearInTheTextAndThem(bool runs)
    {
        using var temp = new TempDirectory();

        await LinearWork.HoldsAsync(
            size =>
            {
                var tree = temp.Combine($"tree{size}");
                temp.WriteFile(Path.Combine($"tree{size}", "src/site"), (runs ? $"#!/bin/sh{string.Concat(Enumerable.Repeat(" -q", size))}\n" : string.Empty) + string.Concat(Enumerable.Repeat("q1 ", size)));
                var reach = DssHarness.Core.Agents.Runtime.AgentValuePlaces.Of(Disk, new DssHarness.Core.Platform.HostPlatform(), () => PolicyGrounds.Of(tree, [tree], [tree], [], [], []));

                return async () =>
                {
                    var told = new Dictionary<(string Path, string Symbol), ClassClosureDeclares>();
                    var searches = new Dictionary<string, List<ClassClosureStepRunner.SiteSearch>>(StringComparer.Ordinal)
                    {
                        ["src/site"] = [.. Enumerable.Range(0, size).Select(at => $"q{at:D6}z").Select(symbol => new ClassClosureStepRunner.SiteSearch(symbol, CodebaseGraphQueries.DeclarationSearchWithNoGraph(symbol), "why"))],
                    };

                    await ClassClosureStepRunner.TextsAsync(reach, tree, [], searches, [], told, new HashSet<string>(StringComparer.Ordinal), TestContext.Current.CancellationToken);

                    Assert.Equal(size, told.Count);
                    Assert.All(told.Values, answer => Assert.True(answer.Gone));
                };
            },
            100);
    }

    /// <summary>
    /// The names a file writes are found where each first ends - an empty name first, held by any file - each name written in
    /// it found and none other, one ending inside another among them, the longer first; a name asked twice is found twice.
    /// </summary>
    [Fact]
    public void ATestsNames_AreFoundEachWhereItFirstEnds()
    {
        var text = CodeText.Of("run Test_Abc then Abc_More and Test_Abc_More\n");

        Assert.Equal(
            ["", "Test_Abc", "Test_Abc", "Abc", "Abc_More"],
            new ClassClosureStepRunner.WrittenNames(["Test_Abc_Nope", "Test_Abc", "Abc", "", "Abc_More", "Test_Abc"]).InText(text));
    }

    /// <summary>
    /// A file's key paths are sought all at once, whole: the one that begins first held, a key path that runs on into a word
    /// passed over for the longer that ends where the word does. A key path found where it stands but runs on into a word, at
    /// every place of the text, beside a longer key path the text holds nowhere: steps that grow evenly with the text and the key
    /// paths. Red where each place a key path stands at is asked again of each length a key path has: the steps grow with the
    /// places times the longest key path.
    /// </summary>
    [Fact]
    public void AFilesKeyPaths_AreSoughtAllAtOnce_InStepsLinearInTheTextAndThem()
    {
        var whole = GraphSitesSearch.Named("zzz", holder: null, typed: null, written: null, ["a__b", "a__b__c"]);

        Assert.Equal("a__b__c", whole.HeldIn("x a__b__c y"));
        Assert.Equal("a__b", whole.HeldIn("x a__b:c a__b__c"));
        Assert.Null(whole.HeldIn("xa__b__c a__bc"));

        LinearWork.Holds(
            size =>
            {
                var search = GraphSitesSearch.Named("zzz", holder: null, typed: null, written: null, ["a__b", "y__" + new string('y', (6 * size) - 3)]);
                var text = CodeText.Of(string.Concat(Enumerable.Repeat("a__bb:", 3 * size)));

                return () => Assert.Null(search.HeldIn(text));
            },
            10);
    }

    /// <summary>Whether <paramref name="run"/> stands in <paramref name="sequence"/> ending at <paramref name="at"/>.</summary>
    private static bool EndsAt(char[] run, char[] sequence, int at)
        => at + 1 >= run.Length && sequence.AsSpan(at + 1 - run.Length, run.Length).SequenceEqual(run);

    /// <summary><paramref name="count"/> letters, each one of the first <paramref name="alphabet"/>.</summary>
    private static char[] Letters(Random random, int count, int alphabet)
        => [.. Enumerable.Range(0, count).Select(_ => (char)('a' + random.Next(alphabet)))];
}
