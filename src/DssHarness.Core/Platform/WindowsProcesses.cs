using System.Runtime.InteropServices;
using DssHarness.Core.Execution;
using DssHarness.Core.Processes;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.Platform;

/// <summary>One process as Windows itself says it: its row of the list Windows keeps, and what a handle to it told.</summary>
/// <param name="Id">Its id.</param>
/// <param name="ParentId">The id of the process that created it, which may be a later holder's since (<see cref="ListedProcess.ParentId"/>).</param>
/// <param name="Name">Its image's file name, its extension on it.</param>
/// <param name="Made">When it was made: as the list dates it, with its sequence number where a handle to that very process told it.</param>
/// <param name="CommandLine">Its command line; <see langword="null"/> where it has none or this user may not read it.</param>
/// <param name="Program">
/// The full path of the file it was started from, every link on the way followed, wherever that file has been moved since;
/// <see langword="null"/> where it has none, this user may not read it, or its device has no place here.
/// </param>
internal sealed record WindowsProcess(int Id, int ParentId, string Name, CreationOrder Made, string? CommandLine, string? Program);

/// <summary>Every process of this Windows machine, read from the system in place, with no other program started.</summary>
/// <remarks>
/// <para>
/// The list says which processes there are, what created each and when (<see cref="SystemProcessList"/>), and asks nothing
/// of any of them. The rest is asked of each through one handle holding the least right that reads it
/// (<c>PROCESS_QUERY_LIMITED_INFORMATION</c>), which Windows refuses for a process of another account to one not running
/// elevated: its command line and its program are then unknown, and never guessed.
/// </para>
/// <para>
/// A process may end between the list and the handle, and its id be another's by then: the handle's own creation time says
/// whether it holds the process listed, and where it does not, nothing it says is taken.
/// </para>
/// <para>
/// The program is asked by the name the system kept as the process was started (<c>PROCESS_NAME_NATIVE</c>), a device's, and
/// told as a path of this machine's (<see cref="WindowsDevices"/>). Asked as a path at once, Windows names the place the
/// file is at now: a running program's file may be moved, as an update moves it out of its own way, and by that name the
/// tool's own engine would no longer be known for the tool (measured).
/// </para>
/// </remarks>
internal static class WindowsProcesses
{
    /// <summary>What Windows' tools call the processor's idle time, which the list holds as a process with the id 0 and no name.</summary>
    private const string Idle = "System Idle Process";

    /// <summary><c>ProcessCommandLineInformation</c>: a process's command line, as a string's description and its text after it.</summary>
    private const int CommandLineInformation = 60;

    /// <summary>PROCESS_NAME_NATIVE: a program by the name the system kept of it, its device first.</summary>
    private const uint AsKept = 1;

    /// <summary>PROCESS_QUERY_LIMITED_INFORMATION: the right that asks when a process was created, its command line and its program.</summary>
    private const uint ReadFacts = 0x1000;

    /// <summary>
    /// The room each answer is read into, in bytes: a command line's description, two pointers long, with the longest text
    /// one can describe - its length is a 16-bit count of bytes - and its end; a path's, 32,767 characters, fits it too.
    /// </summary>
    private static readonly int Room = (2 * IntPtr.Size) + ushort.MaxValue + 1 + sizeof(char);

    /// <summary>
    /// Every process Windows lists now; <see langword="null"/> where the list could not be read, or where this machine is
    /// no Windows one.
    /// </summary>
    /// <param name="cancellationToken">Stops the reading between two processes.</param>
    public static IReadOnlyList<WindowsProcess>? Every(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows() || SystemProcessList.Named() is not { } listed)
        {
            return null;
        }

        var processes = new List<WindowsProcess>(listed.Count);
        var devices = WindowsDevices.ThisMachines();
        var room = Marshal.AllocHGlobal(Room);

        try
        {
            foreach (var (process, name) in listed)
            {
                cancellationToken.ThrowIfCancellationRequested();
                processes.Add(Of(process, name, devices, room));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(room);
        }

        return processes;
    }

    /// <summary><paramref name="listed"/> with what a handle to that very process says of it.</summary>
    /// <param name="listed">The process, as the list holds it.</param>
    /// <param name="name">Its image's name there; empty for the idle process alone.</param>
    internal static WindowsProcess Of(ListedProcess listed, string name)
    {
        var room = Marshal.AllocHGlobal(Room);

        try
        {
            return Of(listed, name, WindowsDevices.ThisMachines(), room);
        }
        finally
        {
            Marshal.FreeHGlobal(room);
        }
    }

    /// <summary><see cref="Of(ListedProcess, string)"/>, its answers read into <paramref name="room"/>.</summary>
    private static WindowsProcess Of(ListedProcess listed, string name, WindowsDevices devices, IntPtr room)
    {
        var known = new WindowsProcess(
            listed.Id,
            listed.ParentId,
            listed.Id == 0 && name.Length == 0 ? Idle : name,
            new CreationOrder(listed.Created, Sequence: null),
            CommandLine: null,
            Program: null);

        using var handle = OpenProcess(ReadFacts, inheritHandle: false, listed.Id);

        // Refused, ended since, or its id another process's by now: what the list says is all that is known of it.
        if (handle.IsInvalid || Containment.OrderOf(handle) is var made && made.Created != listed.Created)
        {
            return known;
        }

        return known with { Made = made, CommandLine = CommandLineOf(handle, room), Program = ProgramOf(handle, room) is { } kept ? devices.PathOf(kept) : null };
    }

    /// <summary>The command line of the process <paramref name="handle"/> holds; <see langword="null"/> where it has none, or is ending.</summary>
    private static string? CommandLineOf(SafeProcessHandle handle, IntPtr room)
    {
        if (NtQueryInformationProcess(handle, CommandLineInformation, room, Room, out _) < 0)
        {
            return null;
        }

        var characters = (ushort)Marshal.ReadInt16(room) / sizeof(char);

        return characters == 0 ? null : Marshal.PtrToStringUni(Marshal.ReadIntPtr(room, IntPtr.Size), characters);
    }

    /// <summary><see cref="ProgramOf(SafeProcessHandle, IntPtr)"/>, its answer read into room of its own.</summary>
    /// <param name="handle">The process, held with the right to ask what it is.</param>
    internal static string? ProgramOf(SafeProcessHandle handle)
    {
        var room = Marshal.AllocHGlobal(Room);

        try
        {
            return ProgramOf(handle, room);
        }
        finally
        {
            Marshal.FreeHGlobal(room);
        }
    }

    /// <summary>
    /// The name the system kept of the file the process <paramref name="handle"/> holds was started from, its device first;
    /// <see langword="null"/> where it runs no file. One that has ended, and is held still, keeps it.
    /// </summary>
    private static string? ProgramOf(SafeProcessHandle handle, IntPtr room)
    {
        var characters = Room / sizeof(char);

        return QueryFullProcessImageNameW(handle, AsKept, room, ref characters) && characters > 0 ? Marshal.PtrToStringUni(room, characters) : null;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, IntPtr name, ref int size);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQueryInformationProcess(SafeProcessHandle process, int informationClass, IntPtr information, int length, out int returned);
}
