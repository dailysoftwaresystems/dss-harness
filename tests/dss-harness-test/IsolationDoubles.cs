using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The isolation of the agents' work as a test gives it: an answer of the test's for every launch and every execution of
/// the agents' work, kept with what each asked - by default none needed for a launch, as for one on an API client, and
/// none asked for an execution (<see cref="NotAsked"/>), so each runs as it would with no isolation at all.
/// </summary>
/// <param name="answer">The answer for a launch, from the configuration and the ground it asked with; none needed where left out.</param>
/// <param name="execution">The answer for an execution, from the configuration and its ground; none asked where left out.</param>
internal sealed class TestIsolation(
    Func<HarnessConfig, AgentPolicyGround, LaunchIsolation>? answer = null,
    Func<HarnessConfig, ExecutionGround, ExecutionIsolation>? execution = null) : IAgentIsolation
{
    /// <summary>Why an execution a test gives no answer for runs under no isolation, as its record says it.</summary>
    public const string NotAsked = "the test asked none";

    /// <summary>Every launch that asked, in order: its ground and its own directory.</summary>
    public List<(AgentPolicyGround Ground, string LaunchDirectory)> Asked { get; } = [];

    /// <summary>Every execution that asked, in order: its ground.</summary>
    public List<ExecutionGround> Executions { get; } = [];

    /// <summary>
    /// The places it hides, each by every spelling of it, as the isolation hands them back (<see cref="IAgentIsolation.HiddenAsync"/>):
    /// a pull judges a host's mounts against them and hands them on as they are, spelling none again. None where left out.
    /// </summary>
    public IReadOnlyList<IsolatedPath> HiddenPlaces { get; init; } = [];

    private HiddenGroundReader? _groundReader;

    /// <summary>
    /// The reader a launch under it reads its hidden ground through (<see cref="IAgentIsolation.GroundReader"/>): where left
    /// out, this machine's as a user's process on it (<see cref="Elevation.User"/>), over the real file system and its slot,
    /// as the harness's own launch read it.
    /// </summary>
    public HiddenGroundReader GroundReader
    {
        get => _groundReader ??= MachinesReader();
        init => _groundReader = value;
    }

    private static HiddenGroundReader MachinesReader()
    {
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        return new(files, Elevation.User, new DssHarness.Core.Secrets.AgentKeyStore(files, FilePermissionsFactory.Create(), Elevation.User));
    }

    /// <summary>
    /// Holds an isolation that hides <paramref name="hidden"/>, each a file where one is there and a directory otherwise, for
    /// what this flow does until the answer is disposed (<see cref="PhaseIsolation"/>).
    /// </summary>
    /// <param name="hidden">The places.</param>
    public static IDisposable Hiding(params string[] hidden) => Hiding(WindowsDouble.Disks(), hidden);

    /// <summary>
    /// The same, every path read while it is held judged by what <paramref name="windows"/> says of where a place is.
    /// </summary>
    /// <param name="windows">What Windows says of where a place is.</param>
    /// <param name="hidden">The places.</param>
    public static IDisposable Hiding(IWindowsPlaces windows, params string[] hidden)
        => PhaseIsolation.Enter(new ProcessIsolation(
            new PassThroughMechanism(),
            new IsolationProfile([.. hidden.Select(place => new IsolatedPath(place, Directory: !File.Exists(place)))], [])), windows);

    /// <summary>An execution's answer under a mechanism of the test's: <paramref name="mechanism"/>, and a profile that names each of the ground's writable roots.</summary>
    /// <param name="mechanism">The mechanism.</param>
    /// <param name="after">What it answers once it has run (<see cref="IsolationDecision.AfterwardAsync(CancellationToken)"/>); nothing where left out.</param>
    /// <param name="unreadied">What it says of a .NET SDK whose first command could not be run (<see cref="ExecutionIsolation.UnreadiedSdks"/>); nothing where left out.</param>
    public static TestIsolation Under(IIsolationMechanism mechanism, Func<string?>? after = null, params string[] unreadied)
        => new(execution: (config, ground) => new ExecutionIsolation(
            ground.Kind,
            AgentIsolationMode.Of(config),
            mechanism,
            new IsolationProfile([], [.. ground.WritableRoots.Select(root => new IsolatedWrite(root, Directory: true, Writable: true))]),
            null,
            null) { After = after is null ? null : (_, _) => Task.FromResult(after()), UnreadiedSdks = unreadied });

    /// <summary>An execution's answer where this machine has no mechanism: refused under required, run outside under preferred.</summary>
    /// <param name="why">Why there is none.</param>
    /// <param name="remedy">What would give one.</param>
    public static TestIsolation UnavailableToExecutions(string why, string remedy)
        => new(execution: (config, ground) => new ExecutionIsolation(ground.Kind, AgentIsolationMode.Of(config), null, null, why, remedy));

    /// <summary>A launch's answer where this machine has no mechanism: it runs without under either mode, saying why.</summary>
    /// <param name="why">Why there is none.</param>
    /// <param name="remedy">What would give one.</param>
    public static TestIsolation Unavailable(string why, string remedy)
        => new((config, _) => new LaunchIsolation(AgentIsolationMode.Of(config), null, why, remedy));

    /// <inheritdoc/>
    public Task<LaunchIsolation> ForLaunchAsync(HarnessConfig config, AgentPolicyGround ground, string mainCheckout, string launchDirectory, CancellationToken cancellationToken)
    {
        lock (Asked)
        {
            Asked.Add((ground, launchDirectory));
        }

        return Task.FromResult(answer?.Invoke(config, ground) ?? LaunchIsolation.Unneeded(AgentIsolationMode.Of(config)));
    }

    /// <inheritdoc/>
    public Task<ExecutionIsolation> ForExecutionAsync(HarnessConfig config, ExecutionGround ground, string mainCheckout, CancellationToken cancellationToken)
    {
        lock (Executions)
        {
            Executions.Add(ground);
        }

        return Task.FromResult(execution?.Invoke(config, ground) ?? new ExecutionIsolation(ground.Kind, AgentIsolationMode.Of(config), null, null, NotAsked, null));
    }

    /// <summary>How many times what it hides was asked (<see cref="IAgentIsolation.HiddenAsync"/>).</summary>
    public int HiddenAsked { get; private set; }

    /// <inheritdoc/>
    /// <remarks>
    /// A checkout named by no whole path is refused, as the isolation itself refuses its slots: answered, a caller handing on a
    /// path as somebody spelt it would pass here and fail on every host.
    /// </remarks>
    public Task<HiddenSpelt> HiddenAsync(HarnessConfig config, string mainCheckout, CancellationToken cancellationToken)
    {
        Assert.True(Path.IsPathFullyQualified(mainCheckout), $"The isolation was asked what it hides over '{mainCheckout}', which is no whole path.");
        HiddenAsked++;
        return Task.FromResult(new HiddenSpelt(HiddenPlaces, [], null));
    }
}

/// <summary>A mechanism of a test's: it hands the program its own command line unchanged, recording each, and its profile.</summary>
/// <param name="name">Its name.</param>
/// <param name="version">Its version.</param>
/// <param name="holdsEveryCase">Whether its rules hold a place under every spelling a file system that ignores case reaches it by.</param>
internal sealed class PassThroughMechanism(string name = "test", string version = "1.0", bool holdsEveryCase = true) : IIsolationMechanism
{
    /// <summary>Every profile it was asked to start a program in, in order.</summary>
    public List<IsolationProfile> Profiles { get; } = [];

    /// <summary>What it was asked to start, its program first, in order.</summary>
    public List<IReadOnlyList<string>> Commands { get; } = [];

    /// <inheritdoc/>
    public string Name => name;

    /// <inheritdoc/>
    public string Version => version;

    /// <inheritdoc/>
    public bool HoldsEveryCase => holdsEveryCase;

    /// <inheritdoc/>
    public bool Scoped => false;

    /// <inheritdoc/>
    public string? Leaves { get; init; }

    /// <summary>Whether it holds a rule at a file that is not there; a test's default holds, as macOS's sandbox and MXC's container do.</summary>
    public bool HoldsAnAbsentFile { get; init; } = true;

    /// <inheritdoc/>
    public bool HoldsBelowNothing { get; init; } = true;

    /// <inheritdoc/>
    public string? AnchorCost { get; init; }

    /// <inheritdoc/>
    public int? MostArguments { get; init; }

    /// <inheritdoc/>
    public bool OwnTemp { get; init; }

    /// <summary>The hidden places it lays no rule at, as a mechanism that lost one on the way; none where left out.</summary>
    public Func<string, bool>? Loses { get; init; }

    /// <inheritdoc/>
    public IsolatedCommand Command(IsolationProfile profile, string program, IReadOnlyList<string> arguments)
    {
        lock (Profiles)
        {
            Profiles.Add(profile);
            Commands.Add([program, .. arguments]);
        }

        return new IsolatedCommand(program, arguments, Loses is { } lost ? [.. profile.Hidden.Select(place => place.Path).Where(place => !lost(place))] : [.. profile.Hidden.Select(place => place.Path)]);
    }
}

/// <summary>
/// The machine as it is, but for its home, which is a test's own: what the user's git configuration is read under; and its
/// account's home as the system keeps it, the same one unless a test gives another - what the place locks and the records
/// of what each launch's work writes are kept below.
/// </summary>
/// <param name="home">The home.</param>
/// <param name="account">The account's home as the system keeps it, where it is not <paramref name="home"/>.</param>
/// <param name="roaming">The roaming application data folder the system keeps, a test's own; none where left out, for the test's home stands for the machine's.</param>
/// <param name="registry">The registry's values, a test's own; none where left out, for the test's home stands for the machine's.</param>
/// <param name="codePage">The system's ANSI code page, a test's own; none where left out, for the test's home stands for the machine's.</param>
/// <param name="current">The system it is said to be; the machine's where left out.</param>
/// <param name="names">
/// The names and addresses its system reports for itself, a test's own; none where left out - only localhost, a loopback and
/// the unspecified address this machine - so no test asks the machine's resolver.
/// </param>
internal sealed class HomedPlatform(string home, string? account = null, string? roaming = null, Func<RegistryRoot, string, string, WindowsRegistryValue?>? registry = null, AnsiCodePage? codePage = null, PlatformId? current = null, MachineNames? names = null) : IHostPlatform
{
    private readonly HostPlatform _machine = new();

    /// <inheritdoc/>
    public PlatformId Current => current ?? _machine.Current;

    /// <inheritdoc/>
    public string PlatformKey => _machine.PlatformKey;

    /// <inheritdoc/>
    public string Processor => _machine.Processor;

    /// <inheritdoc/>
    public string HomeDirectory => home;

    /// <inheritdoc/>
    public string? AccountHome => account ?? home;

    /// <inheritdoc/>
    public string? RoamingApplicationData => roaming;

    /// <inheritdoc/>
    public WindowsRegistryValue? RegistryValue(RegistryRoot root, string key, string name)
        => registry?.Invoke(root, key, name);

    /// <inheritdoc/>
    public AnsiCodePage? AnsiCodePage => codePage;

    /// <inheritdoc/>
    public bool IsPrivilegedProcess => false;

    /// <inheritdoc/>
    public StringComparison PathComparison => _machine.PathComparison;

    /// <inheritdoc/>
    public int? MaxPathLength => _machine.MaxPathLength;

    /// <inheritdoc/>
    public MachineIdentity MachineId => _machine.MachineId;

    /// <inheritdoc/>
    public MachineNames OwnNames => names ?? MachineNames.None;
}

/// <summary>
/// An ANSI code page of a test's, whatever the machine keeps: each character Latin-1 holds as its one byte, any other as
/// the default, <c>?</c>, which keeps no character; bytes read as UTF-8 as .NET reads them, a sequence that is no UTF-8
/// the replacement character.
/// </summary>
internal sealed class LatinCodePage : AnsiCodePage
{
    /// <inheritdoc/>
    public override AnsiBytes Held(string text)
        => new([.. text.Select(character => character <= '\u00ff' ? (byte)character : (byte)'?')], text.All(character => character <= '\u00ff'));

    /// <inheritdoc/>
    public override string ReadAsUtf8(byte[] bytes) => System.Text.Encoding.UTF8.GetString(bytes);
}

/// <summary>
/// What Windows says of where a place really is, as a test sets it (<see cref="IWindowsPlaces"/>): nothing is asked of any
/// machine, so a row reads alike on every system. A letter's device, each volume's mount points, each place there by its long
/// and its short names, the shares this machine serves and what each server's name is; a server named nowhere is another
/// machine.
/// </summary>
internal sealed class WindowsDouble : IWindowsPlaces
{
    /// <summary>What each drive letter's device is linked to.</summary>
    public Dictionary<string, string?> Devices { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every volume, by every place it is mounted at, each with a backslash at its end.</summary>
    public List<string[]> Volumes { get; init; } = [];

    /// <summary>Each place that is there, by its long names and by its short ones.</summary>
    public List<(string Long, string Short)> Names { get; init; } = [];

    /// <summary>The folder each share of this machine holds.</summary>
    public Dictionary<string, string> Shares { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each server's name is.</summary>
    public Dictionary<string, ServerIs> Servers { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public string? DosDevice(string letter) => Devices.GetValueOrDefault(letter);

    /// <remarks>The place it is reached through is the longest mount point that holds it, as the system reads a path's way.</remarks>
    public WindowsVolume? VolumeOf(string path)
        => Volumes
            .SelectMany(volume => volume.Select(point => (Point: point, Volume: volume)))
            .Where(mounted => path.Replace('/', '\\').TrimEnd('\\') + @"\" is var spelt && spelt.StartsWith(mounted.Point, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(mounted => mounted.Point.Length)
            .Select(mounted => new WindowsVolume(mounted.Point, mounted.Volume))
            .FirstOrDefault();

    /// <summary>The places whose names the system cannot tell, each with why.</summary>
    public Dictionary<string, string> Untold { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every path whose names were asked, in the order asked.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>
    /// The machine of a test that works on its own real files: every drive letter a disk of this machine's, and nothing else
    /// told - no share, no short name, no folder mount point - so where a real place is, only the system says, as it opens it.
    /// </summary>
    public static WindowsDouble Disks()
    {
        var disks = new WindowsDouble();

        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            disks.Devices[$"{letter}:"] = $@"\Device\HarddiskVolume{letter - 'A' + 1}";
        }

        return disks;
    }

    /// <remarks>The entry's names are the last of the place it is there as, by its long and by its short spelling.</remarks>
    public NamesTold NamesOf(string path)
    {
        Asked.Add(path);

        return Untold.TryGetValue(path, out var why) ? NamesTold.Not(why)
            : Named(path) is { } named ? NamesTold.Of(Path.GetFileName(named.Long.Replace('\\', '/')), Path.GetFileName(named.Short.Replace('\\', '/')))
            : NamesTold.Nothing;
    }

    /// <summary>The shares of this machine whose folder this account may not read.</summary>
    public HashSet<string> Denied { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <remarks>Answered as the system's call answers, read by the one reader of that answer.</remarks>
    public WindowsTold SharedFolder(string share)
        => Shares.TryGetValue(share, out var folder) ? SharedFolderAnswer.Of(share, SharedFolderAnswer.Success, folder)
            : SharedFolderAnswer.Of(share, Denied.Contains(share) ? SharedFolderAnswer.AccessDenied : SharedFolderAnswer.NoSuchShare, null);

    public ServerTold Server(string server)
        => Servers.GetValueOrDefault(server, ServerIs.AnotherMachine) switch
        {
            ServerIs.ThisMachine => ServerTold.ThisMachine,
            ServerIs.Untold => ServerTold.Untold("its name could not be read: the call failed"),
            _ => ServerTold.AnotherMachine,
        };

    private (string Long, string Short)? Named(string path)
        => Names.Where(named => string.Equals(named.Long, path, StringComparison.OrdinalIgnoreCase) || string.Equals(named.Short, path, StringComparison.OrdinalIgnoreCase))
            .Select(named => ((string Long, string Short)?)named)
            .FirstOrDefault();
}

/// <summary>
/// The machine as it is, but said to be another system: what the isolation's probe is asked on, whatever runs the test; its
/// account's home the test process's own (<see cref="TestHost.AccountHome"/>), so nothing is kept in the machine user's.
/// </summary>
/// <param name="current">The system it is said to be.</param>
internal sealed class SaidPlatform(PlatformId current) : IHostPlatform
{
    private readonly HostPlatform _machine = new();

    /// <inheritdoc/>
    public PlatformId Current => current;

    /// <inheritdoc/>
    public string PlatformKey => _machine.PlatformKey;

    /// <inheritdoc/>
    public string Processor => _machine.Processor;

    /// <inheritdoc/>
    public string HomeDirectory => _machine.HomeDirectory;

    /// <inheritdoc/>
    public string? AccountHome => TestHost.AccountHome;

    /// <inheritdoc/>
    public string? RoamingApplicationData => _machine.RoamingApplicationData;

    /// <inheritdoc/>
    public WindowsRegistryValue? RegistryValue(RegistryRoot root, string key, string name)
        => _machine.RegistryValue(root, key, name);

    /// <inheritdoc/>
    public AnsiCodePage? AnsiCodePage => _machine.AnsiCodePage;

    /// <inheritdoc/>
    public bool IsPrivilegedProcess => false;

    /// <inheritdoc/>
    public StringComparison PathComparison => _machine.PathComparison;

    /// <inheritdoc/>
    public int? MaxPathLength => _machine.MaxPathLength;

    /// <inheritdoc/>
    public MachineIdentity MachineId => _machine.MachineId;

    /// <inheritdoc/>
    public MachineNames OwnNames => _machine.OwnNames;
}

/// <summary>A platform of a test's: the one answer it gives every probe, and how many times it was asked.</summary>
/// <param name="answer">The answer.</param>
internal sealed class FixedIsolationPlatform(IsolationAvailability answer) : IIsolationPlatform
{
    /// <summary>The trees each probe was asked for.</summary>
    public List<string> Probed { get; } = [];

    /// <inheritdoc/>
    public Task<IsolationAvailability> ProbeAsync(string tree, CancellationToken cancellationToken)
    {
        Probed.Add(tree);
        return Task.FromResult(answer);
    }

    /// <summary>What each execution asked of, in the order asked.</summary>
    public List<IsolatedStart> Started { get; } = [];

    /// <summary>Why the mechanism does not serve one of them; it serves every one where a test gives nothing.</summary>
    public Func<IsolatedStart, IsolationAvailability?> Cannot { get; init; } = static _ => null;

    /// <inheritdoc/>
    public Task<IsolationAvailability?> CannotRunAsync(string tree, IsolatedStart start, CancellationToken cancellationToken)
    {
        Started.Add(start);
        return Task.FromResult(Cannot(start));
    }
}

/// <summary>
/// The isolation of the agents' work over an environment a test gives: carried by the reader of the hidden places it is
/// handed (<see cref="HiddenGroundReader"/>), the one way an isolation is given an environment.
/// </summary>
internal static class IsolationOver
{
    /// <summary>
    /// An isolation over <paramref name="host"/> whose reader of the hidden places reads <paramref name="environment"/>, the
    /// slot unread.
    /// </summary>
    /// <param name="platform">Finds this machine's mechanism.</param>
    /// <param name="git">Asks git where each tree keeps its own files.</param>
    /// <param name="fileSystem">Finds what each place is.</param>
    /// <param name="host">This machine.</param>
    /// <param name="environment">The environment the isolation and its reader read.</param>
    /// <param name="pins">Keeps each tree's git directories; none where left out.</param>
    /// <param name="clock">The clock; the system's where left out.</param>
    /// <param name="windowsUser">Reads the places of the Windows machine's user; none where left out.</param>
    public static AgentIsolation Environment(
        IIsolationPlatform platform,
        IGitClient git,
        IFileSystem fileSystem,
        IHostPlatform host,
        Func<string, string?> environment,
        GitDirectoryPins? pins = null,
        TimeProvider? clock = null,
        WindowsUserPlaces? windowsUser = null)
        => new(platform, git, fileSystem, host, WindowsDouble.Disks(), new HiddenGroundReader(fileSystem, host, keys: null, environment, windowsUser), pins, clock);
}

/// <summary>
/// The file system given, but with every drive's root there and opened as it is spelt, as Windows has it, wherever the test
/// runs, and every other place of a drive or a share not there where this system cannot open one: so a row judging the
/// places of a Windows machine through the files of the one it runs on reads alike on every system. A place that is no whole
/// path on any system is refused, as the real one refuses it (<see cref="WholePlaces"/>).
/// </summary>
/// <param name="inner">The file system.</param>
internal sealed class DriveRoots(IFileSystem inner) : PassThroughFileSystem(inner)
{
    public override bool DirectoryExists(string path) => IsRoot(path) || base.DirectoryExists(path);

    public override string FinalPathAt(string directory)
        => IsRoot(WholePlaces.Asked(directory)) ? directory
            : !Path.IsPathFullyQualified(directory) && PlatformPaths.IsWindowsAbsolute(directory) ? throw new FileNotFoundException($"Could not find '{directory}'.", directory)
            : base.FinalPathAt(directory);

    private static bool IsRoot(string path) => path is [>= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', '\\'];
}

/// <summary>
/// What a test's double of the file system asks before it opens a place, as the real one does (<see cref="OpenedFiles.Whole"/>):
/// one that is no whole path on any system - a drive's letter and colon alone, <c>C:x</c>, <c>x</c> - is refused in the
/// real one's words, never read against a directory current anywhere, so a row whose code hands one on goes red. A whole
/// path of either system's passes, for a double answers a Windows machine's places on every system.
/// </summary>
internal static class WholePlaces
{
    /// <summary><paramref name="path"/>, where it is whole on some system; refused as the real file system refuses one that is not.</summary>
    /// <param name="path">The place asked of.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is whole on no system.</exception>
    public static string Asked(string path) => PlatformPaths.IsAbsoluteOnAnyPlatform(path) ? path : throw OpenedFiles.NotWhole(path);
}
