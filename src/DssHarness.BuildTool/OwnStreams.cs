using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.BuildTool;

/// <summary>
/// The streams this program is asked and answers by: those it was started with, taken for its own, so nothing a project's build runs meets them. In their place its standard input is one that has ended and its
/// standard output one that keeps nothing, for a task that opens either by itself and for each program a task starts, as they are under a start of the build tool: one that read the questions would leave
/// whoever asked them waiting for ever.
/// </summary>
internal static class OwnStreams
{
    /// <summary>Takes them, before anything of a project runs.</summary>
    /// <exception cref="Win32Exception">They could not be put in place: nothing is answered then, and each question is a start's.</exception>
    public static (Stream Input, Stream Output) Take()
    {
        Stream input, output;

        if (OperatingSystem.IsWindows())
        {
            // Over the handles themselves, which stay open once others are the standard ones.
            (input, output) = (Console.OpenStandardInput(), Console.OpenStandardOutput());
            Replace(Windows.StandardInput, FileAccess.Read);
            Replace(Windows.StandardOutput, FileAccess.Write);
        }
        else
        {
            // Over copies of the descriptors, which no child is handed: what stands at 0 and 1 is another file from here on.
            (input, output) = (Copy(0, FileAccess.Read), Copy(1, FileAccess.Write));
            Place(0, FileAccess.Read);
            Place(1, FileAccess.Write);
        }

        Console.SetIn(TextReader.Null);
        Console.SetOut(TextWriter.Null);
        return (input, output);
    }

    /// <summary>Puts the null device in the place of the standard handle <paramref name="which"/>, handed to a child as that was, which no child is handed any more.</summary>
    private static void Replace(int which, FileAccess access)
    {
        var own = Windows.GetStdHandle(which);
        var nothing = File.OpenHandle(@"\\.\NUL", FileMode.Open, access, FileShare.ReadWrite | FileShare.Inheritable);

        if (!Windows.SetHandleInformation(own, Windows.Inherited, 0) || !Windows.SetStdHandle(which, nothing.DangerousGetHandle()))
        {
            throw new Win32Exception();
        }

        // The process's own from here on, to its end.
        nothing.SetHandleAsInvalid();
    }

    /// <summary>A stream over a copy of the descriptor <paramref name="which"/>, closed in each child.</summary>
    private static FileStream Copy(int which, FileAccess access)
    {
        using var standard = new SafeFileHandle(which, ownsHandle: false);
        var copy = Unix.Dup(standard);

        if (copy < 0)
        {
            throw new Win32Exception();
        }

        return new FileStream(new SafeFileHandle(copy, ownsHandle: true), access, bufferSize: 0);
    }

    /// <summary>Puts the null device in the place of the descriptor <paramref name="which"/>.</summary>
    private static void Place(int which, FileAccess access)
    {
        using var nothing = File.OpenHandle("/dev/null", FileMode.Open, access, FileShare.ReadWrite);

        if (Unix.Dup2(nothing, which) < 0)
        {
            throw new Win32Exception();
        }
    }

    private static class Unix
    {
        /// <summary>.NET's own duplicate of a descriptor, close-on-exec from the start.</summary>
        [DllImport("libSystem.Native", EntryPoint = "SystemNative_Dup", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern nint Dup(SafeFileHandle descriptor);

        [DllImport("libc", EntryPoint = "dup2", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int Dup2(SafeFileHandle from, int to);
    }

    private static class Windows
    {
        public const int StandardInput = -10, StandardOutput = -11;
        public const uint Inherited = 1;

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern nint GetStdHandle(int which);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetStdHandle(int which, nint handle);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetHandleInformation(nint handle, uint mask, uint flags);
    }
}
