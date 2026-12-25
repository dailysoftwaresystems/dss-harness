using System.Globalization;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.Repository;

/// <summary>
/// Where what the agents of one run, or of one side-task, download is kept: a folder of its own for ever in the main
/// checkout's <see cref="HarnessLayout.DownloadsDirectoryName"/>, named by its name and when its own record says it began -
/// a name is free again once its run is deleted, and what that run downloaded stays - so a run taken up again finds its
/// own. The folder holds whose it is (<see cref="OwnerFileName"/>), and one that is another's is never shared.
/// </summary>
public sealed record RunDownloads
{
    /// <summary>The file in the folder that says whose it is, whole to the last digit of when it began; and what its downloads hold while they write (<see cref="Take"/>).</summary>
    public const string OwnerFileName = ".run";

    /// <summary>What the file a download begins is named beside: no name a file is kept by, which begins with a digest.</summary>
    internal const string Begun = "download";

    /// <summary>The longest name a file system holds, in the characters names are made of here.</summary>
    internal const int LongestName = 255;

    private RunDownloads(string mainCheckout, string name, DateTimeOffset at, string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        // A name as long as a file system holds is cut for its time to fit: the mark says it whole.
        var stamp = $"-{Stamp(at)}";
        var folder = name.Length + stamp.Length <= LongestName ? name + stamp : name[..(LongestName - stamp.Length)] + stamp;

        MainCheckout = mainCheckout;
        Directory = Path.Combine(mainCheckout, HarnessLayout.DownloadsDirectoryName, folder);
        Owner = owner;
    }

    /// <summary>The main checkout's root.</summary>
    public string MainCheckout { get; }

    /// <summary>The folder, whole.</summary>
    public string Directory { get; }

    /// <summary>Whose it is, as its <see cref="OwnerFileName"/> says it.</summary>
    public string Owner { get; }

    /// <summary>A run's: <c>&lt;run&gt;-&lt;when it began, in UTC&gt;</c>.</summary>
    /// <param name="mainCheckout">The main checkout's root.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="made">When its record says it was made (<see cref="Orchestration.OrchestratorRecord.CreatedAt"/>).</param>
    public static RunDownloads OfRun(string mainCheckout, string run, DateTimeOffset made)
        => new(mainCheckout, run, made, $"run '{run}', begun {Whole(made)}");

    /// <summary>A side-task's: <c>side-task-&lt;task&gt;-&lt;when it began, in UTC&gt;</c>.</summary>
    /// <param name="mainCheckout">The main checkout's root.</param>
    /// <param name="task">The side-task's name.</param>
    /// <param name="began">When its record says it began.</param>
    public static RunDownloads OfSideTask(string mainCheckout, string task, DateTimeOffset began)
        => new(mainCheckout, $"side-task-{task}", began, $"side-task '{task}', begun {Whole(began)}");

    /// <summary>Why nothing is kept in the folder, for it is there and is another's; null where it is this one's, or nobody's yet.</summary>
    /// <param name="files">The file system.</param>
    /// <exception cref="IOException">It could not be looked into.</exception>
    public string? Refusal(IFileSystem files)
    {
        ArgumentNullException.ThrowIfNull(files);

        try
        {
            using var held = files.Hold(MainCheckout, Directory, make: false);

            return Another(held);
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether its agents may read the folder: it is this one's, or nobody's yet - never another's, and never one that cannot
    /// be looked into to tell.
    /// </summary>
    /// <param name="files">The file system.</param>
    public bool IsReadable(IFileSystem files)
    {
        try
        {
            return Refusal(files) is null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Holds the folder to write a download in, made where it is not there and marked as this one's before anything is kept in
    /// it. While any download of it writes, its mark is held shared, by the system's own lock, which a process that ends
    /// lets go of however it ends: so the first one that finds nobody holding it takes away what a process ended as it wrote
    /// left begun, and never a file one still writes.
    /// </summary>
    /// <param name="files">The file system.</param>
    /// <exception cref="IOException">It is another's, or could not be made, marked or held.</exception>
    internal Hold Take(IFileSystem files)
    {
        var held = files.Hold(MainCheckout, Directory, make: true);
        SafeFileHandle? mark = null;

        try
        {
            while (true)
            {
                if (Another(held) is { } another)
                {
                    throw new IOException(another);
                }

                mark = held.OpenLock(OwnerFileName);

                if (held.Lock(mark, OwnerFileName, shared: false, wait: false))
                {
                    try
                    {
                        if (OwnerIn(held) is null)
                        {
                            RandomAccess.Write(mark, Encoding.UTF8.GetBytes(Owner + "\n"), 0);
                        }

                        Sweep(held);
                    }
                    finally
                    {
                        held.Unlock(mark, OwnerFileName);
                    }
                }

                // Another holds it alone only as long as it marks and sweeps the folder.
                held.Lock(mark, OwnerFileName, shared: true, wait: true);

                if (OwnerIn(held) is not null && Another(held) is null)
                {
                    return new Hold(held, mark);
                }

                // Marked by nobody, for the one that was marking it ended first; or marked by another, said as the loop begins.
                held.Unlock(mark, OwnerFileName);
                mark.Dispose();
                mark = null;
            }
        }
        catch
        {
            mark?.Dispose();
            held.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Whether anything downloaded is kept, asked once its run is deleted: what a process ended as it wrote left begun is taken
    /// away first, and a folder nothing was kept in goes with the run.
    /// </summary>
    /// <param name="files">The file system.</param>
    /// <exception cref="IOException">It could not be looked into, or what was left begun could not be removed.</exception>
    public bool KeptAtDeletion(IFileSystem files)
    {
        ArgumentNullException.ThrowIfNull(files);

        try
        {
            using (var held = files.Hold(MainCheckout, Directory, make: false))
            {
                if (Another(held) is not null)
                {
                    return false;
                }

                using (var mark = held.OpenLock(OwnerFileName))
                {
                    if (held.Lock(mark, OwnerFileName, shared: false, wait: false))
                    {
                        try
                        {
                            Sweep(held);
                        }
                        finally
                        {
                            held.Unlock(mark, OwnerFileName);
                        }
                    }
                }

                if (held.Entries().Any(entry => entry.Name != OwnerFileName))
                {
                    return true;
                }

                held.DeleteFile(OwnerFileName);
            }

            using var above = files.Hold(MainCheckout, Path.GetDirectoryName(Directory)!, make: false);

            return !above.RemoveIfEmpty(Path.GetFileName(Directory));
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Why the folder held is another's; null where it is this one's, or nobody's yet.</summary>
    private string? Another(HeldDirectory held)
    {
        var entries = held.Entries();

        if (entries.Any(entry => entry.Name == OwnerFileName) && OwnerIn(held) is { } owner)
        {
            return owner == Owner ? null : $"'{Directory}' is the folder of {owner}, and nothing of {Owner} is kept in it";
        }

        // Marked before anything is kept in it: what stands in one with no mark, no download of this tool's put there.
        return entries.Any(entry => entry.Name != OwnerFileName)
            ? $"'{Directory}' is there and holds what no download of {Owner} put there, so nothing is kept in it"
            : null;
    }

    /// <summary>Whose the folder says it is; null where it says nothing yet - a mark being written, or one whose writer ended first, has no end of its line.</summary>
    private static string? OwnerIn(HeldDirectory held)
    {
        using var reader = new StreamReader(held.OpenRead(OwnerFileName), Encoding.UTF8);

        return reader.ReadToEnd() is [.. var owner, '\n'] ? owner : null;
    }

    /// <summary>Takes away every file a download begun and never put in place left, while nobody else holds the folder.</summary>
    private static void Sweep(HeldDirectory held)
    {
        foreach (var entry in held.Entries().Where(entry => TemporaryBeside.Is(entry.Name) && entry.Name.StartsWith(Begun, StringComparison.Ordinal)))
        {
            held.DeleteFile(entry);
        }
    }

    private static string Stamp(DateTimeOffset at) => at.UtcDateTime.ToString(RunId.TimestampFormat, CultureInfo.InvariantCulture);

    private static string Whole(DateTimeOffset at) => at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>The folder held while a download is written in it.</summary>
    internal sealed class Hold(HeldDirectory held, SafeFileHandle mark) : IDisposable
    {
        /// <summary>The folder.</summary>
        public HeldDirectory Directory => held;

        public void Dispose()
        {
            try
            {
                held.Unlock(mark, OwnerFileName);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Let go by the close below, once the last copy of the handle is closed.
            }
            finally
            {
                mark.Dispose();
                held.Dispose();
            }
        }
    }
}
