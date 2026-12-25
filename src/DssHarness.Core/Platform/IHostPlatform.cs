namespace DssHarness.Core.Platform;

/// <summary>
/// The primary place where the current operating system is observed: command and domain
/// logic ask this, and the platform seams beside it, so they stay platform agnostic. Below
/// that seam <see cref="FilePermissionsFactory"/> also calls <c>OperatingSystem.IsWindows()</c>,
/// so the platform-compatibility analyser can prove a POSIX-only call site unreachable on
/// Windows, and a few primitives ask the runtime for one fact each. docs/architecture.md,
/// "The platform layer", names every one of them; a new one is named there.
/// </summary>
public interface IHostPlatform
{
    /// <summary>The operating system family this process is running on.</summary>
    PlatformId Current { get; }

    /// <summary>
    /// The configuration name for <see cref="Current"/> (<c>windows</c>, <c>linux</c>, <c>macos</c>):
    /// the key of a per-platform section, and the <c>os</c> a leg is compared with on this machine.
    /// </summary>
    string PlatformKey { get; }

    /// <summary>
    /// This machine's processor, in configuration's words (<c>x86_64</c>, <c>arm64</c>). The
    /// machine's own rather than this process's: DssHarness running as an x86_64 program under
    /// emulation on an arm64 machine is still on an arm64 machine.
    /// </summary>
    string Processor { get; }

    /// <summary>
    /// The current user's home directory, which a host path starting with <c>~</c> is relative to: on Linux and macOS the
    /// one the process was given (<c>HOME</c> first); on Windows the profile folder <c>SHGetKnownFolderPath</c> names by
    /// <c>FOLDERID_Profile</c>, the very call <see cref="AccountHome"/> makes there, so on Windows the two are one home.
    /// </summary>
    string HomeDirectory { get; }

    /// <summary>
    /// The home of the account this process runs as, as the system keeps it for the account: on Linux and macOS its passwd
    /// entry's, which no variable of the process moves, where <see cref="HomeDirectory"/> is the one the process was given;
    /// on Windows the profile folder <c>SHGetKnownFolderPath</c> names by <c>FOLDERID_Profile</c>, by the very call
    /// <see cref="HomeDirectory"/> makes there, so on Windows the two are one home. <see langword="null"/> where the system
    /// keeps none for the account, names none, or names one that is not there - nothing is kept below a home that is not
    /// there, nor the home made. What every process of the account agrees on: the lock of every mirror's place and the
    /// record of what each launch's work writes are kept below it (<see cref="UserState.AccountIsolationDirectory"/>).
    /// </summary>
    string? AccountHome { get; }

    /// <summary>
    /// The roaming application data folder Windows itself keeps, which a program may ask the system for rather than read
    /// APPDATA: the one <c>SHGetKnownFolderPath</c> names by <c>FOLDERID_RoamingAppData</c>, which no variable of the process
    /// moves - the one GnuPG may read whatever APPDATA names. <see langword="null"/> on every other system, and where Windows
    /// names none. What a place the user keeps credentials in below APPDATA's is hidden in it as well, for which of the two a
    /// reader takes no one can say.
    /// </summary>
    string? RoamingApplicationData { get; }

    /// <summary>
    /// The registry value <paramref name="name"/> of the key <paramref name="key"/> below <paramref name="root"/> - the
    /// user's hive, or the machine's in the view 64-bit programs read or the one 32-bit programs read, for a key the system
    /// keeps apart for each - as a program reading its text reads it (<see cref="WindowsRegistryValue"/>): where a program may take
    /// a place it reads from the registry, which no variable of the process moves. <see langword="null"/> where the key or
    /// the value is not there, and on every system but Windows, which alone keeps a registry; where it cannot be read, why
    /// (<see cref="WindowsRegistryValue.Unread"/>) - never none, as a program may read it later.
    /// </summary>
    /// <param name="root">The hive, and the view it is read in.</param>
    /// <param name="key">The key below the hive.</param>
    /// <param name="name">The value's name.</param>
    WindowsRegistryValue? RegistryValue(RegistryRoot root, string key, string name);

    /// <summary>
    /// The system's ANSI code page, by the system's own conversions: what a program taking a value through it - a
    /// variable through the C runtime's narrow environment, a registry value through the registry's ANSI functions -
    /// holds, and how the system reads bytes as UTF-8 for a program naming its files so. <see langword="null"/> on every
    /// system but Windows, which alone keeps one.
    /// </summary>
    AnsiCodePage? AnsiCodePage { get; }

    /// <summary>
    /// Whether this process itself runs elevated - as root or as an administrator - which is the
    /// runtime's own answer. No agent of this tool starts while it does: every rule of the agents'
    /// policy assumes a user's powers, so a tool elevated past them refuses to start one rather than
    /// hand an agent powers no rule of its run was written for - the agent runner, which every
    /// client's launch passes, records such a step never started before it takes a client.
    /// </summary>
    bool IsPrivilegedProcess { get; }

    /// <summary>
    /// How file system paths compare on this platform where no file system is asked: whether two paths are one place, by
    /// the one rule of it (<see cref="FileSystem.PathCase.Compared"/>) - in any letter case on Windows, macOS and any system
    /// whose rule the tool does not know, letter by letter on Linux alone. The machine answers that rule; a double answers
    /// for the system it stands in for. A check that permits asks the file system of its place instead, each directory that
    /// looks up a name of it and the place itself (<see cref="FileSystem.PathCase.Permitting"/>).
    /// </summary>
    StringComparison PathComparison { get; }

    /// <summary>
    /// The length every path must stay under, or <see langword="null"/> where the platform imposes
    /// no practical limit. Windows returns 260, its MAX_PATH, which counts the NUL that ends a path,
    /// so the longest path it takes is 259 characters: reaching the limit surfaces as compile errors
    /// in files a build never touched, so callers budget against it before creating trees.
    /// </summary>
    int? MaxPathLength { get; }

    /// <summary>
    /// What tells this machine from every other, whatever it is called now: the identifier its system keeps for it -
    /// Windows's <c>MachineGuid</c>, Linux's <c>machine-id</c>, the Mac's hardware UUID - or, where the system gives
    /// none, the machine's name, and why.
    /// </summary>
    /// <remarks>
    /// Not the name where there is anything else, since a Mac takes its name from each network it joins: what is kept
    /// per machine and read by name would be another machine's to a process started after the name changed, while the
    /// processes that wrote it still ran. A container its image gave no <c>machine-id</c> is told by its name, which is
    /// its own for as long as it runs.
    /// </remarks>
    MachineIdentity MachineId { get; }

    /// <summary>
    /// The names and addresses this machine's system is configured with now (<see cref="MachineNames.OfThisMachine"/>): the
    /// name it gives itself, its fully qualified name in its configured DNS domain, and every address of its interfaces,
    /// none asked of a resolver - read each time asked, for a
    /// machine's name follows the network it joins; a reader telling many hosts asks once. What tells a host a word spells
    /// from this machine (<see cref="MachineNames.Tell(string)"/>).
    /// </summary>
    MachineNames OwnNames { get; }
}

/// <summary>What tells a machine from every other, and, where that is only the machine's name, why.</summary>
/// <param name="Id">The identifier the machine's system keeps for it; where the system gives none, the machine's name.</param>
/// <param name="ByName">
/// What kept the system's own identifier from being read, where <paramref name="Id"/> is the machine's name instead;
/// <see langword="null"/> where it is that identifier.
/// </param>
public sealed record MachineIdentity(string Id, string? ByName);
