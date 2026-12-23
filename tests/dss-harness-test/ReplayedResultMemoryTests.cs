using System.Globalization;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Pages;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>What replaying a call's long answer into another conversation holds of it (<see cref="HandedPlaces.Replayed"/>).</summary>
public sealed class ReplayedResultMemoryTests : IDisposable
{
    /// <summary>How many lines the copy holds: some two megabytes of them, many blocks.</summary>
    private const int Lines = 60_000;

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A copy of a call's long answer replayed into another conversation's record is laid from its file a block at a time
    /// while its first page is made, a page of it held at once - never the copy read whole into memory, as a record of many
    /// replayed answers, each as long as a command's log, would hold every one of them in turn. Counted by the largest
    /// single read of the copy: it is exactly a block - the buffer TextPages' own reader fills, a page of the answer within
    /// it - and the copy is read through. Red where the copy reaches the lay by a reader that asks it for a span other than
    /// the block (HandedPlaces.Replayed, KeptResults.InPlace) - File.ReadAllBytes's, which reads it whole at once; a reader
    /// that holds it whole asking a block at a time is not told apart by this row.
    /// </summary>
    [Fact]
    public void AReplayedAnswer_IsLaidFromItsCopy_ABlockOfItHeldAtOnce()
    {
        var step = Directory.CreateDirectory(_temp.Combine("advice")).FullName;
        var copy = Path.Combine(step, "work", "copies", "tool-results", "call-long.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);

        using (var writer = new StreamWriter(copy))
        {
            for (var at = 1; at <= Lines; at++)
            {
                writer.Write($"line {at.ToString("D7", CultureInfo.InvariantCulture)} of a long answer\n");
            }
        }

        var size = new FileInfo(copy).Length;
        var files = new CountedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var places = HandedPlaces.Of(PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], []), files, step);

        var first = places.Replayed(copy);

        Assert.NotNull(first);
        Assert.StartsWith("page 1 of ", first, StringComparison.Ordinal);
        Assert.InRange(size, 4L * TextPages.TextSource.Block, long.MaxValue);
        Assert.InRange(files.ReadFrom("call-long.txt"), size, long.MaxValue);
        Assert.Equal(TextPages.TextSource.Block, files.MostAskedOf("call-long.txt"));
    }
}
