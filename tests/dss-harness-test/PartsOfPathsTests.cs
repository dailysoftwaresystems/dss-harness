using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>Which files are chosen with another, where a runner chooses them by a part of their paths.</summary>
public sealed class PartsOfPathsTests
{
    /// <summary>
    /// A file is tied to each whose path, below a directory that holds both, holds its own below it: at its end, its start
    /// or anywhere, whatever its case, and in a directory's name too. One that is no part of another is tied to none.
    /// </summary>
    [Theory]
    [InlineData("a.js|a.js.snap.js|b.js", "a.js>a.js.snap.js")]
    [InlineData("a.js|sub/a.js", "a.js>sub/a.js")]
    [InlineData("x/a.js|x/y/A.JS", "x/a.js>x/y/A.JS")]
    [InlineData("a|data/b.js", "a>data/b.js")]
    [InlineData("x/a.js|y/a.js", "")]
    [InlineData("one.js|two.js", "")]
    [InlineData("a.js", "")]
    [InlineData("A.js|a.js", "A.js>a.js")]
    public void A_file_is_tied_to_each_that_holds_it(string paths, string pairs)
        => Assert.Equal(
            pairs.Split('|', StringSplitOptions.RemoveEmptyEntries),
            PartsOfPaths.Of(paths.Split('|')).Select(pair => $"{pair.Chosen}>{pair.With}").Distinct());

    /// <summary>
    /// What is tied, one to the next, is what a look at every two files ties, whatever their paths hold - one within
    /// another within a third, one found over another's end - and each pair told is one that look finds.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void What_is_tied_is_what_a_look_at_every_two_files_ties(int seed)
    {
        var random = new Random(seed);

        for (var round = 0; round < 200; round++)
        {
            List<string> paths = [.. Enumerable.Range(0, 12).Select(_ => Path(random)).Distinct(StringComparer.Ordinal)];
            var told = PartsOfPaths.Of(paths).ToHashSet();
            var every = paths
                .SelectMany(chosen => paths.Where(with => with != chosen && Chooses(chosen, with)).Select(with => (Chosen: chosen, With: with)))
                .ToHashSet();

            Assert.Subset(every, told);
            Assert.Equal(Tied(paths, every), Tied(paths, told));
        }
    }

    /// <summary>
    /// How many pairs there are grows with how long the paths are together, and not with how many files hold one another: of
    /// a thousand that each end as every shorter one is, each is paired with the next alone, which ties them all.
    /// </summary>
    [Fact]
    public void Its_pairs_grow_with_the_paths_and_not_with_the_files_square()
    {
        List<string> paths = [.. Enumerable.Range(0, 1000).Select(before => new string('b', before) + "a")];

        Assert.Equal(paths.Zip(paths.Skip(1)), PartsOfPaths.Of(paths));
    }

    /// <summary>
    /// A file thousands of directories deep is read in steps that grow with its path's length: lowered once, and each name on
    /// its way read once, as a directory's - never its path below each directory copied and lowered again, which grows with
    /// its depth times its length.
    /// </summary>
    [Fact]
    public void A_deep_file_is_read_in_steps_linear_in_its_path()
        => LinearWork.Holds(
            size =>
            {
                var path = string.Concat(Enumerable.Repeat("d/", size)) + "a.test.js";

                return () => Assert.Empty(PartsOfPaths.Of([path]));
            },
            1000);

    /// <summary>
    /// Files that part only at the end of one deep chain of directories - two of them, or many - are read in steps that grow
    /// with their paths' length: no directory above, whose files all go on into the next, is searched. Red where every
    /// directory that holds two files is: the steps grow with the depth times the length.
    /// </summary>
    /// <param name="files">How many files stand at the chain's end.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(50)]
    public void Files_below_one_deep_chain_are_read_in_steps_linear_in_their_paths(int files)
        => LinearWork.Holds(
            size =>
            {
                var chain = string.Concat(Enumerable.Repeat("d/", size));
                List<string> paths = [.. Enumerable.Range(0, files).Select(file => $"{chain}f{file:D3}.test.js")];

                return () => Assert.Empty(PartsOfPaths.Of(paths));
            },
            1000);

    /// <summary>
    /// A chain of directories with a file at every level, the worst a tree of paths makes: each level is searched, and the files
    /// from it down read from there, so its steps are as the cube of the levels where the paths' length together is as their
    /// square - that length times its square root, the bound the owner named (2026-12-21) - and grow no faster. Every file is
    /// tied to the others.
    /// </summary>
    [Fact]
    public void A_chain_with_a_file_at_every_level_costs_its_paths_length_times_its_root_and_no_more()
    {
        static List<string> Chain(int levels) => [.. Enumerable.Range(0, levels).Select(level => string.Concat(Enumerable.Repeat("d/", level)) + "a.js")];

        LinearWork.HoldsCube(
            levels =>
            {
                var paths = Chain(levels);

                return () => Assert.NotEmpty(PartsOfPaths.Of(paths).ToList());
            },
            20);

        Assert.Single(Tied(Chain(20), PartsOfPaths.Of(Chain(20))));
    }

    /// <summary>A path of one to three names, each of one to three letters of few, so that many hold one another.</summary>
    private static string Path(Random random)
        => string.Join('/', Enumerable.Range(0, random.Next(1, 4)).Select(_ => new string([.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => "abA"[random.Next(3)])])));

    /// <summary>Whether the file at <paramref name="chosen"/> chooses the other, below any directory that holds both.</summary>
    private static bool Chooses(string chosen, string with)
        => Enumerable.Range(0, chosen.Length)
            .Where(at => at == 0 || chosen[at - 1] == '/')
            .Where(at => with.StartsWith(chosen[..at], StringComparison.Ordinal))
            .Any(at => with[at..].Contains(chosen[at..], StringComparison.OrdinalIgnoreCase));

    /// <summary>The files tied to one another by <paramref name="pairs"/>, each group's in order, and the groups by their first.</summary>
    private static IEnumerable<string> Tied(IReadOnlyList<string> paths, IEnumerable<(string Chosen, string With)> pairs)
    {
        var ties = new Ties();

        foreach (var (chosen, with) in pairs)
        {
            ties.Tie(chosen, with);
        }

        return paths.GroupBy(ties.Of, StringComparer.Ordinal)
            .Select(group => string.Join(' ', group.Order(StringComparer.Ordinal)))
            .Order(StringComparer.Ordinal);
    }
}
