using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <summary>Builds the transport that reaches one host's copy of the repository.</summary>
public interface ISyncTransportFactory
{
    /// <summary>The transport for <paramref name="host"/>.</summary>
    /// <param name="host">The host whose copy is to be written.</param>
    /// <exception cref="HarnessException">
    /// The host was measured as unusable, so nothing can be written there. Raised rather than
    /// returning a transport that would fail on its first call, so the reason names the host.
    /// </exception>
    ISyncTransport For(HostReport host);
}

/// <summary>
/// The transports of one command, each made once by <paramref name="transports"/> and shared by everything the command asks of
/// that host, so all of it goes over one connection; every one ends as this is disposed.
/// </summary>
/// <param name="transports">Makes each.</param>
internal sealed class CommandTransports(ISyncTransportFactory transports) : ISyncTransportFactory, IAsyncDisposable
{
    private readonly Dictionary<HostId, ISyncTransport> _made = [];

    /// <inheritdoc/>
    public ISyncTransport For(HostReport host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (!_made.TryGetValue(host.Host, out var made))
        {
            _made.Add(host.Host, made = transports.For(host));
        }

        return made;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync() => await Task.WhenAll(_made.Values.Select(made => made.DisposeAsync().AsTask())).ConfigureAwait(false);
}

/// <inheritdoc cref="ISyncTransportFactory"/>
public sealed class SyncTransportFactory(
    IFileSystem fileSystem,
    IManifestBuilder manifestBuilder,
    IGitClient gitClient,
    IHostCommandRunner hostCommandRunner,
    Platform.IHostPlatform platform,
    Platform.IWindowsPlaces windows,
    IHarnessOutput output,
    ICopyClaims claims,
    Execution.RunLock runLock,
    SshWakeWindow? wakeWindow = null) : ISyncTransportFactory
{
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IManifestBuilder _manifestBuilder = manifestBuilder;
    private readonly IGitClient _gitClient = gitClient;
    private readonly IHostCommandRunner _hostCommandRunner = hostCommandRunner;
    private readonly Platform.IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;

    /// <inheritdoc/>
    public ISyncTransport For(HostReport host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.Host.Kind == HostKind.Local)
        {
            return new LocalSyncTransport(_fileSystem, _manifestBuilder, _gitClient, _platform, windows, claims, runLock);
        }

        var session = host.Session ?? throw new HarnessException(
            HarnessExit.HostUnavailable,
            $"{host.Host} was not reached, so nothing can be written there: {host.Reason ?? "no reason was recorded"}.");

        return new RemoteSyncTransport(
            host.Host,
            session,
            _hostCommandRunner,
            _output,
            host.KeepAwake,
            host.KeepAwakeEnvironment,
            host.ProgramDirectories.All,
            wakeWindow: wakeWindow);
    }
}
