using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Platform;

/// <summary>
/// Which of the machine's processes this one can ask after. Inside Linux's isolation a process has a process table of its own (bubblewrap's
/// <c>--unshare-pid</c>), and inside Windows' container the system tells it of none outside: a process recorded outside is there as if it had ended.
/// So such a process names its view beside its system (<see cref="Execution.IProcessIdentity.CurrentSystem"/>), and a record of another
/// view is not judged by its own table.
/// </summary>
public interface IProcessView
{
    /// <summary>What tells this process's view from every other of the machine's; <see langword="null"/> where it can ask after every process, as one outside any isolation can.</summary>
    string? Own { get; }

    /// <summary>
    /// The ids here of the processes that a view inside this one may name <paramref name="processId"/>: which of them it is, if any, its stamp tells.
    /// Asked where this process sees every process. <see langword="null"/> where a process could not be read, which may be the one asked after.
    /// </summary>
    /// <param name="processId">The id as the process inside read its own.</param>
    IReadOnlyList<int>? Here(int processId);
}

/// <inheritdoc cref="IProcessView"/>
public sealed class ProcessView : IProcessView
{
    /// <summary>Where Linux publishes its processes.</summary>
    private const string Processes = "/proc";

    /// <summary>What begins the line of a process's status that holds its id in each process table it is in, the reader's first and its own last.</summary>
    private const string IdsLine = "NSpid:";

    /// <summary><c>ESRCH</c>: what a read of a process's file fails with where the process ended once the file was open.</summary>
    internal const int NoSuchProcess = 3;

    private static readonly Lazy<string?> This = new(Read);

    /// <inheritdoc/>
    public string? Own => This.Value;

    /// <inheritdoc/>
    public IReadOnlyList<int>? Here(int processId) => OperatingSystem.IsLinux() ? Among(Processes, processId, File.ReadAllText) : [processId];

    /// <summary><see cref="Here"/> among the processes <paramref name="processes"/> publishes, each status read by <paramref name="read"/>.</summary>
    /// <param name="processes">The directory they are published in.</param>
    /// <param name="processId">The id as the process inside read its own.</param>
    /// <param name="read">Reads a file.</param>
    internal static IReadOnlyList<int>? Among(string processes, int processId, Func<string, string> read)
    {
        var ids = new List<int>();

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(processes))
            {
                if (int.TryParse(Path.GetFileName(directory), NumberStyles.None, CultureInfo.InvariantCulture, out _)
                    && StatusOf(directory, read) is { } status && IdHere(status, processId) is { } id)
                {
                    ids.Add(id);
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Not read, by a process out of files say: which it is cannot be told, and never that it ended.
            return null;
        }

        return ids;
    }

    /// <summary>
    /// The id the reader knows a process by whose status is <paramref name="status"/>, where its own table is one inside the reader's and names it
    /// <paramref name="processId"/>; <see langword="null"/> where it is none such.
    /// </summary>
    /// <param name="status">Its <c>/proc/&lt;id&gt;/status</c>.</param>
    /// <param name="processId">The id its own table gives it.</param>
    internal static int? IdHere(string status, int processId)
        => LineSplitter.LinesOf(status).FirstOrDefault(line => line.StartsWith(IdsLine, StringComparison.Ordinal)) is { } line
            && line[IdsLine.Length..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is [var here, .., var own]
            && int.TryParse(own, NumberStyles.None, CultureInfo.InvariantCulture, out var named) && named == processId
            && int.TryParse(here, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    /// <summary>The status of the process whose directory is <paramref name="directory"/>; <see langword="null"/> where it has ended since it was listed.</summary>
    private static string? StatusOf(string directory, Func<string, string> read)
    {
        try
        {
            return read(Path.Join(directory, "status"));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException || (ex is IOException && ex.HResult == NoSuchProcess))
        {
            return null;
        }
    }

    private static string? Read()
        => OperatingSystem.IsLinux() ? OfBubblewrap()
            : OperatingSystem.IsWindows() ? WindowsContainer.Own()
            : null;

    /// <summary>
    /// The process table bubblewrap gave what runs inside it, by the kernel's own number of it: the first process of such a table is bubblewrap itself. A
    /// table of its own alone says nothing: every WSL distribution has one, which sees all of that system.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static string? OfBubblewrap()
    {
        try
        {
            return File.ReadAllText($"{Processes}/1/comm").Trim() == IsolationPlatform.BubblewrapProgram && UnixFiles.LinkBytesOf($"{Processes}/self/ns/pid") is { } table
                ? new string([.. Encoding.ASCII.GetString(table).Where(char.IsAsciiDigit)])
                : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // No such table to read: what this process sees is what its system shows it.
            return null;
        }
    }

    /// <summary>Windows' app container, as the token of what runs inside one says it.</summary>
    private static class WindowsContainer
    {
        /// <summary>What stands for this process's own token (<c>GetCurrentProcessToken</c>), which needs no closing.</summary>
        private const nint CurrentProcessToken = -4;

        /// <summary><c>TOKEN_INFORMATION_CLASS.TokenAppContainerSid</c>: the container's identifier, none where the token is no container's.</summary>
        private const int TokenAppContainerSid = 31;

        /// <summary>The container this process runs in, by its identifier; <see langword="null"/> where it runs in none.</summary>
        public static string? Own()
        {
            _ = GetTokenInformation(CurrentProcessToken, TokenAppContainerSid, IntPtr.Zero, 0, out var length);

            if (length < IntPtr.Size)
            {
                return null;
            }

            var held = Marshal.AllocHGlobal(length);

            try
            {
                if (!GetTokenInformation(CurrentProcessToken, TokenAppContainerSid, held, length, out _)
                    || Marshal.ReadIntPtr(held) is var sid && sid == IntPtr.Zero
                    || !ConvertSidToStringSid(sid, out var said))
                {
                    return null;
                }

                try
                {
                    return Marshal.PtrToStringUni(said);
                }
                finally
                {
                    _ = LocalFree(said);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(held);
            }
        }

        [DllImport("advapi32", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetTokenInformation(nint token, int asked, nint answer, int length, out int needed);

        [DllImport("advapi32", EntryPoint = "ConvertSidToStringSidW", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ConvertSidToStringSid(nint sid, out nint said);

        [DllImport("kernel32")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern nint LocalFree(nint held);
    }
}
