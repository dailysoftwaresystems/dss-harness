using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>Whose memory a history keeps: the work of one name, built one way, of one repository.</summary>
/// <param name="Repository">The repository, as its main checkout is spelt on this machine; empty where none was said.</param>
/// <param name="Command">The command that ran it.</param>
/// <param name="Unit">The leg.</param>
/// <param name="Variant">Its build variant - the product's and the configuration's own build; empty where it has none.</param>
/// <param name="Work">
/// What of the command it ran, where that varies: the runner and the steps asked of it, the tests whole, filtered or chosen
/// by what changed, and whether it built first. A leg that runs other work has a history of its own, for a run of three tests
/// says nothing of what the whole suite takes.
/// </param>
public sealed record PeakName(string Repository, string Command, string Unit, string Variant, string Work = "");

/// <summary>The most memory each of a leg's newest runs took at once: one record of <see cref="UnitPeaks"/>.</summary>
/// <param name="Name">Whose it is.</param>
/// <param name="Ran">Each run kept, in the order they ended.</param>
public sealed record PeakHistory(PeakName Name, IReadOnlyList<PeakRan> Ran);

/// <summary>One run's memory.</summary>
/// <param name="Tree">The tree it ran in, on this machine.</param>
/// <param name="EndedUtc">When its work ended.</param>
/// <param name="Bytes">The most its processes held at once.</param>
public sealed record PeakRan(string Tree, DateTimeOffset EndedUtc, long Bytes);

/// <summary>
/// What a heavy leg is expected to take of its machine's memory: the most any of its newest runs in its own tree did, and,
/// where it ran in that tree never, of its repository's other trees - a worktree made a moment ago builds what the others
/// built - and never another repository's. One small record per name, beside the slots' record.
/// </summary>
/// <remarks>
/// The most and never the middle: it is what the next leg's start is weighed by, and too little lets two legs start where one
/// fits. A run that was stopped or failed may have taken less than its work does, so it is kept only where it took more than a run
/// kept before it, and never as the first. A
/// record that cannot be read is said, and the leg is weighed as one that never ran.
/// </remarks>
/// <param name="fileSystem">Reads and writes the records.</param>
/// <param name="output">Says a record that could not be read or written.</param>
/// <param name="directory">The directory the records are kept in.</param>
public sealed class UnitPeaks(IFileSystem fileSystem, IHarnessOutput output, string directory)
{
    /// <summary>How many of a tree's newest runs are kept of a name, as of its durations (<see cref="UnitDurations.Kept"/>).</summary>
    public const int Kept = UnitDurations.Kept;

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly string _directory = directory;

    /// <summary>The most memory the work <paramref name="name"/> names is expected to take in <paramref name="tree"/>, in bytes; <see langword="null"/> where no run of it is kept.</summary>
    /// <param name="name">Whose.</param>
    /// <param name="tree">The tree it runs in.</param>
    public long? Expected(PeakName name, string tree)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!MachineWideFile.TryRead<PeakHistory>(_fileSystem, PathOf(name), out var history, out var unread))
        {
            _output.Warn(MachineDispatchQueue.CommandName, $"The record of the memory '{name.Unit}' took, '{PathOf(name)}', could not be read: {ReportText.Sentence(unread.Message)} It is weighed as a leg that never ran.");
            return null;
        }

        return history?.Name == name ? Expected(history.Ran, tree) : null;
    }

    /// <summary>
    /// Keeps that the work <paramref name="name"/> names took <paramref name="bytes"/> at most in <paramref name="tree"/>:
    /// its tree's newest <see cref="Kept"/> runs, and those of each other tree that is still there, with the newest
    /// <see cref="Kept"/> whatever their tree. One that did not end <paramref name="whole"/> is kept only where it took more
    /// than the runs before it, and never where none is kept. One that cannot be kept is said, and fails nothing.
    /// </summary>
    /// <param name="name">Whose.</param>
    /// <param name="tree">The tree it ran in.</param>
    /// <param name="bytes">The most it held at once.</param>
    /// <param name="whole">Whether its work ran to its end and passed.</param>
    /// <param name="endedUtc">When its work ended.</param>
    public void Record(PeakName name, string tree, long bytes, bool whole, DateTimeOffset endedUtc)
    {
        ArgumentNullException.ThrowIfNull(name);

        var path = PathOf(name);

        try
        {
            MachineWideFile.Update(_fileSystem, path, MachineWideFile.Window, () =>
            {
                var kept = MachineWideFile.TryRead<PeakHistory>(_fileSystem, path, out var history, out _) && history?.Name == name ? history.Ran : [];

                if (!whole && !(bytes > Expected(kept, tree)))
                {
                    return 0;
                }

                List<PeakRan> ran = [.. kept.Append(new PeakRan(tree, endedUtc, bytes)).OrderBy(run => run.EndedUtc)];
                var newest = ran.TakeLast(Kept).ToHashSet();

                foreach (var of in ran.GroupBy(run => run.Tree, StringComparer.Ordinal).Where(of => of.Key == tree || _fileSystem.IsDirectoryOrUnlooked(of.Key)))
                {
                    newest.UnionWith(of.TakeLast(Kept));
                }

                MachineWideFile.Written($"The record of the memory '{name.Unit}' took '{path}'", "Its next run is weighed by the runs kept before.", () =>
                {
                    _fileSystem.CreateDirectory(_directory);
                    JsonStateFile.Write(_fileSystem, path, new PeakHistory(name, ran.FindAll(newest.Contains)), CancellationToken.None);
                });

                return 0;
            });
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            _output.Warn(MachineDispatchQueue.CommandName, ex.Message);
        }
    }

    private static long? Expected(IReadOnlyList<PeakRan> ran, string tree)
        => ran.Where(run => run.Tree == tree).Select(run => (long?)run.Bytes).Max() ?? ran.Select(run => (long?)run.Bytes).Max();

    /// <summary>The record of <paramref name="name"/>, named by what it hashes to.</summary>
    private string PathOf(PeakName name)
        => Path.Combine(_directory, FileContentHash.OfText($"{name.Repository}\n{name.Command}\n{name.Unit}\n{name.Variant}\n{name.Work}") + ".json");
}
