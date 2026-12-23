using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// The lines a person types at this process's terminal, one at a time, until their input ends. An interrupt at a Windows
/// console ends the reading under way with no line, as the end of the input does: which of the two it was is what Windows
/// says of that reading, and one an interrupt ended is begun again, so an interrupt is only ever what the command counts it
/// as (<see cref="TerminalSignals"/>) and never the person's input ending.
/// </summary>
/// <remarks>
/// Asked of Windows and never of the interrupts counted: the console ends the reading and tells the process of the interrupt
/// on two threads, and the reading may be back first. And a Windows console is read as Unicode, for only such a reading says
/// which it was - no characters, with ERROR_OPERATION_ABORTED where an interrupt ended it, Ctrl+Z one character of its line
/// as any other - where one through the console's code page says the same of Ctrl+Z as of an interrupt. Elsewhere an
/// interrupt ends no reading: the runtime goes on with one a signal broke into. A redirected input is read as it comes, on
/// any system: no interrupt ends a reading of it, and its end is its end.
/// </remarks>
public sealed class TerminalLines
{
    /// <summary>The character Ctrl+Z is at a Windows console: the first of a line, the end of the input.</summary>
    private const char EndOfInput = '\x1a';

    private readonly Func<string?> _read;
    private readonly Func<bool>? _interrupted;

    /// <param name="read">Reads one line; null where the input ended, or an interrupt ended the reading.</param>
    /// <param name="interrupted">At a Windows console, whether an interrupt ended the reading just done; null anywhere else, where none ends one.</param>
    internal TerminalLines(Func<string?> read, Func<bool>? interrupted)
    {
        _read = read;
        _interrupted = interrupted;
    }

    /// <summary>The lines typed at this process's own terminal, or handed to its redirected input.</summary>
    public static TerminalLines OfThisProcess()
    {
        if (!OperatingSystem.IsWindows() || Console.IsInputRedirected)
        {
            return new TerminalLines(Console.ReadLine, interrupted: null);
        }

        // How this process alone reads the console: no code page of the console's, which outlives it, is changed.
        Console.InputEncoding = Encoding.Unicode;

        return new TerminalLines(Console.ReadLine, AnInterruptEndedIt);
    }

    /// <summary>
    /// The next line, waited for as long as the person takes; null once the input has ended - Ctrl+Z first on a line at a
    /// Windows console, Ctrl+D elsewhere, a redirected input at its end - or can no longer be read.
    /// </summary>
    public string? Next()
    {
        while (true)
        {
            string? line;

            try
            {
                line = _read();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is InvalidOperationException)
            {
                return null;
            }

            if (line is null && _interrupted?.Invoke() == true)
            {
                // Each such reading is one interrupt's: the next waits at the prompt again.
                continue;
            }

            return _interrupted is not null && line is [EndOfInput, ..] ? null : line;
        }
    }

    /// <summary>Whether an interrupt ended the reading of the console this thread did last: what Windows said of it, which the runtime keeps.</summary>
    [SupportedOSPlatform("windows")]
    private static bool AnInterruptEndedIt() => Marshal.GetLastPInvokeError() == Win32Files.OperationAborted;
}
