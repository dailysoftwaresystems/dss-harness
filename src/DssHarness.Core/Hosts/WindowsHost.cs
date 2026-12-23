using System.Collections.Frozen;
using System.Text;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Hosts;

/// <summary>
/// What the Windows machine a WSL distribution runs on tells of itself, asked from inside the distribution: what tells
/// that machine from every other, where this tool keeps this user's own records on it, and what its drive letters stand for.
/// </summary>
public interface IWindowsHost
{
    /// <summary>
    /// What that machine tells, asked once for this process: a later ask answers what the first that was answered told.
    /// </summary>
    /// <param name="cancellationToken">Stops the ask.</param>
    Task<WindowsHostTold> TellAsync(CancellationToken cancellationToken);
}

/// <summary>What the Windows machine a WSL distribution runs on told of itself, or why it told nothing.</summary>
/// <param name="MachineId">
/// What tells that machine from every other: its <c>MachineGuid</c>, the very identifier the harness running on that machine
/// reads for it (<see cref="IHostPlatform.MachineId"/>); <see langword="null"/> where it could not be asked or told none.
/// </param>
/// <param name="StateDirectory">
/// This user's own directory for this tool on that machine, as that machine names it (<see cref="UserState.OnWindows"/>);
/// <see langword="null"/> where it could not be asked or names none.
/// </param>
/// <param name="Why">Why one of the two is not told, where one is not; <see langword="null"/> where both are.</param>
public sealed record WindowsHostTold(string? MachineId, string? StateDirectory, string? Why)
{
    /// <summary>
    /// What each drive letter of that machine is linked to, as this user's programs there are given them - read as the harness
    /// on that machine reads its own (<see cref="SpeltPath"/>), so a letter <c>subst</c> put over a folder or mapped to a share
    /// is the same place to both; <see langword="null"/> where they could not be told (<see cref="LettersWhy"/>).
    /// </summary>
    public IDriveLetters? Letters { get; init; }

    /// <summary>
    /// Why the letters are not told, where they alone are not; <see langword="null"/> where they are, or where the machine
    /// told nothing at all, which <see cref="Why"/> says.
    /// </summary>
    public string? LettersWhy { get; init; }

    /// <summary>This user's profile on that machine, as it names it: <c>C:\Users\u</c>; <see langword="null"/> where it told none.</summary>
    public string? Profile { get; init; }

    /// <summary>The folder that machine keeps this user's roaming application data in; <see langword="null"/> where it told none.</summary>
    public string? RoamingApplicationData { get; init; }
}

/// <summary>
/// The drive letters of a Windows machine, as it told what each is linked to: a folder by its long names, as that machine
/// names a place it walks (<see cref="FileSystem.PathContainment.PlaceOf"/>), for <c>subst</c> keeps a short name it was given.
/// </summary>
/// <param name="devices">What each letter, with its colon, is linked to; a letter it does not hold is linked to nothing.</param>
/// <param name="longer">The same by its long names, for each letter linked to one a name of which may be short, where that machine told it.</param>
public sealed class ToldLetters(IReadOnlyDictionary<string, string> devices, IReadOnlyDictionary<string, string> longer) : IDriveLetters
{
    private readonly FrozenDictionary<string, string> _longer
        = (longer ?? throw new ArgumentNullException(nameof(longer))).ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly FrozenDictionary<string, string> _devices
        = (devices ?? throw new ArgumentNullException(nameof(devices))).ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    /// <exception cref="DirectoryNotFoundException">A name of what it is linked to may be a short one, and that machine told no long name of it.</exception>
    public string? DosDevice(string letter)
        => !_devices.TryGetValue(letter, out var device) || !WindowsNames.HoldsAShortName(device) ? device
            : _longer.GetValueOrDefault(letter)
                ?? throw new DirectoryNotFoundException($"{TreeMachines.UntoldPlace}the drive letter {letter} stands for '{device}' there, a name of which may be a short one, and that machine told no long name of it");
}

/// <summary>
/// Asks the Windows machine a WSL distribution runs on through WSL's interop - the one way a program of the distribution
/// reaches what that machine keeps outside its files: Windows PowerShell, by the name the distribution's <c>PATH</c> finds
/// it under, which WSL appends that machine's own to by default, started as one Windows program with its arguments as a
/// list. What it is handed is the harness's own script, given encoded as PowerShell takes one (<c>-EncodedCommand</c>), so
/// no word of it is read by any shell on the way; and what it answers is each value as base64 of its UTF-8, so no code
/// page of that machine's console reads it.
/// </summary>
/// <remarks>
/// It reads the machine's <c>MachineGuid</c> from the registry's 64-bit view, as <see cref="HostPlatform"/> reads it on
/// that machine, and <see cref="UserState.Variable"/>, <c>LOCALAPPDATA</c> and the local application data folder as a
/// Windows program of this user is given them, read by the rule the harness keeps there (<see cref="UserState.OnWindows"/>);
/// and that user's profile and roaming application data folders, as the system keeps them.
/// What each drive letter is linked to is asked as <see cref="WindowsPlaces"/> asks it there (<c>QueryDosDeviceW</c>), all of
/// them in the one ask, since what one stands for may be spelt by another, and a folder one stands for by its long names too
/// where a name of it may be short (<c>GetLongPathNameW</c>); where that call cannot be made, only the letters
/// are untold, with why.
/// </remarks>
/// <param name="processRunner">Starts the program.</param>
public sealed class WindowsHost(IProcessRunner processRunner) : IWindowsHost
{
    /// <summary>The program asked, as the distribution's <c>PATH</c> finds it.</summary>
    public const string Program = "powershell.exe";

    /// <summary>What the program is asked: each line one value's name, <c>=</c> and the value as base64 of its UTF-8.</summary>
    internal const string Script = """
        $ErrorActionPreference = 'Stop'
        function Told([object] $value) { if ($null -eq $value) { '' } else { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string] $value)) } }
        $key = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64).OpenSubKey('SOFTWARE\Microsoft\Cryptography')
        $guid = if ($null -ne $key) { $key.GetValue('MachineGuid') }
        'machine=' + (Told $guid)
        'given=' + (Told $env:DSSHARNESS_USER_STATE)
        'local=' + (Told $env:LOCALAPPDATA)
        'folder=' + (Told ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)))
        'profile=' + (Told ([Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)))
        'roaming=' + (Told ([Environment]::GetFolderPath([Environment+SpecialFolder]::ApplicationData)))
        try {
            $kernel = Add-Type -PassThru -Namespace DssHarness -Name Kernel -MemberDefinition '[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)] public static extern uint QueryDosDeviceW(string deviceName, System.Text.StringBuilder targetPath, uint maximum); [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)] public static extern uint GetLongPathNameW(string shortPath, System.Text.StringBuilder longPath, uint length);'
            $linked = foreach ($letter in [char[]] (65..90)) {
                $device = New-Object System.Text.StringBuilder 65536
                if ($kernel::QueryDosDeviceW("${letter}:", $device, 65536) -eq 0) { continue }
                "${letter}:=$device"
                if ("$device" -notlike '\??\*~*') { continue }
                $long = New-Object System.Text.StringBuilder 32768
                if ($kernel::GetLongPathNameW('\\?\' + "$device".Substring(4), $long, 32768) -in 1..32767) { "${letter}:>\??\" + "$long".Substring(4) }
            }
            'letters=' + (Told ($linked -join "`n"))
        }
        catch { 'unlettered=' + (Told $_.Exception.Message) }
        """;

    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));

    /// <summary>Lets one ask be made at a time, so those asking at once are told by one.</summary>
    private readonly SemaphoreSlim _asking = new(1, 1);

    private WindowsHostTold? _told;

    /// <summary>The arguments the program is started with: no profile, no prompt, and the script encoded as PowerShell takes one.</summary>
    public static IReadOnlyList<string> Arguments { get; } =
        ["-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(Script))];

    /// <inheritdoc />
    public async Task<WindowsHostTold> TellAsync(CancellationToken cancellationToken)
    {
        if (_told is { } told)
        {
            return told;
        }

        await _asking.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return _told ??= await AskedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _asking.Release();
        }
    }

    /// <summary>What the program, started now, tells.</summary>
    private async Task<WindowsHostTold> AskedAsync(CancellationToken cancellationToken)
    {
        ProcessResult result;

        try
        {
            result = await _processRunner
                .RunAsync(new ProcessRequest { FileName = Program, Arguments = Arguments }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ProgramStartException ex)
        {
            return Untold($"WSL's interop could not start {Program}: {ex.Message.TrimEnd().TrimEnd('.')}");
        }

        return result.ExitCode == 0 && !result.TimedOut
            ? Read(result.StandardOutput)
            : Untold($"{Program}, asked through WSL's interop, {HostProbes.Failure("told nothing", result)}");
    }

    /// <summary>
    /// What the program's answer <paramref name="output"/> tells: each line one value's name, <c>=</c> and its base64; a line
    /// of no such shape, or a value no base64 holds, is told as not read.
    /// </summary>
    /// <param name="output">What the program wrote, its lines ended as Windows ends them or not.</param>
    internal static WindowsHostTold Read(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in output.Split('\n'))
        {
            var text = line.TrimEnd('\r');
            var separator = text.IndexOf('=', StringComparison.Ordinal);

            if (separator <= 0)
            {
                continue;
            }

            try
            {
                values[text[..separator]] = Encoding.UTF8.GetString(Convert.FromBase64String(text[(separator + 1)..]));
            }
            catch (FormatException)
            {
                return Untold($"{Program}, asked through WSL's interop, answered '{text}', which holds no value this build reads");
            }
        }

        var machine = values.GetValueOrDefault("machine")?.Trim() is { Length: > 0 } id ? id : null;
        var (directory, why) = UserState.OnWindows(values.GetValueOrDefault("given"), values.GetValueOrDefault("local"), values.GetValueOrDefault("folder"));

        return new WindowsHostTold(
            machine,
            directory,
            machine is null
                ? $"{Program}, asked through WSL's interop, told no MachineGuid of the Windows machine"
                : why is null ? null : $"{Program}, asked through WSL's interop, says {why}")
        {
            Profile = values.GetValueOrDefault("profile") is { Length: > 0 } profile ? profile : null,
            RoamingApplicationData = values.GetValueOrDefault("roaming") is { Length: > 0 } roaming ? roaming : null,
            Letters = Linked(values.GetValueOrDefault("letters")),
            LettersWhy = string.IsNullOrEmpty(values.GetValueOrDefault("letters"))
                ? $"{Program}, asked through WSL's interop, told nothing of what the drive letters of the Windows machine stand for"
                    + (values.GetValueOrDefault("unlettered")?.Trim().TrimEnd('.') is { Length: > 0 } unlettered ? $": {unlettered}" : string.Empty)
                : null,
        };
    }

    /// <summary>
    /// What each letter is linked to, as the program's answer <paramref name="letters"/> says it: a line each, the letter with
    /// its colon, <c>=</c> and its device, and one more, <c>&gt;</c> in place of the <c>=</c>, for a device told by its long names; null where it says none, for the machine has a drive of its own at least.
    /// </summary>
    private static ToldLetters? Linked(string? letters)
        => string.IsNullOrEmpty(letters)
            ? null
            : new ToldLetters(Marked(letters, '='), Marked(letters, '>'));

    /// <summary>What each line of <paramref name="letters"/> with <paramref name="mark"/> after its letter and colon says.</summary>
    private static Dictionary<string, string> Marked(string letters, char mark)
        => letters.Split('\n').Where(line => line.Length > 3 && line[2] == mark).ToDictionary(line => line[..2], line => line[3..], StringComparer.OrdinalIgnoreCase);

    private static WindowsHostTold Untold(string why) => new(null, null, why);
}
