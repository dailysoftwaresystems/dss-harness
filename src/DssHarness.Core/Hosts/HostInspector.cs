using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Tools;

namespace DssHarness.Core.Hosts;

/// <summary>How the harness reaches DssHarness on a host that passed inspection.</summary>
/// <param name="Connection">How programs are started there.</param>
/// <param name="ToolPath">Where DssHarness is there, from the home directory programs start in.</param>
public sealed record HostSession(HostConnection Connection, string ToolPath);

/// <summary>What inspecting one host found.</summary>
public sealed record HostReport
{
    /// <summary>The host.</summary>
    public required HostId Host { get; init; }

    /// <summary>Why nothing can run on the host, or <see langword="null"/> when legs can.</summary>
    public string? Reason { get; init; }

    /// <summary>Whether legs can run on the host.</summary>
    public bool Available => Reason is null;

    /// <summary>The host's operating system, when it was measured.</summary>
    public string? Os { get; init; }

    /// <summary>The host's processor, when it was measured.</summary>
    public string? Processor { get; init; }

    /// <summary>The version of DssHarness there, when it runs.</summary>
    public string? ToolVersion { get; init; }

    /// <summary>
    /// Where the tool is on that host, as this tool invokes it, or <see langword="null"/> where the
    /// host was not reached.
    /// </summary>
    /// <remarks>
    /// Reported because "the host answered" and "somebody can type the tool's name there" are
    /// different facts, and a survey that only shows the first reads as the second. This tool always
    /// invokes the absolute path, so a host whose PATH does not carry it is perfectly runnable here
    /// and unusable by hand.
    /// </remarks>
    public string? ToolPath { get; init; }

    /// <summary>
    /// The distribution a WSL host's item names, spelt as WSL lists it - what <c>wsl.exe -d</c> takes, which config.json
    /// never says, since it names the item alone - read from the item, never its credential; <see langword="null"/> for any
    /// other host, and where the item could not be read. Said by <c>legs</c>.
    /// </summary>
    public string? Distribution { get; init; }

    /// <summary>
    /// Where the host keeps the copy of the tree the command was typed in for this machine, and what set where it keeps the
    /// main checkout's (<see cref="Sync.HostCopies.RepositoryOf"/>); <see langword="null"/> for this machine, and where that
    /// is not known (<see cref="CopyUnplaced"/>). Said by <c>legs</c>.
    /// </summary>
    public Sync.HostCopyPlace? CopyPlace { get; init; }

    /// <summary>Why where the host keeps its copies for this machine is not known, where it is not.</summary>
    public string? CopyUnplaced { get; init; }

    /// <summary>
    /// The command that keeps this host awake, as the configuration declares it for the host, or empty
    /// where it declares none.
    /// </summary>
    /// <remarks>
    /// Carried on the report so that what is sent to the host - a sync above all - can have the host hold
    /// itself awake while it works. The host's own copy cannot be asked: it has no configuration until a
    /// first sync has put one there, and a first sync is the longest one.
    /// </remarks>
    public IReadOnlyList<string> KeepAwake { get; init; } = [];

    /// <summary>
    /// What the host declares under <c>env</c> for itself, which its <see cref="KeepAwake"/> command starts
    /// under, as a leg's own work does. Empty where it declares none.
    /// </summary>
    public EnvironmentVariables KeepAwakeEnvironment { get; init; } = new();

    /// <summary>What checking each emulator found there, by name.</summary>
    public IReadOnlyDictionary<string, EmulatorCheck> Emulators { get; init; }
        = new Dictionary<string, EmulatorCheck>(StringComparer.OrdinalIgnoreCase);

    /// <summary>What looking for each developer environment found there, by name.</summary>
    public IReadOnlyDictionary<string, DeveloperEnvironmentCheck> DeveloperEnvironments { get; init; }
        = new Dictionary<string, DeveloperEnvironmentCheck>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Where each program the survey asked about is there, found by the host itself the way a leg
    /// there will start it.
    /// </summary>
    public IReadOnlyDictionary<string, ProgramLocation> Programs { get; init; }
        = new Dictionary<string, ProgramLocation>(StringComparer.Ordinal);

    /// <summary>
    /// The directories a program asked for by name was found in there, on the PATH or off it, in the
    /// order the search looked: the ones a tool's minimum version raised, which a leg run there puts ahead of
    /// the PATH of every process it starts, and every other, which it appends to it.
    /// </summary>
    public Processes.ProgramDirectories ProgramDirectories { get; init; } = Processes.ProgramDirectories.None;

    /// <summary>
    /// What looking in each developer environment it was asked to look in found: each program as a leg in it starts it.
    /// Empty where none was asked.
    /// </summary>
    public IReadOnlyList<DeveloperEnvironmentPrograms> InDeveloperEnvironments { get; init; } = [];

    /// <summary>What inspection changed on the host, such as installing DssHarness.</summary>
    public IReadOnlyList<string> Actions { get; init; } = [];

    /// <summary>
    /// The room on the filesystem its copies of the repository are kept on - the main checkout, for this machine - as it
    /// was read: measured, or not measured and why, one of the two (<see cref="RoomReading.Told"/>) - a place the walk of
    /// its path could not see past is raised as the host's answer is read, naming the place, and cannot stand here;
    /// <see langword="null"/> where it was not asked.
    /// </summary>
    public RoomReading.Told? Space { get; init; }

    /// <summary>
    /// For a WSL distribution, the room on this machine's drive holding the distribution's disk, which grows there as the
    /// distribution writes whatever room it measures for itself, as it was read: measured, or not measured and why - a
    /// place its walk could not see past raised as this machine's own walk raises it; <see langword="null"/> for any other
    /// host, or where it was not asked.
    /// </summary>
    public RoomReading.Told? DiskImage { get; init; }

    /// <summary>
    /// What each build directory it was asked about holds, as its record says, and the room where it is - each told, as
    /// <see cref="Space"/> is.
    /// </summary>
    public IReadOnlyList<ReportedBuildRoom> Builds { get; init; } = [];

    /// <summary>
    /// Each held run the host keeps whose keeper still runs there, with the process of the machine that asked it: what a run
    /// of a leg there names as left by a process of this machine's that has ended, so the host stops it at once where it
    /// is in the room the run is asked into (<see cref="HostAgentRequest.Left"/>). Empty where it keeps none: this machine
    /// and a WSL distribution, whose runs are never held, among them.
    /// </summary>
    public IReadOnlyList<HostHeldRunAsked> Held { get; init; } = [];

    /// <summary>
    /// What the settings file of the machine that admits its heavy legs says: its own, for this machine and an ssh host,
    /// and this machine's for a WSL distribution, which runs on it; <see langword="null"/> where it was not reached.
    /// </summary>
    public MachineSettingsAnswer? MachineSettings { get; init; }

    /// <summary>
    /// The heavy legs that stand on the machine that admits its legs, as that machine answered them: its own, for this machine
    /// and an ssh host, and this machine's for a WSL distribution; <see langword="null"/> where it was not reached.
    /// </summary>
    public HeavyLine? HeavyLine { get; init; }

    /// <summary>
    /// The rule its heavy legs are admitted by, each field with where it came from, as the survey reads it from
    /// <see cref="MachineSettings"/> and the configuration; <see langword="null"/> where none is in force, or it could not be
    /// read (<see cref="AdmissionUnread"/>).
    /// </summary>
    public AdmissionInForce? Admission { get; init; }

    /// <summary>Why the rule its heavy legs are admitted by could not be read, where it could not; every such leg is refused then.</summary>
    public string? AdmissionUnread { get; init; }

    /// <summary>
    /// How long it is to be held awake as a command finishes with it, until the next command's own keepAwake
    /// takes over, as its <c>holdAwakeSeconds</c> says; zero for none.
    /// </summary>
    public int HoldAwakeSeconds { get; init; }

    /// <summary>
    /// Each try made of the host where its connection was lost under what it was asked (<see cref="HostOutageStage.Ask"/>),
    /// in order: on the line of each leg that asked for it; empty where it never was, and for this machine.
    /// </summary>
    public IReadOnlyList<HostOutage> Outages { get; init; } = [];

    /// <summary>
    /// Why what a leg's processes there take of the memory cannot be told (<see cref="HostAgentInfo.MemoryUnread"/>); <see langword="null"/> where it can. Of a WSL
    /// distribution, whose legs this machine admits by its own memory, such a leg is weighed by no guess and waited for by the settle.
    /// </summary>
    public string? MemoryUnread { get; init; }

    /// <summary>How to reach DssHarness there; <see langword="null"/> for this machine and for a host that is unavailable.</summary>
    public HostSession? Session { get; init; }
}

/// <summary>
/// What a build directory on a host holds, as its record says, and the room where it is, as the host's report holds it:
/// the room told - measured, or not measured and why - a place its walk could not see past raised as the answer was read.
/// </summary>
/// <param name="Path">The directory, as it was asked about.</param>
/// <param name="Exists">Whether it is there.</param>
/// <param name="RecordedBytes">
/// What its files held together when a build last finished there, as that build recorded it; <see langword="null"/>
/// where no build recorded it - one that never finished, or an earlier version.
/// </param>
/// <param name="Room">The room on its filesystem - where it will be, where it is not there - as it was read: one of its two.</param>
public sealed record ReportedBuildRoom(string Path, bool Exists, long? RecordedBytes, RoomReading.Told Room);

/// <summary>Measures whether legs can run on a host.</summary>
public interface IHostInspector
{
    /// <summary>
    /// Measures <paramref name="host"/>: whether it can be reached, what it is, which of
    /// <paramref name="emulators"/> work there, and, for a WSL distribution or an ssh host, that
    /// DssHarness there is this machine's build, installing or updating it when it is behind.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The host has a newer DssHarness than this machine. Versions only move up, so nothing runs until
    /// this machine is updated.
    /// </exception>
    /// <remarks>
    /// A host that cannot be measured is said so in its report, never thrown: its transport stopped starting, or a program
    /// of its own was refused before it started - one no command line sent there carries as its program
    /// (<see cref="ProgramStartException"/>) - each its reason, so the other hosts are still measured.
    /// </remarks>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="host">The host to measure.</param>
    /// <param name="emulators">The emulators to check there, by name.</param>
    /// <param name="developerEnvironments">The developer environments to look for there, by name.</param>
    /// <param name="programs">The programs to find there, the way a leg there will start them.</param>
    /// <param name="room">Where to measure the room there, and which build directories; none where left out.</param>
    /// <param name="inDeveloperEnvironments">
    /// The developer environments to set up there, each among <paramref name="developerEnvironments"/>, and the programs
    /// to find on the PATH each sets up - each among <paramref name="programs"/> too - with the environment the host
    /// declares for itself; none where left out. Setting one up is a leg's work, so only a command that judges what a leg
    /// there would start asks it.
    /// </param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    Task<HostReport> InspectAsync(
        HarnessContext context,
        HostId host,
        IReadOnlyDictionary<string, EmulatorConfig> emulators,
        IReadOnlyDictionary<string, DeveloperEnvironmentConfig> developerEnvironments,
        IReadOnlyList<string> programs,
        RoomQuestions? room = null,
        IReadOnlyList<DeveloperEnvironmentLook>? inDeveloperEnvironments = null,
        CancellationToken cancellationToken = default);
}

/// <summary>What a host is asked about the room on it.</summary>
/// <param name="SpaceAt">
/// Where to measure the room on its filesystem - where its copies of the repository are kept - absolute or
/// from the home directory; <see langword="null"/> to measure none.
/// </param>
/// <param name="Builds">
/// The build directories there whose room to measure and whose record to read, absolute or from the home
/// directory.
/// </param>
public sealed record RoomQuestions(string? SpaceAt, IReadOnlyList<string> Builds)
{
    /// <summary>Nothing asked.</summary>
    public static RoomQuestions None { get; } = new(null, []);
}

/// <summary>What a host is asked when it is measured.</summary>
/// <param name="Emulators">The emulators to check, by name.</param>
/// <param name="DeveloperEnvironments">The developer environments to look for, by name.</param>
/// <param name="Programs">The programs to find.</param>
/// <param name="SearchDirectories">The repository's <c>toolSearchDirectories</c>.</param>
/// <param name="Floors">The declared tools' minimum versions.</param>
/// <param name="Room">Where to measure the room, and which build directories.</param>
/// <param name="Looks">The developer environments to set up, and what to find on the PATH each sets up.</param>
internal sealed record HostQuestions(
    IReadOnlyDictionary<string, EmulatorConfig> Emulators,
    IReadOnlyDictionary<string, DeveloperEnvironmentConfig> DeveloperEnvironments,
    IReadOnlyList<string> Programs,
    IReadOnlyDictionary<string, List<string>> SearchDirectories,
    IReadOnlyList<ToolFloor> Floors,
    RoomQuestions Room,
    IReadOnlyList<DeveloperEnvironmentLook> Looks);

/// <inheritdoc cref="IHostInspector"/>
public sealed class HostInspector(
    IHostCommandRunner hostCommands,
    IHostConnector connector,
    IHostProgramResolver programs,
    IToolIdentityProvider identity,
    HostAgentService agent,
    HoldAwakeRegistry holds,
    IWslDiskImages wslDiskImages,
    IFileSystem fileSystem,
    IHarnessOutput? output = null,
    TimeProvider? clock = null,
    IRunningPackage? package = null,
    OwnBuildUses? ownBuilds = null) : IHostInspector
{
    /// <summary>The program every host needs before DssHarness can be installed or run there.</summary>
    public const string DotnetProgram = "dotnet";

    private readonly IHostCommandRunner _hostCommands = hostCommands;
    private readonly IHostConnector _connector = connector;
    private readonly IHostProgramResolver _programs = programs;
    private readonly IToolIdentityProvider _identity = identity;
    private readonly HostAgentService _agent = agent;
    private readonly HoldAwakeRegistry _holds = holds;
    private readonly IWslDiskImages _wslDiskImages = wslDiskImages;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput? _output = output;
    private readonly TimeProvider? _clock = clock;

    /// <summary>What the running build was installed from; taken for a release where nothing says.</summary>
    private readonly IRunningPackage? _package = package;

    public Task<HostReport> InspectAsync(
        HarnessContext context,
        HostId host,
        IReadOnlyDictionary<string, EmulatorConfig> emulators,
        IReadOnlyDictionary<string, DeveloperEnvironmentConfig> developerEnvironments,
        IReadOnlyList<string> programs,
        RoomQuestions? room = null,
        IReadOnlyList<DeveloperEnvironmentLook>? inDeveloperEnvironments = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(emulators);
        ArgumentNullException.ThrowIfNull(developerEnvironments);
        ArgumentNullException.ThrowIfNull(programs);

        // Over the environment the host declares for itself, read here, where the configuration is, as a leg's own
        // environment is set up over it there.
        var hostEnvironment = context.Config.Hosts.SettingsFor(host).Env;

        var questions = new HostQuestions(
            emulators,
            developerEnvironments,
            programs,
            context.Config.ToolSearchDirectories,
            ToolFloor.Of(context.Config.Tools),
            room ?? RoomQuestions.None,
            [.. (inDeveloperEnvironments ?? []).Select(look => look with
            {
                Environment = new EnvironmentVariables(hostEnvironment),
            })]);

        return host.Kind switch
        {
            HostKind.Local => InspectLocalAsync(questions, cancellationToken),
            HostKind.Wsl when questions.Room.SpaceAt is not null => WithDiskImageAsync(InspectRemoteAsync(context, host, questions, cancellationToken)),
            _ => InspectRemoteAsync(context, host, questions, cancellationToken),
        };
    }

    /// <summary>
    /// <paramref name="inspecting"/>'s report of a WSL distribution, with the room on this machine's drive that
    /// holds the distribution's disk: what the distribution measures is its virtual disk's room, which a full
    /// drive does not shrink.
    /// </summary>
    private async Task<HostReport> WithDiskImageAsync(Task<HostReport> inspecting)
    {
        var report = await inspecting.ConfigureAwait(false);

        if (report.Session is null)
        {
            return report;
        }

        if (_wslDiskImages.DirectoryOf(report.Host.Name) is not { Length: > 0 } directory)
        {
            return report with { DiskImage = new RoomReading.Unmeasured("WSL names no directory holding its disk") };
        }

        return report with { DiskImage = DiskSpace.Measure(_fileSystem, directory) };
    }

    /// <summary>This machine is measured in-process: the build doing the measuring is the one that would run its legs.</summary>
    private async Task<HostReport> InspectLocalAsync(HostQuestions questions, CancellationToken cancellationToken)
    {
        var info = await _agent
            .DescribeAsync(questions.Emulators, questions.DeveloperEnvironments, questions.Programs, questions.SearchDirectories, questions.Floors, questions.Room, questions.Looks, cancellationToken)
            .ConfigureAwait(false);

        return Answered(new HostReport { Host = HostId.Local }, info, session: null);
    }

    /// <summary>
    /// Measures a host reached through a transport, asked again from its first question on the one schedule each time its ssh
    /// connection is lost under one (<see cref="HostOutages.StageAsync{T}"/>): nothing asked changes anything there but
    /// bringing DssHarness to this build, which is not done twice (<see cref="ChangedAsync"/>). One lost for good is said so,
    /// after whatever bringing it here took, and never as a host whose DssHarness did not answer.
    /// </summary>
    private async Task<HostReport> InspectRemoteAsync(
        HarnessContext context,
        HostId host,
        HostQuestions questions,
        CancellationToken cancellationToken)
    {
        var outages = new List<HostOutage>();
        var taken = new Taken();
        HostReport? refused = null;

        try
        {
            var asked = await HostOutages.StageAsync(
                new HostStage(
                    HostOutageStage.Ask,
                    host,
                    new HostWork($"what {host} is asked before a leg runs there"),
                    line => _output?.Warn(ToolPackage.Command, line),
                    outages.Add)
                {
                    MadeAgain = "is asked again from its start",
                },
                async token =>
                {
                    var report = await InspectOnceAsync(context, host, questions, taken, lostBefore: outages.Count > 0, token).ConfigureAwait(false);

                    // A later try that met what no waiting changes ends the asking, recorded with what ended it.
                    if (outages.Count > 0 && report.Reason is { } why)
                    {
                        refused = report;
                        throw HostOutages.Unreported(why, string.Empty, new HostCallEnd.Ended(why.TrimEnd('.')));
                    }

                    return report;
                },
                _clock ?? TimeProvider.System,
                cancellationToken).ConfigureAwait(false);

            return HostOutages.Describe(outages, record: null) is { } lost ? asked with { Outages = outages, Actions = [.. asked.Actions, lost] } : asked;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && refused is not null && HostOutages.UnreportedIn(ex) is not null)
        {
            return refused with { Outages = outages };
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && HostOutages.LeftLost(outages))
        {
            var spent = HostOutages.Spent(outages);

            return new HostReport
            {
                Host = host,
                Reason = taken.Said is { } brought ? $"{brought}, then {spent}" : spent,
                Actions = taken.Said is { } since ? [Unanswered(since)] : [],
                Outages = outages,
            };
        }
    }

    /// <summary>What bringing DssHarness on a host to this build took, kept over every try of asking it.</summary>
    private sealed class Taken
    {
        /// <summary>What it took, as a line says it; <see langword="null"/> where it took nothing.</summary>
        public string? Said { get; set; }
    }

    /// <summary>What bringing DssHarness on a host to this build took, where the host has not answered as that build since.</summary>
    private string Unanswered(string brought) => $"{brought}, and it has not answered as {_identity.Current.Version} since";

    /// <summary>
    /// Measures a host reached through a transport, once. A WSL distribution or an ssh host is reached first, so that a host
    /// that cannot be reached at all is reported as that, and never as a host missing something nobody could look for.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The host's connection was lost (<see cref="HostOutages.LostAsking"/>): under a question, or, where a try before this one
    /// lost it (<paramref name="lostBefore"/>), as it was never connected to again.
    /// </exception>
    private async Task<HostReport> InspectOnceAsync(
        HarnessContext context,
        HostId host,
        HostQuestions questions,
        Taken taken,
        bool lostBefore,
        CancellationToken cancellationToken)
    {
        var opened = await _connector.ConnectAsync(context, host, [DotnetProgram], cancellationToken).ConfigureAwait(false);
        var found = new HostReport
        {
            Host = host,
            Os = opened.Os,
            Processor = opened.Processor,

            // Read here, where the configuration is, so that what is sent to this host can have it hold
            // itself awake: its own copy has no configuration to read until a first sync has put one there.
            KeepAwake = context.Config.Hosts.SettingsFor(host).KeepAwake is { Count: > 0 } awake ? [.. awake] : [],
            KeepAwakeEnvironment = new EnvironmentVariables(context.Config.Hosts.SettingsFor(host).Env),

            // Said with what inspection did there, so how long a host took to wake is seen beside the window
            // it was given.
            Actions = opened.Woke is { } woke ? [woke] : [],
            HoldAwakeSeconds = context.Config.Hosts.Ssh.GetValueOrDefault(host.Name) is { } ssh && host.Kind == HostKind.Ssh
                ? ssh.HoldAwakeSeconds
                : 0,
        };

        if (opened.Connection is not { } connection)
        {
            if (opened.Lost is { } lost)
            {
                throw HostOutages.LostAsking(new HostCallEnd.Lost(lost, Unreached: false));
            }

            if (lostBefore && opened.Unreached)
            {
                throw HostOutages.LostAsking(new HostCallEnd.Lost(opened.Problem.TrimEnd('.'), Unreached: true));
            }

            return found with { Reason = opened.Problem };
        }

        try
        {
            var prepared = await PrepareAsync(found, connection, questions, taken, cancellationToken).ConfigureAwait(false);

            // Reached here, and nowhere else, so a host is held when the command ends however the command
            // then ended - a sibling host whose measuring failed included.
            _holds.Reached(prepared);

            return prepared;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && HostConnector.Unreached(ex) is { } reason)
        {
            // Its transport stopped starting part way through: this host cannot take legs, and the
            // others are still measured.
            return found with { Reason = reason };
        }
        catch (ProgramStartException ex)
        {
            // A program of the host's own no command line sent there carries as its program - its dotnet off the PATH at
            // a path holding a space - refused before anything was sent, saying why and where to move it: this host
            // cannot take legs, and the others are still measured.
            return found with { Reason = ex.Message };
        }
    }

    /// <summary>Brings DssHarness on a reachable host to this machine's build, then asks it what the host is.</summary>
    private async Task<HostReport> PrepareAsync(
        HostReport found,
        HostConnection connection,
        HostQuestions questions,
        Taken taken,
        CancellationToken cancellationToken)
    {
        var root = _identity.Current;
        var dotnet = connection.Located(DotnetProgram);

        if (dotnet is not { Present: true })
        {
            return found with { Reason = NoSdk(dotnet, null, connection) };
        }

        var chosen = await DotnetSdksAsync(
            connection,
            _programs,
            on => RunAsync(on, on.Spell(DotnetProgram), ["--list-sdks"], cancellationToken),
            cancellationToken).ConfigureAwait(false);
        var sdks = chosen.Listing;

        // From here on the tool is listed, installed and updated there with the copy chosen.
        connection = chosen.Dotnet;

        if (!sdks.Succeeded)
        {
            return found with { Reason = NoSdk(dotnet, sdks, connection) };
        }

        var listed = chosen.Sdks;

        // Output that holds no SDK line is unreadable, not proof that no SDK is installed.
        if (listed.Count == 0 && !string.IsNullOrWhiteSpace(sdks.StandardOutput))
        {
            return found with
            {
                Reason = $"dotnet --list-sdks printed nothing this build can read as an SDK: {HostProbes.Quoted(HostProbes.AsConfigured(sdks.StandardOutput, connection))}",
            };
        }

        if (!chosen.Enough)
        {
            return found with
            {
                Reason = $"{ToolPackage.Id} needs the .NET {ToolPackage.MinimumSdkMajor} SDK there, and it has {chosen.Versions}; "
                    + $"nothing was changed there: {ToolTrial.Remedy}",
            };
        }

        // Where the SDK is installed is how a Windows host is told from any other before DssHarness
        // runs there; the kind of shell alone cannot say, since PowerShell runs on both.
        var windowsHost = listed.Any(sdk => sdk.OnWindows);

        var package = _package?.Current ?? RunningPackage.Release;

        if (package.Refused is { } refused)
        {
            return found with { Reason = refused };
        }

        // A build of one's own is on no feed a host could install it from, and is not the release the host has: it is kept
        // beside that one, which is neither read nor changed.
        var (reason, brought) = package.Own is { } own
            ? await HandOver(connection).BringAsync(own, connection, windowsHost, cancellationToken).ConfigureAwait(false)
            : await BringToThisBuildAsync(found.Host, connection, windowsHost, root, cancellationToken).ConfigureAwait(false);

        if (reason is not null)
        {
            return found with { Reason = reason };
        }

        taken.Said = brought ?? taken.Said;

        return await AskAsync(found, taken.Said, connection, ToolThere(package.Own?.FolderOf(ownBuilds!.By(connection)), windowsHost, connection.Shell), questions, root, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Hands a build of one's own to the host of <paramref name="connection"/>, each program it runs there waited for to its end (<see cref="ChangedAsync"/>).</summary>
    private OwnBuildHandOver HandOver(HostConnection connection)
        => new((asked, input, doing, token) => ChangedAsync(connection, asked.Program, asked.Arguments, doing, token, input), _fileSystem, ownBuilds!, line => _output?.Warn(ToolPackage.Command, line));

    /// <summary>
    /// Where this build is on the host, as a command there is given it, as a reader is shown it and what is said of the place. Global tools are installed
    /// under the home directory, and a build of one's own is kept there, which is where programs start on every kind of host. Neither is
    /// usually on the PATH of a command run over ssh or with wsl.exe --exec, which reads no login profile, so the path is spelt out.
    /// </summary>
    private static (string Path, string Shown, string Where) ToolThere(string? own, bool windowsHost, RemoteShell shell)
    {
        var program = ToolPackage.ProgramOn(windowsHost);

        return own is null
            ? (ToolPackage.PathFromHome(windowsHost, shell), ToolPackage.ShownFromHome(windowsHost), "where global tools are installed")
            : (OwnBuildPlace.At(shell, own, program), $"~/{string.Join('/', [.. OwnBuildPlace.Directories, own, program])}", "where this machine's own build was put");
    }

    /// <summary>
    /// Installs DssHarness on the host at this machine's version, or updates it to that version, as needed.
    /// Versions only move up: a host that is behind is updated, and a host that is ahead stops everything until
    /// this machine catches up, because moving the host down would undo an update somebody else made.
    /// </summary>
    /// <returns>Why the host cannot be brought to this build, or what bringing it there took, if anything.</returns>
    /// <exception cref="HarnessException">The host has a newer DssHarness than this machine.</exception>
    private async Task<(string? Reason, string? Action)> BringToThisBuildAsync(
        HostId host,
        HostConnection connection,
        bool windowsHost,
        ToolIdentity root,
        CancellationToken cancellationToken)
    {
        var tools = await RunAsync(
            connection,
            connection.Spell(DotnetProgram),
            ToolPackage.ListArguments(),
            cancellationToken).ConfigureAwait(false);

        if (!tools.Succeeded || !HostProbes.TryReadToolVersion(tools.StandardOutput, ToolPackage.Id, out var installed))
        {
            return (HostProbes.Failure("its global .NET tools could not be listed", tools, connection), null);
        }

        if (installed is null)
        {
            var install = await RunToolCommandAsync(connection, "install", root.Version, cancellationToken).ConfigureAwait(false);

            return install.Succeeded
                ? (null, $"installed {ToolPackage.Id} {root.Version}")
                : (HostProbes.Failure($"installing {ToolPackage.Id} {root.Version} from nuget.org there failed; a host runs only a version published on nuget.org", install, connection), null);
        }

        if (!SemanticVersion.TryParse(installed, out var hostVersion) || !SemanticVersion.TryParse(root.Version, out var rootVersion))
        {
            return ($"{ToolPackage.Id} {installed} there cannot be compared with {root.Version} here", null);
        }

        var order = SemanticVersion.Compare(hostVersion, rootVersion);

        if (order > 0)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"{host} has {ToolPackage.Id} {installed}, newer than this machine's {root.Version}. Versions only move up, "
                + $"so update this machine first, once no {ToolPackage.Id} runs on it: {ToolUpdateService.FromBeside(new ToolUpdateRequest())}");
        }

        if (order == 0)
        {
            return (null, null);
        }

        if (await WhyNotUpdateAsync(connection, windowsHost, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return (busy, null);
        }

        if (await WhyNotStartedAsync(connection, windowsHost, installed, root.Version, cancellationToken).ConfigureAwait(false) is { } unstarted)
        {
            return (unstarted, null);
        }

        // Asked again: the trial took as long as a download, and another command may have started there meanwhile.
        if (await WhyNotUpdateAsync(connection, windowsHost, cancellationToken).ConfigureAwait(false) is { } since)
        {
            return (since, null);
        }

        // No --allow-downgrade: the host is behind, so an update can only move it up.
        var update = await RunToolCommandAsync(connection, "update", root.Version, cancellationToken).ConfigureAwait(false);

        return update.Succeeded
            ? (null, $"updated {ToolPackage.Id} {installed} to {root.Version}")
            : (HostProbes.Failure($"updating {ToolPackage.Id} {installed} to {root.Version} there failed; a host runs only a version published on nuget.org", update, connection), null);
    }

    /// <summary>
    /// The <c>dotnet</c> of a host the tool is installed and updated with there (<see cref="DotnetSdks{T}"/>): the one found, or
    /// the first of the others whose SDKs are new enough, the connection answered with spelling it.
    /// </summary>
    /// <param name="connection">The connection, which carries the <c>dotnet</c> found there.</param>
    /// <param name="programs">Finds the others.</param>
    /// <param name="list">Runs <c>--list-sdks</c> with the <c>dotnet</c> a connection spells.</param>
    /// <param name="cancellationToken">Stops the lookups.</param>
    internal static Task<DotnetSdks<HostConnection>> DotnetSdksAsync(
        HostConnection connection,
        IHostProgramResolver programs,
        Func<HostConnection, Task<ProcessResult>> list,
        CancellationToken cancellationToken)
        => DotnetSdks<HostConnection>.ChooseAsync(
            connection,
            async () =>
            [
                .. (await programs.OthersAsync(connection, DotnetProgram, ToolSearchDirectories.Posix, cancellationToken).ConfigureAwait(false))
                    .Select(path => connection with
                    {
                        Programs = new Dictionary<string, ProgramLocation>(connection.Programs, StringComparer.Ordinal)
                        {
                            [DotnetProgram] = new ProgramLocation(DotnetProgram, ProgramFound.OffPath, path),
                        },
                    }),
            ],
            list);

    /// <summary>
    /// Why <paramref name="version"/> would not run on the host, or <see langword="null"/> where it does: put in a directory
    /// of its own there by the very <c>dotnet</c> that would update the tool, and started from it as the installed one is
    /// started, so its program looks for .NET where the installed one's will - in the directory <c>DOTNET_ROOT</c> names, else
    /// where the system registers one, else where the system's installer puts it - and never in the home directory, where
    /// <c>dotnet</c> itself may have been found. Taken away again, whatever it said. Nothing installed there is touched, so a
    /// release that cannot run there replaces none that does.
    /// </summary>
    private async Task<string?> WhyNotStartedAsync(HostConnection connection, bool windowsHost, string installed, string version, CancellationToken cancellationToken)
    {
        // Commands start in the home directory on every kind of host.
        var separator = connection.Shell == RemoteShell.Cmd ? '\\' : '/';
        var directory = string.Join(separator, ToolPackage.TrialFromHome(version));
        var kept = $"{ToolPackage.Id} {installed} there was left as it is";
        var dotnet = connection.Spell(DotnetProgram);
        var trying = $"as {ToolPackage.Id} {version} was being tried there";
        var put = await ChangedAsync(connection, dotnet, ToolPackage.TrialArguments(version, directory), trying, cancellationToken).ConfigureAwait(false);

        if (!put.Succeeded)
        {
            return ToolTrial.SdkTooOld(put)
                ? $"{ToolPackage.Id} {version} is built for a newer .NET than the SDKs there, so {kept}: {ToolTrial.Remedy}"
                : HostProbes.Failure($"{kept}: putting {version} beside it to try it failed; a host runs only a version published on nuget.org", put, connection);
        }

        var started = await ChangedAsync(connection, directory + separator + ToolPackage.ProgramOn(windowsHost), ["--version"], trying, cancellationToken).ConfigureAwait(false);
        var over = await ChangedAsync(connection, dotnet, ToolPackage.TrialOverArguments(directory), trying, cancellationToken).ConfigureAwait(false);

        if (!over.Succeeded)
        {
            _output?.Warn(ToolPackage.Command, $"{connection.Host}: {HostProbes.Failure($"the {ToolPackage.Id} {version} tried in '~/{string.Join('/', ToolPackage.TrialFromHome(version))}' could not be taken away", over, connection)}");
        }

        return ToolTrial.Runs(started, version)
            ? null
            : HostProbes.Failure($"{ToolPackage.Id} {version} does not run there, so {kept}; {ToolTrial.Remedy}", started, connection);
    }

    /// <summary>Runs <c>dotnet tool install</c> or <c>update</c> for exactly <paramref name="version"/>, from nuget.org alone.</summary>
    private Task<ProcessResult> RunToolCommandAsync(HostConnection connection, string verb, string version, CancellationToken cancellationToken)
        => ChangedAsync(
            connection,
            connection.Spell(DotnetProgram),
            ToolPackage.ChangeArguments(verb, version),
            verb == "install" ? $"as {ToolPackage.Id} {version} was being installed there" : $"as {ToolPackage.Id} was being updated to {version} there",
            cancellationToken);

    /// <summary>Asks DssHarness on the host which build it is and what the host is, and checks the build is this machine's.</summary>
    /// <param name="found">What is known of the host so far.</param>
    /// <param name="brought">
    /// What bringing DssHarness there to this machine's build took - installing it, or updating it - or
    /// <see langword="null"/> where it took nothing.
    /// </param>
    /// <param name="connection">The connection to the host.</param>
    /// <param name="tool">Where this build is there (<see cref="ToolThere"/>).</param>
    /// <param name="questions">What the host is asked about itself.</param>
    /// <param name="root">This machine's build.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <remarks>
    /// An install or an update that ran is said with whether the host then answered as the build it was brought
    /// to - the one reading of the version it runs that is not the installer's word - and what stopped the host
    /// answering after it is said as coming after it. Measured: an update said alone, beside every leg on that
    /// host warned that DssHarness there did not answer, left a reader unable to tell which version it runs.
    /// </remarks>
    private async Task<HostReport> AskAsync(
        HostReport found,
        string? brought,
        HostConnection connection,
        (string Path, string Shown, string Where) tool,
        HostQuestions questions,
        ToolIdentity root,
        CancellationToken cancellationToken)
    {
        // Until the host answers as this build, an install or update there is one it has not answered as since.
        var unread = brought is null ? found : found with { Actions = [.. found.Actions, Unanswered(brought)] };

        // Why the host cannot take legs, after whatever bringing it to this build took.
        HostReport Stopped(HostReport report, string why) => report with { Reason = brought is null ? why : $"{brought}, then {why}" };

        var emulators = questions.Emulators;

        var (toolPath, shownTool, where) = tool;

        // Carried so the host marks where its own answer begins: an inspection that fails quotes what the
        // host said into this host's reason, and unmarked that quotation is whatever reached its streams ahead of
        // the agent (see HostAgentProtocol.StartedLine).
        var nonce = HostAgentProtocol.NewNonce();

        var request = new HostAgentRequest
        {
            Kind = HostAgentRequestKind.Info,
            Nonce = nonce,
            Emulators = new Dictionary<string, EmulatorConfig>(emulators, StringComparer.OrdinalIgnoreCase),
            DeveloperEnvironments = new Dictionary<string, DeveloperEnvironmentConfig>(questions.DeveloperEnvironments, StringComparer.OrdinalIgnoreCase),
            Programs = [.. questions.Programs],
            ToolSearchDirectories = new Dictionary<string, List<string>>(
                questions.SearchDirectories,
                StringComparer.OrdinalIgnoreCase),
            Floors = [.. questions.Floors],
            InDeveloperEnvironments = [.. questions.Looks],
            SpaceAt = questions.Room.SpaceAt,
            Builds = [.. questions.Room.Builds],
        };

        // One line, held open until the host has answered, however long its witnesses, developer environments and floors
        // take there - each waited for to its own end on the host, and the whole told here while it lasts. The person's
        // stop ends ssh or wsl.exe here, which ends the input there and stops any witness still running.
        ProcessResult answer;

        try
        {
            answer = await StartedAsync(connection, toolPath, [HostAgentProtocol.CommandName], cancellationToken, HostAgentProtocol.Input(request), holdOpen: true)
                .ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && HostConnector.Unreached(ex) is { } unreached)
        {
            // Its transport stopped starting: said as coming after whatever bringing it here took, as any other stop is.
            return Stopped(unread, unreached);
        }

        // From the host's own marker on, on each stream, before any of this is quoted or read: a host that
        // never reached its agent wrote no marker, and then the whole of what it said is all there is to go
        // on. A profile that prints a '{' would otherwise be read as the start of the answer, too.
        var served = HostAgentProtocol.SinceServing(answer.StandardError, nonce);

        answer = answer with
        {
            StandardOutput = HostAgentProtocol.SinceServing(answer.StandardOutput, nonce),
            StandardError = served,

            // What a call made before this one said is ahead of the marker as the shell's words are.
            EarlierError = served.Length < answer.StandardError.Length ? string.Empty : answer.EarlierError,
        };

        // Read once what a profile said is cut away, since it is quoted: a connection that ended is no tool that did not answer.
        if (HostOutages.LostUnder(answer, connection) is { } lost)
        {
            throw HostOutages.LostAsking(lost);
        }

        if (!answer.Succeeded)
        {
            return Stopped(unread, HostProbes.Failure($"{ToolPackage.Id} did not answer from {shownTool}, {where}", answer, connection));
        }

        var start = answer.StandardOutput.IndexOf('{', StringComparison.Ordinal);

        if (start < 0)
        {
            return Stopped(unread, $"{ToolPackage.Id} at {shownTool} answered with no document: {HostProbes.Quoted(HostProbes.AsConfigured(answer.StandardOutput, connection))}");
        }

        var document = answer.StandardOutput[start..];

        // The build is identified before the rest of the answer is read, so a build that answers in another
        // shape is still reported as the build it is, with the remedy for that.
        if (!TryReadIdentity(document, out var version, out var assemblySha256, out var problem))
        {
            return Stopped(unread, $"{ToolPackage.Id} at {shownTool} answered in a form this build cannot read: {problem}");
        }

        if (!string.Equals(version, root.Version, StringComparison.Ordinal))
        {
            return Stopped(unread, $"{ToolPackage.Id} there reports {version}, and {root.Version} was expected");
        }

        if (!string.Equals(assemblySha256, root.AssemblySha256, StringComparison.OrdinalIgnoreCase))
        {
            return Stopped(
                unread,
                $"{ToolPackage.Id} {version} there is a different build from this machine's although the versions match, "
                    + "so one of the two is not the package published on nuget.org; on the machine that has a local build, run "
                    + $"dotnet tool uninstall --global {ToolPackage.Id}, then dotnet tool install --global {ToolPackage.Id} --version {version}");
        }

        // It answered as this build: whatever bringing it here took, took.
        var read = brought is null ? found : found with { Actions = [.. found.Actions, $"{brought}, and it answers as {root.Version}"] };

        HostAgentInfo? info;

        try
        {
            info = JsonSerializer.Deserialize<HostAgentInfo>(document, HostAgentProtocol.JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // A shape the serializer refuses, or a member its record refuses as it is set - a room measured below none
            // among them (RoomReading.Measured) - alike: an answer no build of this tool gives. The serializer's refusal
            // is said with where it stands in the answer as a file's refusal is (JsonRefusal), '$.programs[0]'; a record's
            // own says what it refused by its own words alone, the member and the count it names.
            return Stopped(
                read,
                $"{ToolPackage.Id} at {shownTool} answered in a form this build cannot read: {(ex is JsonException json ? Json.JsonRefusal.Said(json) : ex.Message)}");
        }

        return info is null
            ? Stopped(read, $"{ToolPackage.Id} at {shownTool} answered with an empty document")
            : Answered(read, info with
            {
                // What the host found is said under the name the configuration declares, as everything the host
                // says is: an emulator's witness, a developer environment, a program or a disk can print the host's
                // address. What is matched or used as it is - a path, a version - is left as it is.
                Emulators = info.Emulators.ToDictionary(
                    check => check.Key,
                    check => check.Value with
                    {
                        Reason = Said(check.Value.Reason, connection),
                        Witnessed = Said(check.Value.Witnessed, connection),
                    },
                    StringComparer.OrdinalIgnoreCase),
                DeveloperEnvironments = info.DeveloperEnvironments.ToDictionary(
                    check => check.Key,
                    check => check.Value with { Reason = Said(check.Value.Reason, connection) },
                    StringComparer.OrdinalIgnoreCase),
                Programs = [.. info.Programs.Select(location => Said(location, connection))],
                InDeveloperEnvironments = [.. info.InDeveloperEnvironments.Select(look => look with
                {
                    Programs = [.. look.Programs.Select(location => Said(location, connection))],
                    Unestablished = Said(look.Unestablished, connection),
                })],
                Space = info.Space is { } space ? Said(space, connection) : null,
                Builds = [.. info.Builds.Select(room => room with { Room = Said(room.Room, connection) })],

                // A WSL distribution runs on this machine, which admits its heavy legs by its own settings file: the
                // distribution's is another machine's to them.
                MachineSettings = connection.Host.Kind == HostKind.Wsl
                    ? _agent.MachineSettings()
                    : info.MachineSettings is { } settings ? settings with { Problem = Said(settings.Problem, connection) } : null,
                HeavyLine = connection.Host.Kind == HostKind.Wsl
                    ? _agent.HeavyLine()
                    : info.HeavyLine is { } line ? line with { Unread = Said(line.Unread, connection) } : null,
            }, new HostSession(connection, toolPath));
    }

    /// <summary>
    /// Why DssHarness on the host must not be updated now, or <see langword="null"/> when nothing is
    /// running it. An update replaces the files of a DssHarness that is running on Linux and macOS,
    /// and fails part way on Windows; either way a run in progress there would be harmed.
    /// </summary>
    private async Task<string?> WhyNotUpdateAsync(HostConnection connection, bool windowsHost, CancellationToken cancellationToken)
    {
        var (unlisted, running) = await AnyRunningAsync(connection, windowsHost, cancellationToken).ConfigureAwait(false);

        if (!running)
        {
            return unlisted;
        }

        var (processes, untold) = await RunningThereAsync(connection, windowsHost, cancellationToken).ConfigureAwait(false);

        if (untold is not null || Working(processes).Count > 0)
        {
            return untold ?? Busy(Working(processes));
        }

        if (processes.Count == 0)
        {
            return null;
        }

        // A hold a command left there, keeping the host awake between commands, is a DssHarness running there too, and no
        // work: nothing ends it before its seconds are up but a command's own keepAwake there, which no command gets to
        // while the host cannot be updated. So it is ended through the DssHarness there, whatever its version, and its
        // process waited for as it next reads its state.
        string? stands = null;

        return await ProgramWait.ToItsEndAsync(
                token => HoldsEndedAsync(connection, windowsHost, processes, why => stands = why, token),
                $"{Names(processes)}, which keeps {connection.Host} awake between commands, to end",
                told => ProgramWait.Told(_output, ToolPackage.Command)(told with { Progress = stands }),
                _clock,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Ends the holds of <paramref name="holds"/> on the host and waits until their processes have gone, or says why
    /// DssHarness there must not be updated: a hold that could not be ended, or another DssHarness started meanwhile. The end
    /// is asked again at each look for as long as a process stands: a hold another machine's command leaves while this waits
    /// is ended in its turn, and 0.7.3 and the releases before it say a hold ended whose file they could not remove, a
    /// scanner at it for a moment among the reasons. One that stands however often it is asked is waited for, with when it
    /// ends by itself and how it is ended by hand told as soon as it is known and every time the wait is.
    /// </summary>
    private async Task<string?> HoldsEndedAsync(HostConnection connection, bool windowsHost, IReadOnlyList<HostProcess> holds, Action<string> stands, CancellationToken cancellationToken)
    {
        for (var asked = 1; holds.Count > 0; asked++)
        {
            if (await _holds.EndAsync(connection, ToolPackage.PathFromHome(windowsHost, connection.Shell), cancellationToken).ConfigureAwait(false) is { } why)
            {
                return $"{Names(holds)} keeps it awake between commands and could not be ended, "
                    + $"so {ToolPackage.Id} there was not updated to {_identity.Current.Version}: {why}";
            }

            await Task.Delay(_holds.StopsWithin, cancellationToken).ConfigureAwait(false);

            var (processes, untold) = await RunningThereAsync(connection, windowsHost, cancellationToken).ConfigureAwait(false);

            if (untold is not null || Working(processes).Count > 0)
            {
                return untold ?? Busy(Working(processes));
            }

            holds = processes;

            // A hold that was ended has gone by its second look: one that has not is said once, with what is known of it.
            if (asked == AsksBeforeSaid && holds.Count > 0)
            {
                var stood = await StandsAsync(connection, windowsHost, holds, cancellationToken).ConfigureAwait(false);

                stands(stood);
                _output?.Info(ToolPackage.Command, $"{connection.Host}: waits for {Names(holds)}, which keeps it awake between commands, to end: {stood}");
            }
        }

        return null;
    }

    /// <summary>How many times a hold is asked to end before the wait for its process is said: a hold that was ended has gone by then, so most updates say nothing.</summary>
    private const int AsksBeforeSaid = 3;

    /// <summary>
    /// What is said of the holds of <paramref name="holds"/> that stand though the DssHarness on the host answered that they
    /// ended: when they end by themselves, where the hold's file still says so there, and what ends them now.
    /// </summary>
    private async Task<string> StandsAsync(HostConnection connection, bool windowsHost, IReadOnlyList<HostProcess> holds, CancellationToken cancellationToken)
    {
        var state = await HoldThereAsync(connection, windowsHost, cancellationToken).ConfigureAwait(false);
        var until = state is not null && holds.Any(hold => hold.Generation == state.Generation)
            ? $"its file '{HoldAwakeStore.FileName}' could not be removed there, so it ends by itself at {state.Until.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC"
            : "its hold was ended, and it goes on";
        var ids = holds.Select(hold => hold.Process.Id.ToString(CultureInfo.InvariantCulture));

        return $"{until}; to end it now, run '{(windowsHost ? $"taskkill /F {string.Join(' ', ids.Select(id => $"/PID {id}"))}" : $"kill {string.Join(' ', ids)}")}' there";
    }

    /// <summary>
    /// The hold that stands on the host, as its file there says it; <see langword="null"/> where it says none or could not be
    /// read, for any reason: what it adds is words, and no reason to end a wait.
    /// </summary>
    private async Task<HoldAwakeState?> HoldThereAsync(HostConnection connection, bool windowsHost, CancellationToken cancellationToken)
    {
        var (program, arguments, input) = UserState.Printing(HoldAwakeStore.FileName, windowsHost);

        try
        {
            var printed = await RunAsync(connection, program, arguments, cancellationToken, input).ConfigureAwait(false);

            return printed.Succeeded ? HoldAwakeStore.Parse(printed.StandardOutput) : null;
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex) || ex is ProgramStartException)
        {
            return null;
        }
    }

    private static string Names(IReadOnlyList<HostProcess> processes) => string.Join(", ", processes.Select(one => ToolUpdateService.Describe(one.Process)));

    /// <summary>
    /// Each DssHarness on the host, by its process, what it was asked, and the hold it keeps where it is this user's; or
    /// why they could not be told apart. Asked only where the plain listing shows one: what each was asked is on the
    /// command lines, read apart from the names, since a program's path may hold a space.
    /// </summary>
    private async Task<(IReadOnlyList<HostProcess> Processes, string? Untold)> RunningThereAsync(HostConnection connection, bool windowsHost, CancellationToken cancellationToken)
    {
        if (windowsHost)
        {
            var table = await RunAsync(connection, WindowsHostProcesses.Program, WindowsHostProcesses.Asking(ToolPackage.Command + ".exe"), cancellationToken).ConfigureAwait(false);

            // An administrator is shown every user's command line, so whose each is is asked of Windows, not told by its line.
            return table.Succeeded
                ? ([.. WindowsHostProcesses.Read(table.StandardOutput)
                    .Select(one => new HostProcess(one.Process, one.Own ? HoldAwakeService.GenerationOf(one.Process.CommandLine) : null))], null)
                : ([], Untold(table));
        }

        // Each column an option of its own: in one, the systems part "pid=,comm=" differently.
        var named = await RunAsync(connection, "ps", ["-A", "-ww", "-o", "pid=", "-o", "uid=", "-o", "comm="], cancellationToken).ConfigureAwait(false);

        if (!named.Succeeded)
        {
            return ([], Untold(named));
        }

        var running = LineSplitter.LinesOf(named.StandardOutput)
            .Select(line => ProcessTable.SplitLeading(line, 2))
            .Where(one => HostProbes.IsProgram(one.Remainder.Trim(), windows: false, ToolPackage.Command)
                && int.TryParse(one.Fields[0], CultureInfo.InvariantCulture, out _))
            .Select(one => (Id: int.Parse(one.Fields[0], CultureInfo.InvariantCulture), User: one.Fields[1]))
            .ToList();

        if (running.Count == 0)
        {
            return ([], null);
        }

        var asked = await RunAsync(connection, "ps", ["-A", "-ww", "-o", "pid=", "-o", "args="], cancellationToken).ConfigureAwait(false);

        if (!asked.Succeeded)
        {
            return ([], Untold(asked));
        }

        var user = await RunAsync(connection, "id", ["-u"], cancellationToken).ConfigureAwait(false);

        if (!user.Succeeded)
        {
            return ([], Untold(user));
        }

        var lines = LineSplitter.LinesOf(asked.StandardOutput)
            .Select(line => ProcessTable.SplitLeading(line, 1))
            .Where(one => one.Fields.Count == 1)
            .GroupBy(one => one.Fields[0], StringComparer.Ordinal)
            .ToDictionary(one => one.Key, one => one.First().Remainder.Trim(), StringComparer.Ordinal);

        // One the later listing leaves out ended between the two, as a hold just ended does; another may have started by
        // then, which the names did not show, so both are read again.
        if (running.Any(one => !lines.ContainsKey(one.Id.ToString(CultureInfo.InvariantCulture))))
        {
            return await RunningThereAsync(connection, windowsHost, cancellationToken).ConfigureAwait(false);
        }

        // Another user's hold is kept among that user's own data, which nothing asked as this one ends.
        return ([.. running
            .Select(one => (one.Id, one.User, Line: lines[one.Id.ToString(CultureInfo.InvariantCulture)]))
            .Select(one => new HostProcess(
                new SampledProcess(one.Id, null, ToolPackage.Command, null, one.Line),
                one.User == user.StandardOutput.Trim() ? HoldAwakeService.GenerationOf(one.Line) : null))], null);

        string Untold(ProcessResult failed)
            => HostProbes.Failure($"{ToolPackage.Id} is running there and what it was asked could not be read, so it was not updated", failed, connection);
    }

    /// <summary>The DssHarness processes of <paramref name="processes"/> that hold nothing awake for this user: a command at work, which an update would harm.</summary>
    private static List<SampledProcess> Working(IReadOnlyList<HostProcess> processes)
        => [.. processes.Where(one => one.Generation is null).Select(one => one.Process)];

    private string Busy(IReadOnlyList<SampledProcess> working)
        => $"{ToolPackage.Id} is running there ({string.Join(", ", working.Select(ToolUpdateService.Describe))}), so it was not updated to "
            + $"{_identity.Current.Version}; run again once it has finished";

    /// <summary>A DssHarness on a host, and the hold it keeps where it is one this user's update may end.</summary>
    private sealed record HostProcess(SampledProcess Process, string? Generation);

    /// <summary>
    /// Whether DssHarness is running on the host, by the names of its processes; or why that could not be told.
    /// </summary>
    private async Task<(string? Unlisted, bool Running)> AnyRunningAsync(HostConnection connection, bool windowsHost, CancellationToken cancellationToken)
    {
        var listing = windowsHost
            ? await RunAsync(connection, "tasklist", ["/FO", "CSV", "/NH"], cancellationToken).ConfigureAwait(false)
            : await RunAsync(connection, "ps", ["-A", "-o", "comm="], cancellationToken).ConfigureAwait(false);

        if (!listing.Succeeded)
        {
            return (HostProbes.Failure("its running processes could not be listed, so DssHarness there was not updated", listing, connection), false);
        }

        return (null, HostProbes.ListsProcess(listing.StandardOutput, ToolPackage.Command));
    }

    /// <summary>
    /// Why the host cannot run the SDK, told apart by what looking for <c>dotnet</c> established. "It is
    /// not installed" and "it is installed where a command run without a login shell cannot see it" call
    /// for different things to be done, and reporting the first for the second sends somebody to install
    /// a second copy of what is already there.
    /// </summary>
    /// <param name="dotnet">Where <c>dotnet</c> was found, or <see langword="null"/> when it was never looked for.</param>
    /// <param name="sdks">What running it did, or <see langword="null"/> when it was never run.</param>
    /// <param name="connection">The connection it was run through.</param>
    private static string NoSdk(ProgramLocation? dotnet, ProcessResult? sdks, HostConnection connection)
    {
        var sdk = $"the .NET {ToolPackage.MinimumSdkMajor} SDK";

        if (dotnet is not { There: true })
        {
            // Asked of the look as every reader of one that started nothing asks it (ProgramLocation.Unstarted): none there
            // only where it found none, and otherwise the search's own reason where it has one - the host answered, and the
            // search could not look where it was told to, which running again does not change. A host that did not
            // answer leaves no reason, and running again may well change that.
            var located = dotnet ?? new ProgramLocation(DotnetProgram, ProgramFound.Unreadable);

            return located.Unstarted(
                $"{sdk} is not installed there: 'dotnet' is neither on the PATH of a command run without a login "
                    + $"shell nor in any of the directories an installer uses; install it there, or run "
                    + $"'{ToolPackage.Id} {ToolProvisionService.CommandName}'",
                why => $"whether {sdk} is installed there could not be established: {why}"
                    + (located.Reason is null ? $"; run again once it does, and see '{ToolPackage.Id} legs' for what answered" : string.Empty));
        }

        // Reached only when dotnet was found and then would not run: a partial install, a broken
        // permission, or an architecture the host cannot execute. What it said is the whole diagnosis.
        // Found off the PATH, it was found by listing POSIX paths: one in a directory from the home is spelt
        // from the home the host said, which is written as ~.
        var where = dotnet.Found == ProgramFound.OffPath
            ? $"'dotnet' is installed at '{HomeShorthand.For([connection.Home], PlatformNames.Linux).Shown(dotnet.Path ?? string.Empty)}', off the PATH of a command run without a login shell, and did not run from there"
            : "'dotnet' is on the PATH of a command run without a login shell there, and did not run";

        return sdks is null ? where : HostProbes.Failure(where, sdks, connection);
    }

    /// <summary>
    /// Asks the host by <paramref name="program"/> what changes nothing there, waited for to its end
    /// (<see cref="StartedAsync"/>): lost under it, the host is asked again (<see cref="HostOutages.AnsweredAsync"/>).
    /// </summary>
    private Task<ProcessResult> RunAsync(HostConnection connection, string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken, ChildInput? input = null)
        => HostOutages.AnsweredAsync(StartedAsync(connection, program, arguments, cancellationToken, input), connection);

    /// <summary>
    /// Runs <paramref name="program"/>, which changes the tool on the host, waited for to its end (<see cref="StartedAsync"/>).
    /// The host lost under it is lost for this command: nothing here can ask whether the change goes on there still, so it is
    /// not begun again beside itself, and what was under way (<paramref name="doing"/>) is said with the loss.
    /// </summary>
    private Task<ProcessResult> ChangedAsync(HostConnection connection, string program, IReadOnlyList<string> arguments, string doing, CancellationToken cancellationToken, ChildInput? input = null)
        => HostOutages.AnsweredAsync(StartedAsync(connection, program, arguments, cancellationToken, input), connection, doing);

    /// <summary>
    /// Runs <paramref name="program"/> on the host, waited for to its end (<see cref="ProgramWait"/>): an install of the
    /// tool on a slow link, or a host whose witnesses take minutes, is waited for and told every few minutes, and only the
    /// person's stop - or ssh's own bounds, which the host's settings give - ends it.
    /// </summary>
    private Task<ProcessResult> StartedAsync(
        HostConnection connection,
        string program,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        ChildInput? input = null,
        bool holdOpen = false)
        => ProgramWait.ToItsEndAsync(
            token => _hostCommands.RunAsync(
                connection,
                new HostCommand
                {
                    Program = program,
                    Arguments = arguments,
                    StandardInput = input ?? string.Empty,
                    HoldStandardInputOpen = holdOpen,
                },
                token).SayingUnreached($"'{program}' on {connection.Host}", line => _output?.Warn(ToolPackage.Command, line)),
            $"'{program}' on {connection.Host} to answer",
            ProgramWait.Told(_output, ToolPackage.Command),
            _clock,
            cancellationToken);

    /// <summary><paramref name="text"/>, which the host said, under the name the configuration declares; nothing where it said nothing.</summary>
    private static string? Said(string? text, HostConnection connection) => text is null ? null : HostProbes.AsConfigured(text, connection);

    /// <summary><paramref name="room"/>, why it could not be measured - what the host said - under the name the configuration declares.</summary>
    private static RoomReading Said(RoomReading room, HostConnection connection)
        => room is RoomReading.Unmeasured { Why: var why } ? new RoomReading.Unmeasured(Said(why, connection)!) : room;

    /// <summary><paramref name="location"/>, with what the host said of it - why it is held, what a copy printed - under the name the configuration declares.</summary>
    private static ProgramLocation Said(ProgramLocation location, HostConnection connection) => location with
    {
        Reason = Said(location.Reason, connection),
        Judged = location.Judged is { } judged ? judged with { Problem = Said(judged.Problem, connection) } : null,
        PassedOver = location.PassedOver is { } first ? first with { Problem = Said(first.Problem, connection) } : null,
    };

    /// <summary>
    /// What the DssHarness on a host said about it, recorded in the report - each room it read told as it was told, but a
    /// place the walk of a path it measured the room at could not see past, which it carries (<see cref="UntoldPlace"/>),
    /// raised here, naming the place, as this machine's own walk raises it (<see cref="RoomReading.ToldOrRaised"/>): the
    /// one way an answer's rooms become the report's, so no reader of a report meets a room that tells nothing.
    /// </summary>
    /// <exception cref="UntoldPathException">The host's room could not be told past a place, which is named.</exception>
    private static HostReport Answered(HostReport found, HostAgentInfo info, HostSession? session) => found with
    {
        Os = info.Os,
        Processor = info.Processor,
        ToolVersion = info.Version,
        ToolPath = session?.ToolPath,
        Emulators = info.Emulators,
        DeveloperEnvironments = info.DeveloperEnvironments,

        // By each program's own name, compared exactly: cmake and CMake are two files on Linux. A
        // program answered twice is the same answer twice, and the later one stands.
        Programs = info.Programs
            .GroupBy(location => location.Program, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal),
        ProgramDirectories = new Processes.ProgramDirectories(info.RaisedDirectories, info.AppendedDirectories),
        InDeveloperEnvironments = info.InDeveloperEnvironments,

        // Its own room first, then each build directory's, in the order they were asked: the first untold is raised.
        Space = info.Space?.ToldOrRaised(),
        Builds = [.. info.Builds.Select(build => new ReportedBuildRoom(build.Path, build.Exists, build.RecordedBytes, build.Room.ToldOrRaised()))],
        Held = info.Held,
        MachineSettings = info.MachineSettings,
        HeavyLine = info.HeavyLine,
        MemoryUnread = info.MemoryUnread,
        Session = session,
    };

    /// <summary>Reads which build an answer came from, and nothing else of it.</summary>
    private static bool TryReadIdentity(
        string document,
        [NotNullWhen(true)] out string? version,
        [NotNullWhen(true)] out string? assemblySha256,
        out string problem)
    {
        version = null;
        assemblySha256 = null;
        problem = string.Empty;

        try
        {
            var parsed = JsonDepth.ParseDocument(document);
            var answer = parsed.RootElement;

            if (answer.ValueKind == JsonValueKind.Object
                && answer.TryGetProperty("version", out var versionValue)
                && versionValue.ValueKind == JsonValueKind.String
                && answer.TryGetProperty("assemblySha256", out var hashValue)
                && hashValue.ValueKind == JsonValueKind.String)
            {
                version = versionValue.GetString()!;
                assemblySha256 = hashValue.GetString()!;
                return true;
            }

            problem = "it names no version and assembly hash";
            return false;
        }
        catch (JsonException ex)
        {
            problem = ex.Message;
            return false;
        }
    }
}
