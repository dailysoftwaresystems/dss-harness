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
    /// for the system it stands in for. A check that permits asks the file system of its place instead
    /// (<see cref="FileSystem.PathCase.Permitting"/>).
    /// </summary>
    StringComparison PathComparison { get; }

    /// <summary>
    /// The length every path must stay under, or <see langword="null"/> where the platform imposes
    /// no practical limit. Windows returns 260, its MAX_PATH, which counts the NUL that ends a path,
    /// so the longest path it takes is 259 characters: reaching the limit surfaces as compile errors
    /// in files a build never touched, so callers budget against it before creating trees.
    /// </summary>
    int? MaxPathLength { get; }

    /// <summary>Appends the platform's executable suffix when one is required.</summary>
    string ExecutableName(string command);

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
}

/// <summary>What tells a machine from every other, and, where that is only the machine's name, why.</summary>
/// <param name="Id">The identifier the machine's system keeps for it; where the system gives none, the machine's name.</param>
/// <param name="ByName">
/// What kept the system's own identifier from being read, where <paramref name="Id"/> is the machine's name instead;
/// <see langword="null"/> where it is that identifier.
/// </param>
public sealed record MachineIdentity(string Id, string? ByName);
