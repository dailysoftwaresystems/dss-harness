using System.Globalization;
using System.Text;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Hosts;

/// <summary>
/// The processes of one program on a Windows machine reached over a connection, each with its command line and whether the
/// user asking runs it. Asked through Windows PowerShell, which every Windows holds, since nothing of this tool that could read
/// them in place is there yet, or is of another version; the script goes encoded, so no layer of quoting changes it.
/// </summary>
internal static class WindowsHostProcesses
{
    /// <summary>The program that is asked.</summary>
    public const string Program = "powershell";

    /// <summary>What parts a line's fields: a character no command line holds.</summary>
    private const char Between = (char)31;

    /// <summary>What <see cref="Program"/> is asked for the processes of <paramref name="image"/>, whose answer <see cref="Read"/> reads.</summary>
    /// <param name="image">The program's file name, its extension with it.</param>
    public static IReadOnlyList<string> Asking(string image)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(image);

        var script = $$"""
            $s = [char]31
            $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
            Get-CimInstance Win32_Process -Filter "Name='{{image}}'" | ForEach-Object {
                $owner = $null
                try { $owner = (Invoke-CimMethod -InputObject $_ -MethodName GetOwnerSid -ErrorAction Stop).Sid } catch { }
                $line = $_.CommandLine
                if ($line) { $line = $line -replace '[\r\n]+', ' ' } else { $line = '' }
                [string]::Join($s, @([string]$_.ProcessId, $(if ($owner -eq $me) { 'own' } else { 'other' }), $line))
            }
            """;

        return Encoded(script);
    }

    /// <summary>What <see cref="Program"/> is given to run <paramref name="script"/>, encoded, so no layer of quoting changes it.</summary>
    /// <param name="script">The script.</param>
    public static IReadOnlyList<string> Encoded(string script) => ["-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script))];

    /// <summary>The processes <paramref name="answer"/> tells, and whether the user who asked runs each: not where Windows would not say whose it is.</summary>
    /// <param name="answer">What the program printed.</param>
    public static IReadOnlyList<(SampledProcess Process, bool Own)> Read(string answer)
        => [.. LineSplitter.LinesOf(answer)
            .Select(line => line.Split(Between))
            .Where(fields => fields.Length == 3 && int.TryParse(fields[0], CultureInfo.InvariantCulture, out _))
            .Select(fields => (
                new SampledProcess(
                    int.Parse(fields[0], CultureInfo.InvariantCulture),
                    null,
                    ToolPackage.Command,
                    null,
                    fields[2].Trim() is { Length: > 0 } line ? line : null),
                fields[1] == "own"))];
}
