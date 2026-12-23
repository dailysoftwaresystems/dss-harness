using System.Collections.Immutable;
using DssHarness.Core;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// A tree's paths held in ordinal order, and what lies beneath a path found as one range of them: what a sync by paths
/// takes, found from the paths it was given and never from the rest of the tree.
/// </summary>
public sealed class SortedPathsTests
{
    /// <summary>
    /// What lies beneath a path is the range from the path and '/' up to the path and '0': never a path whose name only
    /// begins as the path's does - one with '.', '-' or '0' after it, before the range or past it - nor the path itself.
    /// </summary>
    [Fact]
    public void WhatLiesBeneathAPath_IsTheRangeOfPathsBeginningWithItAndASlash_AndNoOther()
    {
        var paths = SortedPaths.Of(["lib", "lib-x/a.toy", "lib.toy", "lib/a.toy", "lib/deep/b.toy", "lib0", "lib0/c.toy", "lib/", "lia/d.toy"]);

        Assert.Equal(["lib/", "lib/a.toy", "lib/deep/b.toy"], SortedPaths.Beneath(paths, "lib"));
        Assert.Equal(["lib/deep/b.toy"], SortedPaths.Beneath(paths, "lib/deep"));
        Assert.Empty(SortedPaths.Beneath(paths, "lib.toy"));
        Assert.Empty(SortedPaths.Beneath(paths, "missing"));
        Assert.Throws<ArgumentException>(() => SortedPaths.Beneath(ImmutableSortedSet.Create(StringComparer.OrdinalIgnoreCase, "lib/a.toy"), "lib"));
    }

    /// <summary>
    /// A sync by paths takes each path whole: itself where git lists it or the tree keeps it, and every path beneath it
    /// either holds, in order, a path both hold once - a directory a file of its name replaced takes the file and every file
    /// the tree kept beneath it - and one that names nothing, at it or beneath it, as a file gone; a path asked beneath
    /// another asked is taken with that one, and stays alone only where nothing lies at it or beneath it.
    /// </summary>
    [Fact]
    public void WhatASyncByPathsTakes_IsEachPathAskedWhole_WithEveryPathBeneathIt()
    {
        var (asked, listed, kept) = Scene(1, unrelated: 0);

        Assert.Equal(["d0", "d0/a.toy", "d0/b.toy", "d0/new/n.toy", "d0/sub/c.toy", "d0/sub/gone", "gone0", "c/f.toy"], SortedPaths.Taken(asked, listed, kept));
        Assert.Equal(["d0/sub/gone", "d0/a.toy", "d0/b.toy", "d0/new/n.toy", "d0/sub/c.toy"], SortedPaths.Taken(["d0/sub/gone", "d0/sub", "d0/a.toy", "d0"], SortedPaths.Of(["d0/a.toy", "d0/new/n.toy"]), SortedPaths.Of(["d0/a.toy", "d0/b.toy", "d0/sub/c.toy"])));
    }

    /// <summary>
    /// What a sync by paths takes is found from the paths asked alone: its steps grow by the same count for each path asked
    /// and what lies beneath it - a path asked beneath another one costing what lies beneath once - and not one step for any
    /// other path the tree keeps, however many there are.
    /// </summary>
    [Fact]
    public void WhatASyncByPathsTakes_IsFoundInStepsLinearInThePathsAskedAndWhatLiesBeneathThem_NeverTheRestOfTheTree()
    {
        LinearWork.Holds(
            size =>
            {
                var (asked, listed, kept) = Scene(size, unrelated: 0);
                return () => SortedPaths.Taken(asked, listed, kept);
            },
            4,
            "what a sync by paths takes");

        var (fewAsked, fewListed, few) = Scene(4, unrelated: 0);
        var (manyAsked, manyListed, many) = Scene(4, unrelated: 5_000);

        Assert.Equal(few.Count + 5_000, many.Count);
        Assert.Equal(Work.Counted(() => SortedPaths.Taken(fewAsked, fewListed, few)), Work.Counted(() => SortedPaths.Taken(manyAsked, manyListed, many)));
    }

    /// <summary>
    /// A path asked beneath another is taken with it even where a path asked only extends a name between them in order -
    /// <c>src/App.Tests</c> beside <c>src/App</c>, which sorts after it and before what lies beneath it - so a chain of such
    /// names, each pair beneath the longer name of the pair before and a file kept in each, has what lies beneath it looked
    /// at once: its steps grow by the same count for each pair it gains. A path beneath the shorter name, met after the
    /// longer, finds the shorter still open and is taken with it, though nothing asked lies above both.
    /// </summary>
    [Fact]
    public void APathAskedBeneathAnother_PastANameAskedThatOnlyExtendsOneBetweenThem_IsTakenWithIt_InStepsLinearInTheChain()
    {
        LinearWork.Holds(
            size =>
            {
                var (asked, kept) = Chain(size);
                return () => SortedPaths.Taken(asked, SortedPaths.None, kept);
            },
            4,
            "what a sync by paths takes of a chain of names that extend each other");

        var (pairAsked, pairKept) = Chain(1);

        Assert.Equal(["src", "src/App", "src/App.Tests"], pairAsked);
        Assert.Equal(["src/App.Tests/f.toy", "src/App/f.toy", "src/f.toy"], SortedPaths.Taken(pairAsked, SortedPaths.None, pairKept));

        // Asked beneath the shorter name first: taken with it, in its turn, so nothing beneath it is taken before it.
        Assert.Equal(
            ["App.Tests/t.toy", "App/a.toy", "App/x/f.toy"],
            SortedPaths.Taken(["App/x", "App.Tests", "App"], SortedPaths.None, SortedPaths.Of(["App/a.toy", "App/x/f.toy", "App.Tests/t.toy"])));
    }

    /// <summary>
    /// <c>src</c> and <paramref name="size"/> pairs of directories asked beneath it - <c>App</c>, and <c>App.Tests</c>
    /// beside it, whose name only extends it - each pair beneath the <c>App.Tests</c> of the pair before, a file kept in
    /// each directory.
    /// </summary>
    private static (List<string> Asked, ImmutableSortedSet<string> Kept) Chain(int size)
    {
        var asked = new List<string> { "src" };
        var kept = new List<string> { "src/f.toy" };

        for (var (each, directory) = (0, "src"); each < size; each++, directory += "/App.Tests")
        {
            asked.AddRange([$"{directory}/App", $"{directory}/App.Tests"]);
            kept.AddRange([$"{directory}/App/f.toy", $"{directory}/App.Tests/f.toy"]);
        }

        return (asked, SortedPaths.Of(kept));
    }

    /// <summary>
    /// <paramref name="size"/> directories, each a file now that git lists in its place, with two files the tree kept
    /// beneath it, a directory git lists a new file beneath, a directory asked beneath it that holds a file the tree kept
    /// and a path asked beneath that which names nothing; a path asked beside them that names nothing; and
    /// <paramref name="unrelated"/> files the tree keeps beside them - before, between and past their ranges - that no path
    /// asked lies above.
    /// </summary>
    private static (List<string> Asked, ImmutableSortedSet<string> Listed, ImmutableSortedSet<string> Kept) Scene(int size, int unrelated)
    {
        var asked = new List<string>();
        var listed = new List<string>();
        var kept = new List<string>();

        for (var each = 0; each < size; each++)
        {
            asked.AddRange([$"d{each}", $"d{each}/sub", $"d{each}/sub/gone", $"gone{each}"]);
            listed.AddRange([$"d{each}", $"d{each}/new/n.toy"]);
            kept.AddRange([$"d{each}/a.toy", $"d{each}/b.toy", $"d{each}/sub/c.toy"]);
        }

        // Directories asked each beneath the one before, a file kept in each: what lies beneath the deepest lies beneath
        // every one of them.
        for (var (each, directory) = (0, "c"); each < size; each++, directory += "/c")
        {
            asked.Add(directory);
            kept.Add($"{directory}/f.toy");
        }

        for (var each = 0; each < unrelated; each++)
        {
            kept.Add((each % 3) switch
            {
                0 => $"a{each}/u.toy",
                1 => $"d{each % size}.{each}.toy",
                _ => $"d{each % size}0{each}/u.toy",
            });
        }

        return (asked, SortedPaths.Of(listed), SortedPaths.Of(kept));
    }
}
