using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Space;

/// <summary>A repository a command of this tool ran in on this machine.</summary>
/// <param name="Root">Its main checkout - or, on a host, the copy of it kept there - as this machine spells it.</param>
/// <param name="SeenUtc">When a command last ran in it, told to a day (<see cref="MachineRepositories.SeenAgainAfter"/>).</param>
/// <param name="Kept">
/// Whether the person keeps all of it: <see langword="true"/> where nothing of it is ever recommended for deletion,
/// <see langword="false"/> where it may be, and <see langword="null"/> where they were never asked, which recommends nothing either.
/// </param>
public sealed record MachineRepository(string Root, DateTimeOffset SeenUtc, bool? Kept = null);

/// <summary>
/// This machine's record of the repositories this tool ran in, with which of them the person keeps whole: what
/// <c>free-disk</c> looks in, for nothing else on a machine names them all, and a walk of the disk for them is never made.
/// </summary>
/// <remarks>
/// One file for each user of a machine, beside the other records of its kind (<see cref="UserState"/>). The mark is kept here
/// and not in the repository's configuration: it is one person's wish for one machine, and the configuration is every
/// contributor's.
/// </remarks>
/// <param name="fileSystem">Reads and writes the record, and says whether a repository is still there.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="clock">Says when a repository was seen.</param>
/// <param name="path">The record, named as it is first needed.</param>
public sealed class MachineRepositories(IFileSystem fileSystem, IHostPlatform platform, TimeProvider clock, Func<string> path)
{
    /// <summary>What the record's file name begins with.</summary>
    public const string Prefix = "repositories";

    /// <summary>How long after a repository was recorded a command in it records it again: each command reads the record, and one a day writes it.</summary>
    public static readonly TimeSpan SeenAgainAfter = TimeSpan.FromDays(1);

    private readonly Lazy<MachineWideList<MachineRepository>> _list = new(() => new MachineWideList<MachineRepository>(
        fileSystem,
        path(),
        "The record of this machine's repositories",
        "No repository can be found by it, and none marked as kept, until it can be read and written.",
        "Remove the file: each repository is recorded again by the next command run in it, and none is marked as kept until you mark it."));

    /// <summary>The record of <paramref name="platform"/>'s machine.</summary>
    /// <param name="platform">Tells this machine from every other.</param>
    /// <param name="output">Says the record is named by the machine's name, where it is.</param>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string PathFor(IHostPlatform platform, IHarnessOutput output)
        => UserState.MachineFile(platform, output, FreeDiskService.CommandName, Prefix, "repositories", "finds no repository the old one names");

    /// <summary>Every repository recorded, in the order of their paths, those gone from the machine left out.</summary>
    /// <exception cref="HarnessException">The record does not read.</exception>
    public IReadOnlyList<MachineRepository> All()
        => [.. _list.Value.Read().Where(repository => fileSystem.IsDirectoryOrUnlooked(repository.Root)).OrderBy(repository => repository.Root, StringComparer.Ordinal)];

    /// <summary>
    /// Records that a command runs in the repository at <paramref name="root"/>. A record that cannot be read or written stops no
    /// command: what it is for is said by <c>free-disk</c>, which reads it.
    /// </summary>
    /// <param name="root">The main checkout, or a host's copy of it.</param>
    public void Seen(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        var spelt = Spelt(root);
        var now = clock.GetUtcNow();

        try
        {
            if (_list.Value.Read().Any(repository => Same(repository.Root, spelt) && now - repository.SeenUtc < SeenAgainAfter))
            {
                return;
            }

            Change(spelt, before => before with { SeenUtc = now });
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            // A command inside an isolation, or with no home, keeps none: its work is not this record's.
        }
    }

    /// <summary>Whether <paramref name="root"/> is a repository's main checkout: a folder that holds its own <c>.git</c> folder.</summary>
    /// <param name="root">The folder.</param>
    public bool IsRepository(string root) => fileSystem.IsDirectoryOrUnlooked(Path.Combine(root, ".git"));

    /// <summary>Records the person's answer for the repository at <paramref name="root"/>, recorded or not.</summary>
    /// <param name="root">The main checkout, or a host's copy of it.</param>
    /// <param name="kept">Whether all of it is kept.</param>
    /// <exception cref="HarnessException">The record could not be read or written.</exception>
    public void Decide(string root, bool kept)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        Change(Spelt(root), before => before with { Kept = kept });
    }

    private void Change(string root, Func<MachineRepository, MachineRepository> change)
        => _list.Value.Change(recorded =>
        {
            var before = recorded.FirstOrDefault(repository => Same(repository.Root, root)) ?? new MachineRepository(root, clock.GetUtcNow());

            // One gone from the machine is let go as the record is written; one the person decided on may be on a disk that is away.
            return
            [
                .. recorded.Where(repository => !Same(repository.Root, root) && (repository.Kept is not null || fileSystem.IsDirectoryOrUnlooked(repository.Root))),
                change(before),
            ];
        });

    private bool Same(string first, string second) => string.Equals(first, second, platform.PathComparison);

    private static string Spelt(string root) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
}
