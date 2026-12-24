using System.Globalization;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Build;

/// <summary>
/// The processes a stop of a build could not end, kept in the tree's own state beside what is kept of the builds of that
/// build directory: while one of them runs, it can write there what the next build makes, whatever that one removed first,
/// so none begins under it. The one owner of that record.
/// </summary>
/// <param name="fileSystem">Reads and writes it.</param>
/// <param name="identity">Tells each process from a later one given its id.</param>
/// <param name="treeRoot">The tree the build directory is below.</param>
/// <param name="buildDirectory">The build directory.</param>
internal sealed class LeftRunning(IFileSystem fileSystem, IProcessIdentity identity, string treeRoot, string buildDirectory)
{
    private readonly string _file = Path.Combine(MSBuildWitness.SavedOf(treeRoot, buildDirectory), "left-running");

    /// <summary>Keeps those of <paramref name="processes"/> that still run.</summary>
    /// <param name="processes">The id of each process a stop could not end.</param>
    public void Keep(IEnumerable<int> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);

        var text = new StringBuilder();

        foreach (var process in processes.Distinct())
        {
            var stamp = identity.StampOf(process);

            if (identity.IsAlive(process, stamp))
            {
                text.Append(process.ToString(CultureInfo.InvariantCulture)).Append('\n').Append(stamp).Append('\n')
                    .Append(identity.CurrentMachine).Append('\n').Append(identity.CurrentSystem).Append('\n');
            }
        }

        if (text.Length > 0)
        {
            MSBuildWitness.Ignored(fileSystem, treeRoot);
            UnfollowedFiles.Write(fileSystem, treeRoot, _file, stream => stream.Write(Encoding.UTF8.GetBytes(text.ToString())));
        }
    }

    /// <summary>
    /// Why no build can begin in the directory now, naming each process that still runs and the record, for a process of
    /// another system cannot be asked after from this one; <see langword="null"/> where none does, and the record is gone.
    /// </summary>
    public string? Standing()
    {
        if (!fileSystem.StandsAtNameOrUnlooked(_file))
        {
            return null;
        }

        string[] lines;

        using (var reader = new StreamReader(UnfollowedFiles.OpenRead(fileSystem, treeRoot, _file)))
        {
            lines = reader.ReadToEnd().Split('\n');
        }

        var standing = lines.Chunk(4)
            .Where(one => one.Length == 4 && int.TryParse(one[0], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .Select(one => (Id: int.Parse(one[0], NumberStyles.None, CultureInfo.InvariantCulture), Stamp: one[1].Length == 0 ? null : one[1], Machine: one[2], System: one[3]))
            .Where(one => identity.Stands(one.Machine, one.Id, one.Stamp, one.System))
            .Select(one => identity.Name(one.Machine, one.Id, one.System))
            .ToList();

        if (standing.Count > 0)
        {
            return $"{string.Join(", ", standing)}, which the stop of an earlier build here could not end, still runs and can write what this "
                + $"build makes: end it, then build again; where it has ended, or its id is another's now, remove '{_file}'";
        }

        UnfollowedFiles.Delete(fileSystem, treeRoot, _file);

        return null;
    }
}
