using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>The digests of runs of a file's lines, one after another through the same buffers, are each what the lines alone give.</summary>
public sealed class LineDigestsTests
{
    /// <summary>
    /// Each run's digest is the hash of its lines joined by a line feed, whatever was digested before it - a run past a piece long, one that ends in half a
    /// surrogate pair, an empty line, the same run again -, read of the text and of the lines alike. Red where a digest leaves something of itself for the next.
    /// </summary>
    [Fact]
    public void EachDigest_IsItsLinesAlone_WhateverWasDigestedBefore()
    {
        string[] lines = ["class A", string.Empty, new string('é', 5000) + "\U0001F600", "cut \uD83D", "\uDE00 rest", "end"];
        var text = CodeText.Of(string.Join("\r\n", lines));
        (int Start, int End)[] runs = [(1, 6), (4, 4), (5, 5), (2, 2), (3, 3), (1, 6), (4, 5), (6, 6), (1, 1)];
        var expected = runs.Select(run => FileContentHash.OfText(string.Join('\n', lines[(run.Start - 1)..run.End]))).ToList();

        using var ofText = new LineDigests();
        using var ofLines = new LineDigests();

        Assert.Equal(expected, runs.Select(run => ofText.Of(text, run.Start, run.End)));
        Assert.Equal(expected, runs.Select(run => ofLines.Of(lines, run.Start, run.End)));
        Assert.Equal(expected, runs.Select(run => CodeGraphIds.Digest(text, run.Start, run.End)));
        Assert.Equal(expected, runs.Select(run => CodeGraphIds.Digest(lines, run.Start, run.End)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ofText.Of(text, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ofText.Of(text, 3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => ofText.Of(text, 1, 7));
        Assert.Equal(expected[0], ofText.Of(text, 1, 6));
    }

    /// <summary>Ten digests take less memory together than the one buffer a line is read through. Red where each makes its buffers.</summary>
    [Fact]
    public void ManyDigests_AreMadeThroughOneSetOfBuffers()
    {
        var text = CodeText.Of("class A\n  go\nend\n");
        using var digests = new LineDigests();
        _ = digests.Of(text, 1, 3);

        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var at = 0; at < 10; at++)
        {
            _ = digests.Of(text, 1, 3);
        }

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 1, (4096 * sizeof(char)) - 1);
    }

    /// <summary>
    /// However many things a file declares on one line, that line is read once to digest them all, a step for each piece of it past the first: 32 characters a name,
    /// so each size is whole pieces. Red where each reads it again.
    /// </summary>
    [Fact]
    public void HoweverManyNodesStandOnOneLine_ItIsReadOnce()
        => LinearWork.Holds(
            size =>
            {
                var text = CodeText.Of($"{{{string.Join(",", Enumerable.Range(0, size).Select(at => $"\"name{at:D7}\":{{\"held\":\"{at:D6}\"}}"))}}}");
                var extract = new JsonExtractor().Extract(new CodeFileInput("wide.json", text));
                Assert.True(extract.Nodes.Count >= size, $"{extract.Nodes.Count} nodes");

                return () => Assert.NotNull(Assert.Single(extract.WithDigests(text).Nodes.Select(node => node.Digest).Distinct()));
            },
            1_024,
            "the digests of the nodes of one line");
}
