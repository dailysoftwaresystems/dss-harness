using Microsoft.Mxc.Sdk.V1;

namespace DssHarness.Core.Platform;

/// <summary>
/// What finds MXC's process container on a Windows machine (<see cref="IsolationPlatform"/>): whether MXC's library says
/// the machine has one that denies a place outright, and the library's version - a question of the machine's own, asked
/// only on Windows, and answered by a test of its own anywhere.
/// </summary>
/// <param name="Support">Whether the machine has the container, and the library's version - or why it has none.</param>
public sealed record WindowsContainerHost(Func<WindowsContainerSupport> Support)
{
    /// <summary>This machine's own answer, from MXC's library.</summary>
    public static WindowsContainerHost ThisMachine { get; } = new(Asked) { InsideAContainer = static () => new ProcessView().Own is not null };

    /// <summary>
    /// Whether this process's session has a desktop a user sees: a session of a service, or of a connection over ssh, has none,
    /// and there Windows starts no program inside the container that loads its user interface library - node, git and most
    /// others - each ending <see cref="LibraryNotStarted"/> before its first line, while cmd.exe runs.
    /// </summary>
    public Func<bool> HasDesktop { get; init; } = () => Environment.UserInteractive;

    /// <summary>
    /// Whether this process already runs inside a container of Windows' (<see cref="IProcessView.Own"/>), which has none made inside another: what makes one
    /// does not answer there (<c>CreateProcessSecurityEnvironment</c> fails with 0x800706D9, asked of MXC 1.3.0 on 2026-12-29). MXC's library says the machine
    /// has its container all the same, so it is asked apart. Outside one where nothing is given.
    /// </summary>
    public Func<bool> InsideAContainer { get; init; } = static () => false;

    /// <summary>
    /// Whether this Windows is a Windows Server, as it says itself: its builds are numbered as Windows 11's and are none of
    /// <see cref="Builds"/>, so no update brings it the container - Windows Server 2025 has none at build 26100.34034.
    /// </summary>
    public Func<bool> IsServer { get; init; } = static () => new HostPlatform()
        .RegistryValue(RegistryRoot.Machine64, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "InstallationType")
        ?.Text?.Contains("Server", StringComparison.Ordinal) is true;

    /// <summary>What Windows ends a program with whose library would not start (STATUS_DLL_INIT_FAILED), as a decision writes it.</summary>
    public const string LibraryNotStarted = "0xC0000142";

    /// <summary>The Windows builds MXC's process container needs, as a remedy and help say them: no Windows Server's (<see cref="IsServer"/>).</summary>
    public const string Builds = "Windows 11 24H2 build 26100.9278 or later, or 26H2 build 26300.9550 or later";

    /// <summary>
    /// What MXC's library says of this machine: its process container among the backends it can use, able to deny a place
    /// outright - which a hidden place needs - with the library's version; or why not, the library's own words where it
    /// gives them.
    /// </summary>
    private static WindowsContainerSupport Asked()
    {
        try
        {
            var container = MxcPlatform.GetAvailableBackends().FirstOrDefault(backend => backend.Backend == ContainmentBackend.ProcessContainer);

            if (container is null)
            {
                var support = MxcPlatform.GetPlatformSupport();

                return WindowsContainerSupport.None(
                    $"MXC's process container is not available on this Windows{(support.Reason is { Length: > 0 } reason ? $": {reason.TrimEnd('.')}" : string.Empty)}");
            }

            if (container.Capabilities is not { } capabilities || !capabilities.Contains(BackendCapability.FilesystemDeniedPaths))
            {
                return WindowsContainerSupport.None("MXC's process container on this Windows cannot deny a place outright, which hiding a credential slot needs");
            }

            return new WindowsContainerSupport(MxcPlatform.NativeVersion, null);
        }
        catch (MxcException ex)
        {
            return WindowsContainerSupport.None($"MXC's library could not say whether this Windows has its process container: {ex.Message.TrimEnd('.')} ({ex.Code})");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException)
        {
            return WindowsContainerSupport.None($"MXC's library could not be loaded on this Windows: {ex.Message.TrimEnd('.')}");
        }
    }
}

/// <summary>Whether a Windows machine has MXC's process container: the library's version where it has, why not where it has none.</summary>
/// <param name="Version">The version of MXC's library; null where there is no container.</param>
/// <param name="Unavailable">Why there is none, as the opening of a sentence; null where there is one.</param>
public sealed record WindowsContainerSupport(string? Version, string? Unavailable)
{
    /// <summary>No container, and why.</summary>
    /// <param name="why">Why, as the opening of a sentence.</param>
    public static WindowsContainerSupport None(string why) => new(null, why ?? throw new ArgumentNullException(nameof(why)));
}
