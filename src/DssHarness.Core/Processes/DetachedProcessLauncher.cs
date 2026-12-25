using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Processes;

/// <summary>Starts this tool again as a process of its own, which goes on after the one starting it has ended.</summary>
public interface IDetachedProcessLauncher
{
    /// <summary>
    /// Starts this tool with <paramref name="arguments"/>, detached: never waited for, reading nothing of this process's and
    /// writing nothing of it - its standard error a stream of its own, which this process reads for as long as it holds
    /// what is answered, so it can tell how the process ended (<see cref="DetachedProcess"/>).
    /// </summary>
    /// <param name="arguments">Its command line.</param>
    /// <returns>The process started: the caller's to let go of once it reads no more of it.</returns>
    /// <exception cref="ProgramStartException">It could not be started.</exception>
    DetachedProcess StartSelf(IReadOnlyList<string> arguments);
}

/// <inheritdoc cref="IDetachedProcessLauncher"/>
/// <remarks>
/// <para>
/// The one process this tool starts and does not wait for. Its standard streams are its own, never this
/// process's: the connection a host serves a request over ends when every holder of its streams has closed
/// them, and a child holding them would keep the machine that asked waiting for as long as the child ran.
/// A command run over ssh has no terminal, so nothing is hung up on the child as the connection ends; on a
/// Windows host OpenSSH may still end the processes of a session with it.
/// On Windows a child started with streams of its own still inherits every handle this process lets be
/// inherited, this process's standard streams among them, so there it is started inheriting its standard
/// error alone, named as the one handle it may inherit.
/// </para>
/// <para>
/// Its standard error is read here for as long as what is answered is held, so the process that started it can tell
/// how it ended - its exit code and the last line it said - and let go of once it is not: what the process writes
/// after that, or once this process has ended, goes nowhere, which never fails it. On Windows the processes it starts in
/// turn inherit its handles, its standard error among them, and may hold that stream open long after it ended, so there
/// its end is read up to a line of this process's own, written once it has ended, never up to the stream's close.
/// </para>
/// </remarks>
public sealed class DetachedProcessLauncher : IDetachedProcessLauncher
{
    /// <summary>A console of its own, with no window.</summary>
    private const uint CreateNoWindow = 0x08000000;

    /// <summary>A process group of its own, which an interruption typed where it was started does not reach.</summary>
    private const uint CreateNewProcessGroup = 0x00000200;

    /// <summary>EXTENDED_STARTUPINFO_PRESENT: the start names what the process may inherit.</summary>
    private const uint ExtendedStartupInfoPresent = 0x00080000;

    /// <summary>STARTF_USESTDHANDLES: the standard streams are the handles the start names.</summary>
    private const int UseStandardHandles = 0x00000100;

    /// <summary>PROC_THREAD_ATTRIBUTE_HANDLE_LIST: the handles a process started may inherit, and no other.</summary>
    private const int HandleList = 0x00020002;

    /// <summary>DUPLICATE_SAME_ACCESS.</summary>
    private const uint SameAccess = 0x2;

    public DetachedProcess StartSelf(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var (program, prefix) = Self();

        return Start(program, [.. prefix, .. arguments]);
    }

    /// <summary>
    /// Starts <paramref name="program"/> with <paramref name="arguments"/>, detached, as <see cref="StartSelf"/> starts this
    /// tool: the program is the one difference.
    /// </summary>
    /// <returns>The process started.</returns>
    /// <exception cref="ProgramStartException">It could not be started.</exception>
    internal static DetachedProcess Start(string program, IReadOnlyList<string> arguments)
    {
        if (OperatingSystem.IsWindows())
        {
            return StartInheritingNothing(program, arguments);
        }

        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,

            // Somewhere that stays: the directory a request was served in can be a copy removed later.
            WorkingDirectory = AppContext.BaseDirectory,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        Process process;

        try
        {
            process = Process.Start(start)
                ?? throw new ProgramStartException(program, $"'{program}' did not start.");
        }
        catch (Win32Exception ex)
        {
            throw new ProgramStartException(program, $"'{program}' could not be started: {ReportText.Sentence(ex.Message)}", ex);
        }

        // Its input ends at once: it reads none. Nor is its output read: what it writes there goes nowhere.
        process.StandardInput.Close();
        process.StandardOutput.Close();

        var letGo = new CancellationTokenSource();

        return new DetachedProcess(process.Id, EndOfAsync(process.StandardError, process, letGo.Token), new LetGo(letGo, process));
    }

    /// <summary>
    /// The program that is this tool, and what it is given before its own command line: nothing for the tool's
    /// own executable, and the tool's assembly for a runtime hosting it, as a build from source runs.
    /// </summary>
    internal static (string Program, IReadOnlyList<string> Prefix) Self()
    {
        var program = Environment.ProcessPath ?? throw new ProgramStartException("dssharness", "this process does not know the program it runs as.");

        return string.Equals(Path.GetFileNameWithoutExtension(program), "dotnet", StringComparison.OrdinalIgnoreCase)
            && Assembly.GetEntryAssembly()?.Location is { Length: > 0 } assembly
            ? (program, ["exec", assembly])
            : (program, []);
    }

    /// <summary>
    /// <paramref name="arguments"/> written as a Windows command line, from which the program started reads each back
    /// as it is: quoted where it is empty or holds white space or a quote, with each quote, and the backslashes
    /// before it or before the closing quote, escaped.
    /// </summary>
    internal static string CommandLine(IEnumerable<string> arguments)
    {
        var commandLine = new StringBuilder();

        foreach (var argument in arguments)
        {
            if (commandLine.Length > 0)
            {
                commandLine.Append(' ');
            }

            if (argument.Length > 0 && !argument.Any(character => char.IsWhiteSpace(character) || character == '"'))
            {
                commandLine.Append(argument);
                continue;
            }

            commandLine.Append('"');
            var backslashes = 0;

            foreach (var character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }

                commandLine.Append('\\', character == '"' ? (backslashes * 2) + 1 : backslashes).Append(character);
                backslashes = 0;
            }

            commandLine.Append('\\', backslashes * 2).Append('"');
        }

        return commandLine.ToString();
    }

    /// <summary>
    /// How <paramref name="process"/>, started here off Windows, ended: the last line it wrote on its standard error,
    /// <paramref name="error"/>, read to the stream's close - which only it holds, the processes it starts being given
    /// streams of their own or none of its - and its exit code once it has ended; or nothing, where it was let go of first.
    /// Its lines are cut by the one reading of a detached process's standard error (<see cref="DetachedErrorLines"/>).
    /// </summary>
    /// <param name="error">Its standard error.</param>
    /// <param name="process">The process.</param>
    /// <param name="letGo">Cancelled once it is let go of.</param>
    internal static async Task<DetachedEnd> EndOfAsync(StreamReader error, Process process, CancellationToken letGo)
    {
        var said = new DetachedErrorLines();
        var chunk = new char[4096];

        try
        {
            try
            {
                int read;

                while ((read = await error.ReadAsync(chunk.AsMemory(), letGo).ConfigureAwait(false)) > 0)
                {
                    said.Add(chunk.AsSpan(0, read));
                }

                said.End();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) && !letGo.IsCancellationRequested)
            {
                // Its standard error failed under the reading, or the system aborted it: what was read of it is all it is told by.
            }

            await process.WaitForExitAsync(letGo).ConfigureAwait(false);

            return new DetachedEnd(process.ExitCode, said.Said);
        }
        catch (Exception ex) when (letGo.IsCancellationRequested && (KnownCauses.FileFailure(ex) || ex is InvalidOperationException))
        {
            // Let go of as it was read: nothing more of it is read, nor of how it ends.
            throw new OperationCanceledException(letGo);
        }
    }

    /// <summary>
    /// Starts <paramref name="program"/> with <paramref name="arguments"/>, inheriting no handle of this process's but its
    /// standard error, a stream this process reads, in a console of its own with no window, and in the same place a
    /// start elsewhere gives it.
    /// </summary>
    /// <returns>The process started.</returns>
    [SupportedOSPlatform("windows")]
    private static DetachedProcess StartInheritingNothing(string program, IReadOnlyList<string> arguments)
    {
        // A path holds no quote, so the program's name is quoted as it is: it is read back by other rules than the
        // arguments after it.
        var commandLine = BatchFiles.CommandLine(program, arguments);

        // Its standard error, read here; the writer this process keeps of it says where what the process wrote ends.
        if (!CreatePipe(out var read, out var write, IntPtr.Zero, 0))
        {
            throw NotStarted(program);
        }

        ProcessInformation started;

        try
        {
            started = CreateWithStandardError(program, commandLine, write);
        }
        catch
        {
            read.Dispose();
            write.Dispose();
            throw;
        }

        // Its first thread is never waited for: let go of at once.
        new SafeWaitHandle(started.Thread, ownsHandle: true).Dispose();

        return WindowsEnd.Read(started.ProcessId, new SafeWaitHandle(started.Process, ownsHandle: true), read, write);
    }

    /// <summary>
    /// Creates the process, its standard error a writer of <paramref name="error"/>'s made for it alone: the one handle it
    /// inherits, named so (<see cref="HandleList"/>), and inheritable only while it is created.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static ProcessInformation CreateWithStandardError(string program, string commandLine, SafeFileHandle error)
    {
        var current = GetCurrentProcess();

        if (!DuplicateHandle(current, error, current, out var inherited, 0, inheritHandle: true, SameAccess))
        {
            throw NotStarted(program);
        }

        using (inherited)
        {
            nint size = 0;
            _ = InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            var attributes = Marshal.AllocHGlobal(size);
            var handles = Marshal.AllocHGlobal(IntPtr.Size);
            var initialized = false;

            try
            {
                Marshal.WriteIntPtr(handles, inherited.DangerousGetHandle());

                if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref size))
                {
                    throw NotStarted(program);
                }

                initialized = true;

                if (!UpdateProcThreadAttribute(attributes, 0, HandleList, handles, IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                {
                    throw NotStarted(program);
                }

                var startup = new StartupInfoEx
                {
                    StartupInfo = new StartupInfo
                    {
                        Size = Marshal.SizeOf<StartupInfoEx>(),
                        Flags = UseStandardHandles,
                        StandardError = inherited.DangerousGetHandle(),
                    },
                    AttributeList = attributes,
                };

                if (!CreateProcessW(
                        program,
                        [.. commandLine, '\0'],
                        IntPtr.Zero,
                        IntPtr.Zero,
                        inheritHandles: true,
                        CreateNoWindow | CreateNewProcessGroup | ExtendedStartupInfoPresent,
                        IntPtr.Zero,
                        AppContext.BaseDirectory,
                        ref startup,
                        out var started))
                {
                    throw NotStarted(program);
                }

                return started;
            }
            finally
            {
                if (initialized)
                {
                    DeleteProcThreadAttributeList(attributes);
                }

                Marshal.FreeHGlobal(handles);
                Marshal.FreeHGlobal(attributes);
            }
        }
    }

    /// <summary>That <paramref name="program"/> could not be started, by the failure the last call of Windows' met.</summary>
    [SupportedOSPlatform("windows")]
    private static ProgramStartException NotStarted(string program)
    {
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        return new ProgramStartException(program, $"'{program}' could not be started: {ReportText.Sentence(error.Message)}", error);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(
        string applicationName,
        char[] commandLine,
        IntPtr processAttributes,
        IntPtr threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint creationFlags,
        IntPtr environment,
        string currentDirectory,
        ref StartupInfoEx startupInfo,
        out ProcessInformation processInformation);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreatePipe(out SafeFileHandle readPipe, out SafeFileHandle writePipe, IntPtr attributes, int size);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateHandle(
        IntPtr sourceProcess,
        SafeFileHandle source,
        IntPtr targetProcess,
        out SafeFileHandle target,
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint options);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr attributeList, int attributeCount, int flags, ref nint size);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateProcThreadAttribute(IntPtr attributeList, uint flags, nint attribute, IntPtr value, nint size, IntPtr previousValue, IntPtr returnSize);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void DeleteProcThreadAttributeList(IntPtr attributeList);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeWaitHandle process, out uint exitCode);

#pragma warning disable CS0649 // Read and written by Windows, through the call, which the compiler does not see.

    /// <summary>STARTUPINFOW: nothing asked of the new process's window, its standard error the one stream named.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public IntPtr Reserved;
        public IntPtr Desktop;
        public IntPtr Title;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int Columns;
        public int Rows;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short ReservedSize;
        public IntPtr ReservedBytes;
        public IntPtr StandardInput;
        public IntPtr StandardOutput;
        public IntPtr StandardError;
    }

    /// <summary>STARTUPINFOEXW: the start, and what the new process may inherit.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public IntPtr AttributeList;
    }

    /// <summary>PROCESS_INFORMATION: the new process and its first thread.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

#pragma warning restore CS0649

    /// <summary>Lets go of a process started off Windows: its standard error no longer read, nor its end waited for.</summary>
    private sealed class LetGo(CancellationTokenSource letGo, Process process) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 1)
            {
                return;
            }

            letGo.Cancel();
            process.Dispose();
            letGo.Dispose();
        }
    }

    /// <summary>
    /// What reads a detached process's end on Windows: its standard error, read on a thread of its own up to the line this
    /// process writes there once the process has ended - the mark, which nothing else writes - and its exit code.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private sealed class WindowsEnd : IDisposable
    {
        private readonly string _mark = Guid.NewGuid().ToString("N");
        private readonly TaskCompletionSource<int> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Exited _process;
        private readonly FileStream _writer;
        private readonly RegisteredWaitHandle _watch;

        /// <summary>Holds the mark's one writing, and the reading of the exit code, against the letting go.</summary>
        private readonly Lock _gate = new();

        // Under _gate: whether the mark was written; whether this was let go of.
        private bool _marked;
        private bool _letGo;

        private WindowsEnd(SafeWaitHandle process, SafeFileHandle writer)
        {
            _process = new Exited(process);
            _writer = new FileStream(writer, FileAccess.Write, bufferSize: 0);
            _watch = ThreadPool.RegisterWaitForSingleObject(_process, (_, _) => OnExit(), null, Timeout.Infinite, executeOnlyOnce: true);
        }

        /// <summary>Begins reading the end of the process <paramref name="processId"/> names, started here.</summary>
        /// <param name="processId">Its id.</param>
        /// <param name="process">It, as its start answered it: this reader's to close.</param>
        /// <param name="read">Where its standard error is read: this reader's to close.</param>
        /// <param name="write">This process's own writer of its standard error, which writes the mark: this reader's to close.</param>
        public static DetachedProcess Read(int processId, SafeWaitHandle process, SafeFileHandle read, SafeFileHandle write)
        {
            var end = new WindowsEnd(process, write);
            var said = Task.Factory.StartNew(() => end.LastLine(read), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            return new DetachedProcess(processId, EndOfAsync(end._exited.Task, said), end);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                // The reader reads no further than the mark, so it ends now, and lets go of the stream it reads.
                _letGo = true;
                Mark();
            }

            _watch.Unregister(null);
            _process.Dispose();
            _writer.Dispose();
        }

        /// <summary>Its end, once both are read: its exit code, and the last line it said.</summary>
        private static async Task<DetachedEnd> EndOfAsync(Task<int> exited, Task<string?> said)
            => new(await exited.ConfigureAwait(false), await said.ConfigureAwait(false));

        /// <summary>The process has ended: its exit code read, and the mark written after all it wrote.</summary>
        private void OnExit()
        {
            lock (_gate)
            {
                if (_letGo)
                {
                    return;
                }

                if (GetExitCodeProcess(_process.SafeWaitHandle, out var code))
                {
                    _exited.TrySetResult(unchecked((int)code));
                }
                else
                {
                    _exited.TrySetException(new Win32Exception(Marshal.GetLastPInvokeError()));
                }

                Mark();
            }
        }

        /// <summary>Writes the mark, once, on a line of its own - after a last line the process left unended too. Under <see cref="_gate"/>.</summary>
        private void Mark()
        {
            if (_marked)
            {
                return;
            }

            _marked = true;
            DetachedErrorLines.Mark(_writer, _mark);
        }

        /// <summary>
        /// Reads <paramref name="read"/>, the process's standard error, up to the mark: the last line it said, cut by the one
        /// reading of a detached process's standard error (<see cref="DetachedErrorLines"/>).
        /// </summary>
        private string? LastLine(SafeFileHandle read) => DetachedErrorLines.LastLine(new FileStream(read, FileAccess.Read, bufferSize: 0), _mark);

        /// <summary>The process, waited on as a handle that is signalled once it has ended.</summary>
        private sealed class Exited : WaitHandle
        {
            public Exited(SafeWaitHandle process) => SafeWaitHandle = process;
        }
    }
}
