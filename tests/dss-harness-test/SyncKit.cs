using NSubstitute;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Application.Hosting;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// Builds the sync a test runs: this machine's side real, or read through the file system the test gives, and
/// whatever reaches a host what the test gives.
/// </summary>
internal static class SyncKit
{
    /// <summary>What an ordinary file written here says of whether it can be run: that it cannot, or nothing on Windows, which keeps no such thing.</summary>
    public static bool? RunsNotHere => OperatingSystem.IsWindows() ? null : false;

    /// <summary>
    /// Reads <paramref name="sourceRoot"/> and syncs it at once, as the sync command does for one host: the tree as it
    /// stands, for a test about anything but what moves between the reading and the carrying.
    /// </summary>
    public static async Task<SyncResult> SyncAsync(
        this ISyncService service,
        string sourceRoot,
        ISyncTransport transport,
        string destinationRoot,
        SyncOptions options,
        CancellationToken cancellationToken = default)
    {
        using var reading = await service.ReadSourceAsync(sourceRoot, cancellationToken);

        return await service.SyncAsync(reading, transport, destinationRoot, options, cancellationToken);
    }

    /// <summary>
    /// A sync service that reads any tree as a reading that packs nothing - a reading, as the service's own contract
    /// has it answer, where a bare double answers none - and does nothing else until a test says what.
    /// </summary>
    public static ISyncService ServiceDouble()
    {
        var sync = Substitute.For<ISyncService>();

        sync.ReadSourceAsync(default!, TestContext.Current.CancellationToken)
            .ReturnsForAnyArgs(call => Task.FromResult(MutationFixture.Reading(call.ArgAt<string>(0))));

        return sync;
    }

    /// <summary>Hosts' copies that each hold <paramref name="reading"/>, finished: what a sync that recorded it leaves.</summary>
    public static ISyncTransportFactory CopiesHolding(CopyReading reading)
        => Copies(_ => new SyncInspectAnswer(true, CopyMark.Complete) { Reading = reading });

    /// <summary>
    /// Hosts' copies as <paramref name="sync"/>, a double that writes nothing, leaves them: each finished and holding the
    /// reading of the run that last synced it - or, where <paramref name="finished"/> says that sync did not end, a copy
    /// whose last sync did not finish - and one it never synced not there.
    /// </summary>
    /// <param name="sync">The sync whose calls made the copies.</param>
    /// <param name="finished">Whether the last sync of a root ended; every sync did, where none is given.</param>
    public static ISyncTransportFactory CopiesSyncedBy(ISyncService sync, Func<string, bool>? finished = null) => Copies(root =>
    {
        var last = sync.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(ISyncService.SyncAsync) && Equals(call.GetArguments()[2], root))
            .Select(call => (SyncOptions)call.GetArguments()[3]!)
            .LastOrDefault();

        return last is null ? new SyncInspectAnswer(false, CopyMark.None)
            : finished?.Invoke(root) == false ? new SyncInspectAnswer(true, CopyMark.Unfinished)
            : new SyncInspectAnswer(true, CopyMark.Complete) { Reading = new CopyReading(last.Run?.Value, null, 0) };
    });

    /// <summary>Hosts' copies, each answering what <paramref name="found"/> says of its root when asked what it holds.</summary>
    private static ISyncTransportFactory Copies(Func<string, SyncInspectAnswer> found)
    {
        var copy = Substitute.For<ISyncTransport>();

        copy.InspectAsync(Arg.Any<string>(), Arg.Any<GitHistoryWanted?>(), Arg.Any<CancellationToken>())
            .Returns(call => found(call.ArgAt<string>(0)));

        var transports = Substitute.For<ISyncTransportFactory>();

        transports.For(Arg.Any<HostReport>()).Returns(copy);

        return transports;
    }

    /// <summary>
    /// A path beside <paramref name="temp"/>'s tree, never in it, for a copy a test syncs into: a copy inside the tree
    /// would be part of the tree the next reading of it takes.
    /// </summary>
    public static string CopyPath(TempDirectory temp)
        => temp.Beside("copy-");

    /// <summary>Removes a copy a test synced into, warning rather than failing where it cannot.</summary>
    public static void DeleteIfPresent(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                new HarnessFactory().FileSystem.DeleteDirectory(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TestContext.Current.AddWarning($"The sync copy at '{path}' could not be deleted: {ex.Message}");
        }
    }

    /// <summary>
    /// What a sync to <paramref name="host"/> raises where <paramref name="path"/> <paramref name="what"/> after the tree
    /// was read, before it was carried to <paramref name="copy"/>.
    /// </summary>
    public static string Moved(HostId host, string path, string what, string copy)
        => $"{host}: '{path}' {what} after the tree was read for this command, before it was carried to '{copy}', so "
            + "that copy cannot be made the tree that was read. It is left part made, and marked so: nothing runs against it "
            + "until a sync finishes it. Let the tree settle, then run again.";

    /// <summary>
    /// The transport this machine reads its own tree through - the same a host runs on its own side - over
    /// <paramref name="fileSystem"/>, or the real one, running git through <paramref name="git"/>, or the harness's own, on
    /// <paramref name="platform"/>, or this machine, whose home a root from <c>~/</c> is under.
    /// </summary>
    public static LocalSyncTransport Transport(HarnessFactory harness, IFileSystem? fileSystem = null, IGitClient? git = null, IHostPlatform? platform = null)
    {
        var files = fileSystem ?? harness.FileSystem;

        return new LocalSyncTransport(
            files,
            new ManifestBuilder(files, harness.Platform),
            git ?? harness.GitClient,
            platform ?? harness.Platform,
            WindowsDouble.Disks(),
            MutationWorkers.CopyClaims(files, harness.Output, harness.Identity),
            harness.RunLock);
    }

    /// <summary>
    /// The host's side of a sync served over <paramref name="transport"/>, <paramref name="isolation"/> saying what it hides -
    /// nothing where none is given - on <paramref name="platform"/>, or this machine, whose home a root from <c>~/</c> is under.
    /// </summary>
    /// <remarks>What it says as it serves goes to <paramref name="output"/>, where one is given.</remarks>
    public static SyncServeHandler Handler(ISyncTransport transport, IAgentIsolation? isolation = null, IHostPlatform? platform = null, IHarnessOutput? output = null)
        => new(transport, isolation ?? new TestIsolation(), new HostPlaces(new HarnessFactory().FileSystem, platform ?? new HostPlatform()), output ?? new HarnessFactory().Output);

    /// <summary>Deletes one file through <paramref name="transport"/>, its refusal raised.</summary>
    public static async Task DeleteFileAsync(this ISyncTransport transport, string root, string relativePath, CancellationToken cancellationToken)
    {
        HarnessException? refused = null;

        await transport.DeleteFilesAsync(root, [relativePath], file => refused = file.Refused, cancellationToken);

        if (refused is not null)
        {
            throw refused;
        }
    }

    /// <summary>The hash of a whole file, for a piece of one a test keeps and never puts in place.</summary>
    public static string AnyContent { get; } = FileContentHash.Of("a whole file"u8);

    /// <summary>
    /// The transport to a host on this machine whose agent is this build's own DssHarness, reached as any host is: each
    /// request one line of JSON on its standard input, its command parsed there, its answer read from its output. A file
    /// larger than <paramref name="pieceBytes"/>, where it is given, crosses in pieces of that many bytes; each request is made
    /// through <paramref name="hosts"/>, where a test gives what tells it of them.
    /// </summary>
    public static RemoteSyncTransport AgentHere(HarnessFactory harness, int? pieceBytes = null, IHostCommandRunner? hosts = null) => new(
        HostId.Ssh("vps"),
        new HostSession(new HostConnection { Host = HostId.Local }, CliRunner.CliProgram),
        hosts ?? new HostCommandRunner(harness.ProcessRunner),
        harness.Output,
        pieceBytes: pieceBytes);

    /// <summary>
    /// A sync service over this machine's side, read through <paramref name="fileSystem"/> or the real one: its
    /// configuration read by <paramref name="loader"/>, its hosts surveyed by <paramref name="inspector"/> and reached
    /// through <paramref name="transports"/> - by default, nothing that could reach a host by accident - and its own
    /// tree's files read for carrying through <paramref name="local"/> where the test gives one; asking
    /// <paramref name="git"/> of the tree, or the harness's own; holding the hosts' copies it writes in
    /// <paramref name="runLock"/>, or the harness's own; and told by <paramref name="windowsHost"/> what the Windows machine a
    /// WSL distribution runs on says of itself, or by one saying this machine's own identifier, as Windows itself reads it.
    /// Its waits for a lost host pass at once, unless <paramref name="clock"/> says otherwise.
    /// </summary>
    public static SyncService Service(
        HarnessFactory harness,
        IHarnessContextLoader? loader = null,
        IHostInspector? inspector = null,
        ISyncTransportFactory? transports = null,
        ISyncTransport? local = null,
        IFileSystem? fileSystem = null,
        IGitClient? git = null,
        IProcessIdentity? identity = null,
        IAgentIsolation? isolation = null,
        IWindowsPlaces? windows = null,
        RunLock? runLock = null,
        IWindowsHost? windowsHost = null,
        TimeProvider? clock = null)
    {
        var files = fileSystem ?? harness.FileSystem;
        var contexts = loader ?? harness.ContextLoader;

        return new SyncService(
            contexts,
            new ManifestBuilder(files, harness.Platform),
            local ?? Transport(harness, files),
            transports ?? Substitute.For<ISyncTransportFactory>(),
            new LegsService(contexts, inspector ?? Substitute.For<IHostInspector>(), new KnownTrees(), harness.Platform, harness.Output, files),
            git ?? harness.GitClient,
            files,
            harness.Platform,
            identity ?? harness.Identity,
            harness.Output,
            isolation ?? new TestIsolation(),
            windows ?? new WindowsDouble(),
            runLock ?? harness.RunLock,
            new TreeMachines(harness.Platform, files, windowsHost ?? new WindowsHostSaying(new WindowsHostTold(harness.Platform.MachineId.Id, null, null)), new WslSaying(), WindowsDouble.Disks()),
            clock ?? new JumpingClock());
    }

    /// <summary>
    /// The WSL distributions of this Windows machine, as a test says each tells of itself, counting each ask: a distribution it
    /// was given nothing for answers that it was never meant to be asked.
    /// </summary>
    /// <param name="told">What each distribution tells, by its name.</param>
    internal sealed class WslSaying(params (string Distribution, WslHostTold Told)[] told) : IWslHost
    {
        /// <summary>The distributions asked, in the order asked.</summary>
        public List<string> Asked { get; } = [];

        public Task<WslHostTold> TellAsync(string distribution, CancellationToken cancellationToken)
        {
            Asked.Add(distribution);

            return Task.FromResult(
                told.Where(one => string.Equals(one.Distribution, distribution, StringComparison.OrdinalIgnoreCase)).Select(one => one.Told).FirstOrDefault()
                    ?? new WslHostTold(null, null, $"the WSL distribution '{distribution}' was never meant to be asked"));
        }

        /// <summary>Where each place led through a link in its distribution leads, as that distribution tells it.</summary>
        public Dictionary<string, WslPlaceTold> Led { get; } = new(StringComparer.Ordinal);

        /// <summary>A distribution that tells nothing of itself tells nothing of a place; any other place leads to itself.</summary>
        public Task<WslPlaceTold> PlaceAsync(string distribution, string place, CancellationToken cancellationToken)
            => Task.FromResult(
                told.Where(one => string.Equals(one.Distribution, distribution, StringComparison.OrdinalIgnoreCase)).Select(one => one.Told).FirstOrDefault()
                    is { StateDirectory: not null }
                    ? Led.GetValueOrDefault(place) ?? new WslPlaceTold(place, null, null)
                    : new WslPlaceTold(null, null, told.FirstOrDefault().Told?.Why ?? $"the WSL distribution '{distribution}' was never meant to be asked"));
    }

    /// <summary>The Windows machine a WSL distribution runs on, as a test says it tells of itself, counting each ask.</summary>
    /// <param name="told">What it tells: where it tells of itself at all, its letters too, each a disk of its own unless it says otherwise.</param>
    internal sealed class WindowsHostSaying(WindowsHostTold told) : IWindowsHost
    {
        private readonly WindowsHostTold _told
            = told is { Letters: null, LettersWhy: null } and not { MachineId: null, StateDirectory: null } ? told with { Letters = WindowsDouble.Disks() } : told;

        /// <summary>How many times it was asked.</summary>
        public int Asked { get; private set; }

        public Task<WindowsHostTold> TellAsync(CancellationToken cancellationToken)
        {
            Asked++;

            return Task.FromResult(_told);
        }

        public Task<WindowsStartTold> StartAsync(CancellationToken cancellationToken)
            => throw new InvalidOperationException("No row of this double leaves a record of zeros, so Windows is never asked when it started.");
    }
}
