using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.ExceptionServices;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Space;

/// <summary>What a listing weighs each item by, the same for every kind.</summary>
/// <param name="Now">When the listing is made.</param>
/// <param name="Unused">How long an item must not have been used to be recommended.</param>
/// <param name="Kept">Whether the person keeps the repository the item is of (<see cref="MachineRepository.Kept"/>).</param>
public sealed record SpaceRules(DateTimeOffset Now, TimeSpan Unused, bool? Kept)
{
    /// <summary>What was measured already for the listing these rules are of.</summary>
    internal FolderMeasures Measures { get; init; } = new();

    /// <summary>
    /// An item nothing holds, weighed: recommended where it is of use to nobody or can be made again, was not used for as long as was
    /// asked, all of it could be read, and the person said its repository is not kept.
    /// </summary>
    /// <param name="item">The item, whose <see cref="SpaceItem.Why"/> says why it may go.</param>
    public SpaceItem Weighed(SpaceItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var against = Kept switch
        {
            true => "you keep this repository",
            null => "you have not said yet whether you keep this repository",
            false when item.Unread is { } unread => $"not all of it could be read: {unread}",
            false when item.LastUsedUtc is null => "when it was last used is not known",
            false when Now - item.LastUsedUtc < Unused => $"used within the last {ReportText.Counted((int)Math.Ceiling(Unused.TotalDays), "day")}",
            _ => null,
        };

        return against is null ? item with { Standing = SpaceStanding.Recommended } : item with { Standing = SpaceStanding.Listed, Why = against };
    }

    /// <summary>A day as a line says it.</summary>
    /// <param name="when">The time.</param>
    public static string Day(DateTimeOffset when) => when.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>What a folder holds, and when any file of it was last written.</summary>
/// <param name="Bytes">What its files hold; <see langword="null"/> where not all could be read.</param>
/// <param name="LastWrittenUtc">When the newest was written; <see langword="null"/> where it holds none, or not all could be read.</param>
/// <param name="Unread">What kept a part of it from being read.</param>
internal sealed record FolderMeasure(long? Bytes, DateTimeOffset? LastWrittenUtc, string? Unread)
{
    /// <summary>The repositories met in it, itself among them where it is one, each by its checkout: as a walk by levels tells them (<see cref="FolderMeasures"/>).</summary>
    public IReadOnlyList<string> Repositories { get; init; } = [];

    /// <summary>
    /// Measures <paramref name="directory"/> in one walk of it, through no link. A part that cannot be read leaves the size
    /// untold and says why, for a size too small would hide what is there.
    /// </summary>
    /// <param name="fileSystem">Walks it.</param>
    /// <param name="directory">The folder.</param>
    /// <param name="cancellationToken">Stops the walk.</param>
    /// <exception cref="UntoldPathException">It is past a place whose way cannot be told.</exception>
    public static FolderMeasure Of(IFileSystem fileSystem, string directory, CancellationToken cancellationToken)
    {
        var bytes = 0L;
        DateTime? newest = null;

        try
        {
            foreach (var file in fileSystem.EnumerateWrittenFiles(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                bytes += file.Length;
                newest = newest is { } before && before >= file.LastWriteTimeUtc ? before : file.LastWriteTimeUtc;
            }

            return new FolderMeasure(bytes, newest is { } written ? new DateTimeOffset(written, TimeSpan.Zero) : null, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new FolderMeasure(null, null, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>What this and <paramref name="other"/> hold together, untold where either is.</summary>
    /// <param name="other">Another folder's, or another part's.</param>
    public FolderMeasure And(FolderMeasure other)
        => (Unread ?? other.Unread) is { } unread ? new FolderMeasure(null, null, unread)
            : new FolderMeasure(Bytes + other.Bytes, LastWrittenUtc is { } mine && other.LastWrittenUtc is { } theirs ? (mine >= theirs ? mine : theirs) : LastWrittenUtc ?? other.LastWrittenUtc, null);
}

/// <summary>
/// The folders one listing measured, each walked once however many items lie in one another: a walk that meets a folder measured already,
/// or a repository in its way, which is an item of its own, takes its measure and goes on beside it.
/// </summary>
internal sealed class FolderMeasures
{
    private readonly ConcurrentDictionary<string, Lazy<FolderMeasure>> _measured = new(PathCase.Comparer);

    /// <summary>Measures <paramref name="directory"/>, as <see cref="FolderMeasure.Of"/> does, or tells what measuring it came to before.</summary>
    /// <param name="fileSystem">Walks it.</param>
    /// <param name="directory">The folder.</param>
    /// <param name="cancellationToken">Stops the walk.</param>
    /// <exception cref="UntoldPathException">It is past a place whose way cannot be told.</exception>
    public FolderMeasure Of(IFileSystem fileSystem, string directory, CancellationToken cancellationToken)
        => _measured.GetOrAdd(Path.TrimEndingDirectorySeparator(directory), place => new Lazy<FolderMeasure>(() => Walked(fileSystem, place, cancellationToken))).Value;

    /// <summary>Walks <paramref name="directory"/> level by level, the folders of one level side by side. One waits only for a folder below its own, so no two wait for each other.</summary>
    private FolderMeasure Walked(IFileSystem fileSystem, string directory, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> level = [directory];
        var whole = new FolderMeasure(0, null, null);
        var repositories = new List<string>();

        while (level.Count > 0)
        {
            var each = new (FolderMeasure Measure, IReadOnlyList<string> Below)[level.Count];

            try
            {
                Parallel.For(0, level.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = cancellationToken }, at =>
                {
                    var place = level[at];

                    each[at] = !ReferenceEquals(place, directory) && _measured.ContainsKey(place) ? (Of(fileSystem, place, cancellationToken), []) : In(fileSystem, place);

                    if (!ReferenceEquals(place, directory) && each[at].Below.Any(below => Path.GetFileName(below) == GitFile.Name))
                    {
                        each[at] = (Of(fileSystem, place, cancellationToken), []);
                    }
                });
            }
            catch (AggregateException several)
            {
                // The one a walk of one folder after another would have met, as it came.
                ExceptionDispatchInfo.Throw(several.Flatten().InnerExceptions[0]);
            }

            whole = each.Aggregate(whole, (sum, one) => sum.And(one.Measure));
            repositories.AddRange(each.SelectMany(one => one.Measure.Repositories));
            level = [.. each.SelectMany(one => one.Below)];
        }

        return whole with { Repositories = repositories };
    }

    private static (FolderMeasure Measure, IReadOnlyList<string> Below) In(IFileSystem fileSystem, string directory)
    {
        try
        {
            var (files, below) = fileSystem.ListWritten(directory);

            return (new FolderMeasure(files.Sum(file => file.Length), files.Count == 0 ? null : new DateTimeOffset(files.Max(file => file.LastWriteTimeUtc), TimeSpan.Zero), null)
            {
                Repositories = below.Concat(files.Select(file => file.Path)).Any(entry => Path.GetFileName(entry) == GitFile.Name) ? [directory] : [],
            }, below);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (new FolderMeasure(null, null, ex.Message.TrimEnd('.')), []);
        }
    }
}
