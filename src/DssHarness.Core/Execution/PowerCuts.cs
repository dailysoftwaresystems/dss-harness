using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// What a power cut left of a record of what processes hold - a run lock, the holds on hosts' copies, a machine's queue, a
/// directory's owner: zeros in place of what was written, or no byte (<see cref="ZerosException"/>), which a release before records were
/// put on the disk leaves (<see cref="WholeFiles.WriteOnDisk"/>). Who it named cannot be read, and need not be: the cut ended
/// every process of the machine, so where the machine has started since the record was written nothing in it still holds
/// anything, and it is read as holding nothing, which the next write of it replaces.
/// </summary>
/// <remarks>
/// It is never taken where this system's own start does not tell that: in a WSL distribution, which starts again by itself
/// while Windows, whose processes write there too, goes on - Windows' start ends both, so Windows judges for the two - and on
/// a file system that is no disk of this machine's, a share or a folder its host lends it, which another machine writes. There
/// the record is refused as any that does not read is, for a person to judge.
/// </remarks>
internal static class PowerCuts
{
    /// <summary>The running operation's teller, with the records it was told of (<see cref="TellingTo"/>).</summary>
    private static readonly AsyncLocal<Telling?> Teller = new();

    /// <summary>
    /// Makes <paramref name="tell"/> what the running operation is told by of each record read as holding nothing, once for
    /// each, until the answer is disposed: the reads are deep below every caller that could say it.
    /// </summary>
    /// <param name="tell">Says a line.</param>
    public static IDisposable TellingTo(Action<string> tell)
    {
        ArgumentNullException.ThrowIfNull(tell);

        return Teller.Value = new Telling(tell, Teller.Value);
    }

    /// <summary>
    /// Whether <paramref name="path"/>, a record of what processes hold that did not read for <paramref name="unread"/>, holds
    /// zeros and was written before this machine last started: it then holds nothing, which the running operation is told.
    /// </summary>
    /// <param name="fileSystem">Dates the record.</param>
    /// <param name="path">The record.</param>
    /// <param name="unread">Why it did not read.</param>
    public static bool Ended(IFileSystem fileSystem, string path, Exception unread)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        if (unread is not ZerosException zeros)
        {
            return false;
        }

        try
        {
            if (Started(fileSystem, path) is not { } started || fileSystem.LastWriteTimeUtc(path) >= started)
            {
                return false;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // When it was written, or where it lies, is not told: refused, as one written since the start is.
            return false;
        }

        Teller.Value?.Say(path, zeros.Empty);
        return true;
    }

    /// <summary>What is said of a record read as holding nothing.</summary>
    /// <param name="path">The record.</param>
    /// <param name="empty">Whether it holds no byte at all, never its length in zeros.</param>
    internal static string Said(string path, bool empty = false)
        => $"'{path}' {(empty ? "is empty" : "holds nothing but zeros")}, as a power cut left it: who it named cannot be read, but this machine has started since it was written, so nothing it named still runs on this machine. It is read as holding nothing, and its next change writes it anew.";

    /// <summary>When every process that could have written <paramref name="path"/> before had ended; <see langword="null"/> where this system's start does not tell it.</summary>
    internal static DateTime? Started(IFileSystem fileSystem, string path)
        => (OperatingSystem.IsLinux() && WslKernel.Says(PlatformId.Linux, fileSystem)) || !OnADiskOfThisMachine(fileSystem.OpensAt(Path.GetFullPath(path)) ?? path) ? null : MachineBoot.StartedUtc();

    /// <summary>Whether <paramref name="path"/>, where no link of its way leads on, lies on a disk of this machine's own, as its system says; not told where the system does not say.</summary>
    private static bool OnADiskOfThisMachine(string path)
    {
        var whole = Path.GetFullPath(path);

        return OperatingSystem.IsWindows()
            ? PlatformPaths.NamesADrive(whole) && new DriveInfo(whole[..1]).DriveType is DriveType.Fixed
            : new DriveInfo(whole).DriveType is DriveType.Fixed;
    }

    /// <summary>One operation's teller: a record is told once, however often it is read.</summary>
    private sealed class Telling(Action<string> tell, Telling? before) : IDisposable
    {
        private readonly HashSet<string> _told = new(StringComparer.Ordinal);

        public void Say(string path, bool empty)
        {
            lock (_told)
            {
                if (!_told.Add(Path.GetFullPath(path)))
                {
                    return;
                }
            }

            tell(Said(path, empty));
        }

        public void Dispose() => Teller.Value = before;
    }
}
