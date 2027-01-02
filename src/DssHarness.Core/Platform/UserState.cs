using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;

namespace DssHarness.Core.Platform;

/// <summary>
/// Where this tool keeps what is one per user of a machine, whichever repositories and worktrees reach it: the hold
/// that keeps the machine awake between commands, the heavy legs admitted onto it, the set-ups its legs hold - and the
/// isolation's own directory, which holds the caches and the temporary directories of what runs inside it.
/// </summary>
/// <remarks>
/// Among this user's own application data, never in a directory other users can write: whoever could write there
/// could hold a machine awake, or keep every other user's legs waiting. A process that can name no such directory -
/// given no home, as a program started under an id no account has - keeps nothing there, and is told why, rather than
/// being sent to the directory every user shares. <see cref="Variable"/> moves all of it at once to a directory the user
/// names, and reads as nothing but this tool's: the home, the user data and the user cache are every program's, and
/// moving one of them to move this tool's state would move what every other program keeps there with it.
/// <para>
/// A record's reader refuses a member it does not know, so a build handed to a machine beside the release there
/// (<see cref="Hosts.OwnBuildHandOver"/>) would, by one record written newer, stop every heavy leg of that release. So it keeps its records in a
/// place of its own (<see cref="Own"/>), and shares what every build is made to read: the settings a person wrote, the holds on hosts' copies
/// and the journal of held runs, by which two builds stay out of one copy.
/// </para>
/// </remarks>
public static class UserState
{
    /// <summary>
    /// Where this process's build keeps its records, where it was handed to this machine (<see cref="Hosts.OwnBuildPlace.RecordsOf"/>), whatever <see cref="Variable"/>
    /// names; <see langword="null"/> for any other, whose records are in <see cref="Directory"/>.
    /// </summary>
    public static string? Own { get; } = Hosts.OwnBuildPlace.RecordsOf(System.Reflection.Assembly.GetEntryAssembly()?.Location);

    /// <summary>
    /// What stands for the account's isolation directory for this process's build, where it is one on trial (<see cref="Hosts.OwnBuildPlace.TrialAccountOf"/>);
    /// <see langword="null"/> for any other, whose is the account's (<see cref="AccountIsolationDirectory"/>).
    /// </summary>
    internal static string? Trial { get; } = Hosts.OwnBuildPlace.TrialAccountOf(System.Reflection.Assembly.GetEntryAssembly()?.Location);

    /// <summary>
    /// The program, its arguments and what it is given on its standard input that print this user's file
    /// <paramref name="name"/> on another machine, from the directory <see cref="Directory"/> names there: what a command that
    /// reads one over a connection runs, so the place has this one owner. It prints nothing where the file is not there. No
    /// word of it needs quoting, which a line sent through a host's shell has none of: a script goes encoded, or on standard
    /// input.
    /// </summary>
    /// <param name="name">The file's name, of letters, digits, dots and dashes.</param>
    /// <param name="windows">Whether that machine is Windows.</param>
    internal static (string Program, IReadOnlyList<string> Arguments, string Input) Printing(string name, bool windows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (windows)
        {
            var script = $"$d = $env:{Variable}; if (-not $d) {{ $a = $env:LOCALAPPDATA; if (-not $a) {{ $a = [Environment]::GetFolderPath('LocalApplicationData') }}; $d = Join-Path $a '{ToolPackage.Command}' }}; "
                + $"$f = Join-Path $d '{name}'; if (Test-Path -LiteralPath $f) {{ [IO.File]::ReadAllText($f) }}";

            return (WindowsHostProcesses.Program, WindowsHostProcesses.Encoded(script), string.Empty);
        }

        return ("sh", ["-s"],
            $"d=\"${Variable}\"; if [ -z \"$d\" ]; then if [ \"$(uname -s)\" = Darwin ]; then d=\"$HOME/Library/Application Support/{ToolPackage.Command}\"; "
                + $"else d=\"${{XDG_DATA_HOME:-$HOME/.local/share}}/{ToolPackage.Command}\"; fi; fi; if [ -f \"$d/{name}\" ]; then cat \"$d/{name}\"; fi\n");
    }

    /// <summary>
    /// The variable of this tool's own that names the directory it keeps its per-user state in, as a fully qualified path,
    /// in place of the system's default: read first, on every system, by <see cref="Directory"/> and
    /// <see cref="IsolationDirectory"/> alike. Set to nothing, it counts as unset on every system, as the XDG variables'
    /// empty values do - a shell's <c>export</c> of a variable that holds nothing gives it so.
    /// Set to anything else that is not a fully qualified path, it names no directory, and is refused for it
    /// (<see cref="VariableNamesNoDirectoryException"/>) by every reader of this tool's per-user state rather than read as
    /// the default, which is the very place its setter meant to leave.
    /// </summary>
    public const string Variable = "DSSHARNESS_USER_STATE";

    /// <summary>
    /// The folder below this tool's directory for its user that sign-ins of other machines are kept in, one to a machine: hidden from all isolated
    /// work, and from every agent's file tools (<see cref="Agents.Isolation.KeptSignIns"/>).
    /// </summary>
    public const string SignInsDirectoryName = "hosts";

    /// <summary>The name of the isolation's own directory, under the directory <see cref="Variable"/> names or the user's cache directory.</summary>
    public const string IsolationDirectoryName = "dssharness-isolation";

    /// <summary>
    /// This user's own directory for this tool: the directory <see cref="Variable"/> names, where it names one, else below
    /// the home directory this process was given. Every file and folder below it that a command of this tool keeps is
    /// <see cref="File"/>'s to name, and this names the place they share.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">
    /// No directory of this user's own could be named: a <see cref="VariableNamesNoDirectoryException"/> where
    /// <see cref="Variable"/> names none.
    /// </exception>
    public static string Directory => DirectoryOf(Environment.GetEnvironmentVariable);

    /// <summary>
    /// This user's own directory for this tool, <see cref="Variable"/> read from <paramref name="environment"/>: the
    /// directory it names, where it names one, else below the home directory this process was given.
    /// </summary>
    /// <param name="environment">Reads the variable.</param>
    /// <exception cref="DirectoryNotFoundException">
    /// No directory of this user's own could be named: a <see cref="VariableNamesNoDirectoryException"/> where
    /// <see cref="Variable"/> names none.
    /// </exception>
    internal static string DirectoryOf(Func<string, string?> environment)
        => Given(environment) ?? Path.Combine(ApplicationData(), ToolPackage.Command);

    /// <summary>
    /// The isolation's own directory of this process on this machine, which holds the caches of what runs inside it, each
    /// launch's temporary directory and the directories a leg's work starts what runs outside it from: under the directory
    /// <see cref="Variable"/> names, where it names one, on every system; else on Windows in the home itself
    /// (<c>.dssharness-isolation</c>), for Windows lets nothing inside its process container write below <c>AppData</c>, a
    /// place it is granted there or not - measured on 10.0.26300, but for Temp and Packages - and elsewhere under the user's
    /// cache directory: <c>XDG_CACHE_HOME</c> where it names one whole, else the home's own cache directory, macOS's the Library's. What every
    /// process of the account must share - the lock of every mirror's place and the record of what each launch's work
    /// writes - is kept in the account's instead (<see cref="AccountIsolationDirectory"/>), which no variable moves.
    /// </summary>
    /// <param name="home">The user's home.</param>
    /// <param name="platform">This machine's system.</param>
    /// <param name="environment">Reads this process's environment.</param>
    /// <exception cref="VariableNamesNoDirectoryException"><see cref="Variable"/> names no directory.</exception>
    public static string IsolationDirectory(string home, PlatformId platform, Func<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(home);
        ArgumentNullException.ThrowIfNull(environment);

        if (Given(environment) is { } given)
        {
            return Path.Combine(given, IsolationDirectoryName);
        }

        if (platform == PlatformId.Windows)
        {
            return Path.Combine(home, "." + IsolationDirectoryName);
        }

        var named = environment("XDG_CACHE_HOME");

        return Path.Combine(named is { Length: > 0 } && Path.IsPathFullyQualified(named) ? named : CacheBelow(home, platform), IsolationDirectoryName);
    }

    /// <summary>
    /// The isolation's own directory as the account this process runs as places it, which no variable moves: in the cache
    /// directory each system keeps below a home by default - <c>AppData\Local</c> on Windows, <c>Library/Caches</c> on
    /// macOS, <c>.cache</c> elsewhere - of the account's home as the system keeps it (<see cref="IHostPlatform.AccountHome"/>),
    /// never <see cref="Variable"/>, <c>XDG_CACHE_HOME</c>, <c>LOCALAPPDATA</c> or <c>HOME</c>, which each process is given
    /// its own of. Every process of the account finds the same one, whatever environment it was started with, so what they
    /// must share is kept in it: the lock of every mirror's place and the record of what each launch's work writes
    /// (<see cref="Git.GitWorkRecords"/>), which nothing inside writes. On Linux and macOS it is <see cref="IsolationDirectory"/> where no variable moves that one.
    /// <see langword="null"/> where the system keeps no home for the account. A build on trial, which shares no tree with the installed one, has one of
    /// its own in its folder instead (<see cref="Trial"/>): neither reads what the other's launches pin, and neither's records stop the other.
    /// </summary>
    /// <param name="host">This machine: the account's home and its system.</param>
    public static string? AccountIsolationDirectory(IHostPlatform host) => Trial ?? AccountsOwn(host);

    /// <summary>The account's own isolation directory, which a build on trial keeps nothing in and hides from what it launches all the same (<see cref="AccountIsolationDirectory"/>).</summary>
    /// <param name="host">This machine: the account's home and its system.</param>
    internal static string? AccountsOwn(IHostPlatform host)
    {
        ArgumentNullException.ThrowIfNull(host);

        return host.AccountHome is { } home && Path.IsPathFullyQualified(home)
            ? Path.Combine(CacheBelow(home, host.Current), IsolationDirectoryName)
            : null;
    }

    /// <summary>
    /// Whether <paramref name="directory"/> is where Windows lets nothing inside its process container write, granted there or
    /// not: below <c>AppData</c> in the home, but for <c>Local\Temp</c> and <c>Local\Packages</c>.
    /// </summary>
    /// <param name="home">The user's home.</param>
    /// <param name="directory">The directory, whole.</param>
    internal static bool IsBelowAppData(string home, string directory)
    {
        var data = Path.Combine(home, "AppData");

        return Below(data) && !Below(Path.Combine(data, "Local", "Temp")) && !Below(Path.Combine(data, "Local", "Packages"));

        bool Below(string place) => directory.StartsWith(place + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The cache directory <paramref name="platform"/> keeps below the home <paramref name="home"/> by default.</summary>
    private static string CacheBelow(string home, PlatformId platform) => platform switch
    {
        PlatformId.Windows => Path.Combine(home, "AppData", "Local"),
        PlatformId.MacOs => Path.Combine(home, "Library", "Caches"),
        _ => Path.Combine(home, ".cache"),
    };

    /// <summary>The file <paramref name="name"/> among this build's records: in this user's own directory for this tool, or in <see cref="Own"/>.</summary>
    /// <param name="name">The file's name.</param>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string File(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return Path.Combine(Own ?? Directory, name);
    }

    /// <summary>
    /// The record <paramref name="prefix"/> keeps of <paramref name="platform"/>'s machine, for the user running this
    /// process (<see cref="MachineFileName"/>). Where the machine can be told only by its name, that is said under
    /// <paramref name="command"/>, with why: a command started after the name changes keeps a record of its own.
    /// </summary>
    /// <param name="platform">Tells this machine from every other.</param>
    /// <param name="output">Says the record is named by the machine's name, where it is.</param>
    /// <param name="command">What the line saying so is said under.</param>
    /// <param name="prefix">What the record's file name begins with.</param>
    /// <param name="what">What the record holds, as the line names it: <c>heavy legs</c>.</param>
    /// <param name="besideTheOld">What a command keeping a record of its own then does beside the old one.</param>
    /// <param name="everyBuilds">Whether every build on this machine reads the one record, a build handed to it among them (<see cref="Own"/>).</param>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string MachineFile(IHostPlatform platform, IHarnessOutput output, string command, string prefix, string what, string besideTheOld, bool everyBuilds = false)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(output);

        var machine = platform.MachineId;

        if (machine.ByName is { } why)
        {
            output.Info(
                command,
                $"This machine's {what} are recorded under its name, '{machine.Id}', since {why}; a command started after "
                + $"that name changes keeps a record of its own, and {besideTheOld}.");
        }

        var name = MachineFileName(prefix, machine.Id);

        return everyBuilds ? Path.Combine(Directory, name) : File(name);
    }

    /// <summary>The file name of the record <paramref name="prefix"/> keeps of the machine <paramref name="machineId"/> tells apart.</summary>
    /// <param name="prefix">What the record's file name begins with.</param>
    /// <param name="machineId">What tells the machine from every other.</param>
    public static string MachineFileName(string prefix, string machineId) => $"{prefix}-{FileNames.SafeFor(machineId)}.json";

    /// <summary>
    /// The directory <see cref="Variable"/> names in <paramref name="environment"/>; null where it is not set, or set to
    /// nothing, which counts as unset.
    /// </summary>
    /// <param name="environment">Reads the variable.</param>
    /// <exception cref="VariableNamesNoDirectoryException">It is set to a path that is not fully qualified.</exception>
    private static string? Given(Func<string, string?> environment)
        => environment(Variable) switch
        {
            null or "" => null,
            var given when Path.IsPathFullyQualified(given) => given,
            var given => throw new VariableNamesNoDirectoryException(given),
        };

    /// <summary>This user's own application data directory, below the home directory this process was given.</summary>
    /// <remarks>
    /// macOS's lookup of it asks the system for the account's home rather than reading <c>HOME</c>, which every
    /// other path a process there derives honors; its place below that home is the same. Windows's lookup asks the
    /// system for the account's folder, which no environment moves, so the <c>LOCALAPPDATA</c> the process was given comes
    /// first: it names that same folder unless the process was given another.
    /// </remarks>
    private static string ApplicationData()
    {
        if (OperatingSystem.IsMacOS()
            && Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify) is { Length: > 0 } home)
        {
            return Path.Combine(home, "Library", "Application Support");
        }

        var own = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);

        return (OperatingSystem.IsWindows() ? WindowsApplicationData(Environment.GetEnvironmentVariable("LOCALAPPDATA"), own) : own) is { Length: > 0 } data
            ? data
            : throw new DirectoryNotFoundException(
                "no directory of this user's own application data could be named: the process was given no home, and the "
                + "system has none for its account");
    }

    /// <summary>
    /// This user's own application data directory on Windows, as that machine names it: <c>LOCALAPPDATA</c> where it names
    /// one whole, else the folder Windows keeps for it - its known folder, which no variable moves. The one rule of it, read
    /// on Windows itself and for a place of that machine read from elsewhere (<see cref="OnWindows"/>).
    /// </summary>
    /// <param name="given">What <c>LOCALAPPDATA</c> holds, or <see langword="null"/> where it is not set.</param>
    /// <param name="folder">The folder Windows keeps for it, or <see langword="null"/> or empty where it names none.</param>
    private static string? WindowsApplicationData(string? given, string? folder)
        => given is { Length: > 0 } && PlatformPaths.IsWindowsAbsolute(given) ? given : folder is { Length: > 0 } ? folder : null;

    /// <summary>
    /// This user's own directory for this tool on a Windows machine, as that machine names it, from what a program of this
    /// user there is given: the rule <see cref="DirectoryOf"/> keeps there, read for a place of that machine from elsewhere -
    /// a WSL distribution of it (<see cref="Hosts.WindowsHost"/>). The directory <see cref="Variable"/> names, where it names
    /// one; else this tool's directory below the application data <see cref="WindowsApplicationData"/> names. None, with
    /// why, where the variable names no fully qualified path - which Windows refuses as well - or nothing is named.
    /// </summary>
    /// <param name="given">What <see cref="Variable"/> holds there, or <see langword="null"/> where it is not set.</param>
    /// <param name="localApplicationData">What <c>LOCALAPPDATA</c> holds there, or <see langword="null"/> where it is not set.</param>
    /// <param name="folder">The folder Windows keeps for it there, or <see langword="null"/> or empty where it names none.</param>
    public static (string? Directory, string? Why) OnWindows(string? given, string? localApplicationData, string? folder)
    {
        if (given is { Length: > 0 })
        {
            return PlatformPaths.IsWindowsAbsolute(given)
                ? (given, null)
                : (null, $"{Variable} names '{given}' there, which is no fully qualified path");
        }

        return WindowsApplicationData(localApplicationData, folder) is { } data
            ? (PlatformPaths.WindowsPlaceBelow(data, [ToolPackage.Command]), null)
            : (null, "no directory of that user's own application data is named there");
    }

    /// <summary>
    /// This user's own directory for this tool on a Linux system, as that system names it, from what a program of this user
    /// there is given: the rule <see cref="DirectoryOf"/> keeps there, read for a place of that system from elsewhere - a WSL
    /// distribution of this Windows machine (<see cref="Hosts.WslHost"/>). The directory <see cref="Variable"/> names, where it
    /// names one; else this tool's directory below the user's data, as .NET names it there - <c>XDG_DATA_HOME</c> where it
    /// names a whole path, else <c>.local/share</c> in the home. None, with why, where the variable names no whole path, or
    /// no home is named.
    /// </summary>
    /// <param name="given">What <see cref="Variable"/> holds there, or <see langword="null"/> where it is not set.</param>
    /// <param name="dataHome">What <c>XDG_DATA_HOME</c> holds there, or <see langword="null"/> where it is not set.</param>
    /// <param name="home">What <c>HOME</c> holds there, or <see langword="null"/> where it is not set.</param>
    public static (string? Directory, string? Why) OnLinux(string? given, string? dataHome, string? home)
    {
        if (given is { Length: > 0 })
        {
            return given.StartsWith('/')
                ? (given, null)
                : (null, $"{Variable} names '{given}' there, which is no fully qualified path");
        }

        var data = dataHome is { Length: > 0 } && dataHome.StartsWith('/') ? dataHome
            : home is { Length: > 0 } && home.StartsWith('/') ? $"{home.TrimEnd('/')}/.local/share"
            : null;

        return data is null
            ? (null, "no home of that user is named there")
            : ($"{data.TrimEnd('/')}/{ToolPackage.Command}", null);
    }
}

/// <summary>
/// <see cref="UserState.Variable"/> set to a value that names no directory: refused by every reader of this tool's
/// per-user state, naming what it holds, never read as the default its setter meant to leave. A
/// <see cref="DirectoryNotFoundException"/>, as a process given no home meets one, so every reader that keeps nothing
/// then is refused alike; the one reader that takes a process given no home to declare nothing - the machine's settings
/// file - tells this apart from it, and refuses.
/// </summary>
/// <param name="given">What the variable holds.</param>
public sealed class VariableNamesNoDirectoryException(string given)
    : DirectoryNotFoundException($"{UserState.Variable} names '{given}', which is no fully qualified path")
{
    /// <summary>What puts it right, as a refusal's remedy says it.</summary>
    public const string Remedy = $"name a fully qualified directory in {UserState.Variable}, or leave it unset";
}
