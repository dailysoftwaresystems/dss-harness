using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Hosts;

/// <summary>A command of this machine that runs a build of one's own on hosts, for as long as its process runs, and then for as long as a run of the engine's it drove may be taken up.</summary>
/// <param name="ProcessId">Its process.</param>
/// <param name="ProcessStamp">What tells that process from another given its id (<see cref="IProcessIdentity.Current"/>).</param>
/// <param name="Folder">The folder it runs from on a host, which names the build and whoever handed it over (<see cref="OwnBuild.FolderOf"/>).</param>
public sealed record OwnBuildUse(int ProcessId, string? ProcessStamp, string Folder)
{
    /// <summary>The directory of each run of the engine's this command took; left out where it took none.</summary>
    public IReadOnlyList<string>? Runs { get; init; }
}

/// <summary>
/// Which builds of one's own the commands running on this machine use on hosts, in a record of this user's: a command may pause for hours
/// between two of its legs with no process of it on the host, and a run paused or stopped is taken up by a later command, so what the host runs does not tell what is still needed there. Each folder there is
/// one machine's and user's alone, so this record is whole for it.
/// </summary>
/// <param name="fileSystem">Reads and writes the record.</param>
/// <param name="identity">This process, and whether each other still runs.</param>
/// <param name="path">Where the record is kept.</param>
/// <param name="goesOn">Whether the run kept in a directory may still be taken up (<see cref="Orchestration.Flow.FlowSessions.GoesOn"/>).</param>
public sealed class OwnBuildUses(IFileSystem fileSystem, IProcessIdentity identity, Func<string> path, Func<string, bool> goesOn)
{
    private readonly Lock _changing = new();

    /// <summary>The folders this process uses.</summary>
    private readonly HashSet<string> _folders = new(StringComparer.Ordinal);

    /// <summary>The runs this process took.</summary>
    private readonly HashSet<string> _runs = new(PathCase.Comparer);

    /// <summary>The record's file name, before what tells this machine from another.</summary>
    internal const string FileName = "own-builds";

    /// <summary>How much of a digest names whoever hands a build over: enough to tell the machines and users that reach one host apart.</summary>
    private const int NamedBy = 12;

    private readonly Lazy<MachineWideList<OwnBuildUse>> _record = new(() => new MachineWideList<OwnBuildUse>(
        fileSystem,
        path(),
        "The record of this machine's own builds in use on hosts",
        "and no build of this machine's own is handed to a host until it can be",
        "Remove it once no command of this tool runs on this machine."));

    /// <summary>
    /// Whoever hands a build over to <paramref name="connection"/>'s host, by a digest: this system - Windows and each of its WSL distributions
    /// are several - its user, and the place it reaches; and, where this build was itself handed to this machine, its own records' place, for no other build here
    /// reads which builds it uses (<see cref="UserState.Own"/>).
    /// </summary>
    /// <param name="connection">The connection.</param>
    public string By(HostConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        object?[] who = [identity.CurrentSystem, Environment.UserName, connection.Host.Kind, connection.Distribution, connection.User, connection.Address, connection.Port];

        return FileContentHash.OfText(string.Join('\n', UserState.Own is { } own ? [.. who, own] : who))[..NamedBy];
    }

    /// <summary>
    /// Records that this process uses <paramref name="folder"/> until it ends - and for as long after as a run it took may be taken up - and answers every folder a command of
    /// this machine uses so.
    /// </summary>
    /// <param name="folder">The folder.</param>
    public IReadOnlyList<string> Using(string folder)
    {
        lock (_changing)
        {
            _ = _folders.Add(folder);

            return Kept();
        }
    }

    /// <summary>Records that this process took the run kept in <paramref name="directory"/>: what it uses on hosts is in use until that run is done or gone. Nothing is written where it uses none.</summary>
    /// <param name="directory">The run's directory.</param>
    public void Took(string directory)
    {
        lock (_changing)
        {
            if (_runs.Add(directory) && _folders.Count > 0)
            {
                _ = Kept();
            }
        }
    }

    /// <summary>Writes this process's uses as they are now beside every other still in force, and answers every folder in use.</summary>
    private IReadOnlyList<string> Kept()
        => _record.Value.Update<IReadOnlyList<string>>(uses =>
        {
            var (id, stamp) = (identity.CurrentId, identity.Current);
            IReadOnlyList<string>? runs = _runs.Count == 0 ? null : [.. _runs];
            List<OwnBuildUse> live =
            [
                .. uses.Where(use => (use.ProcessId != id || use.ProcessStamp != stamp) && (identity.IsAlive(use.ProcessId, use.ProcessStamp) || use.Runs?.Any(goesOn) == true)),
                .. _folders.Select(folder => new OwnBuildUse(id, stamp, folder) { Runs = runs }),
            ];

            return (live, [.. live.Select(use => use.Folder).Distinct(StringComparer.Ordinal)]);
        });
}
