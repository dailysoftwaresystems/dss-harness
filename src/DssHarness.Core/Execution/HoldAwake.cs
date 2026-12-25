using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Execution;

/// <summary>The hold that keeps this machine awake between commands, as the machine held keeps it.</summary>
/// <param name="Generation">Which hold this is: a newer one, or its end, changes it, and the hold's process stops.</param>
/// <param name="Until">When it ends by itself.</param>
/// <param name="KeepAwake">The machine's <c>keepAwake</c> command, as the machine that asked for the hold declares it.</param>
/// <param name="Environment">What the machine declares under <c>env</c>, which the command starts under.</param>
/// <param name="ProgramDirectories">Where the survey found the machine's programs, which the command is looked for in.</param>
public sealed record HoldAwakeState(
    string Generation,
    DateTimeOffset Until,
    List<string> KeepAwake,
    EnvironmentVariables Environment,
    List<string> ProgramDirectories);

/// <summary>
/// Where the hold that keeps this machine awake between commands is kept - one per user of the machine,
/// whichever repositories and worktrees reach it - and how it is ended.
/// </summary>
/// <remarks>
/// The hold's process watches its state, and stops when a newer hold replaces it or the state is gone: no
/// process is ever stopped by an id recorded somewhere, which a process started since could have been given.
/// Kept among this user's own application data, never in a directory other users can write.
/// </remarks>
/// <param name="fileSystem">Reads and writes the state.</param>
/// <param name="path">
/// Names the file the state is kept in, asked the first time the state is: a process that can name no directory of
/// its user's own keeps no hold, which it says as it would a directory it may not write, and nothing else it does
/// waits on that.
/// </param>
public sealed class HoldAwakeStore(IFileSystem fileSystem, Func<string> path)
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDepth.Serializer(new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly Lazy<string> _location = new(path);

    /// <summary>A store keeping its state in <paramref name="path"/>.</summary>
    /// <param name="fileSystem">Reads and writes the state.</param>
    /// <param name="path">The file the state is kept in.</param>
    public HoldAwakeStore(IFileSystem fileSystem, string path)
        : this(fileSystem, () => path)
    {
    }

    /// <summary>Names where a hold is kept for the user running this process.</summary>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string DefaultPath() => UserState.File(FileName);

    /// <summary>The name of the file a hold is kept in, on every machine and in every version.</summary>
    internal const string FileName = "hold-awake.json";

    /// <summary>The hold <paramref name="text"/> says, as another machine's file holds it; <see langword="null"/> where it holds none this build reads.</summary>
    /// <param name="text">The file's text.</param>
    internal static HoldAwakeState? Parse(string text)
    {
        try
        {
            return string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<HoldAwakeState>(text, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The file the state is kept in.</summary>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public string Location => _location.Value;

    /// <summary>Makes <paramref name="state"/> the hold that stands, ending any before it.</summary>
    /// <param name="state">The hold.</param>
    /// <exception cref="IOException">The state could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The state's directory may not be written.</exception>
    public void Write(HoldAwakeState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        JsonStateFile.Write(_fileSystem, Location, state, CancellationToken.None, JsonOptions);
    }

    /// <summary>The hold that stands, or <see langword="null"/> where none does, or its state cannot be read.</summary>
    public HoldAwakeState? Read()
    {
        try
        {
            return _fileSystem.IsFileOrUnlooked(Location)
                ? JsonStateFile.Read<HoldAwakeState>(_fileSystem, Location, JsonOptions)
                : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ends the hold that stands, if one does: its process sees its state gone and stops. Removing a file
    /// needs no room, so this is done even on a full disk; one that cannot be removed leaves the hold to end
    /// by itself.
    /// </summary>
    /// <returns>
    /// Why the hold could not be ended, or <see langword="null"/> where none stands now. A command whose own keepAwake
    /// starts asks nothing of it - the hold left ends when its time does, and that command holds the machine itself -
    /// and an update, which waits for the hold's process to go, is not begun.
    /// </returns>
    public string? End()
    {
        try
        {
            _fileSystem.DeleteFile(Location);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ex.Message.TrimEnd('.');
        }
    }
}

/// <summary>
/// Holds this machine awake between commands, for the hold it was started for: what the hidden <c>host-hold</c>
/// runs, detached from the connection that asked for it.
/// </summary>
/// <param name="store">Where the hold is kept.</param>
/// <param name="keepAwake">Starts the machine's own <c>keepAwake</c>, filled in with this process.</param>
/// <param name="clock">What measures the hold.</param>
/// <param name="pollInterval">How often the hold's state is read again; production uses <see cref="PollInterval"/>.</param>
public sealed class HoldAwakeService(HoldAwakeStore store, KeepAwake keepAwake, TimeProvider clock, TimeSpan pollInterval) : DssHarness.Core.Application.IUseCase
{
    /// <summary>The hidden command that runs a hold, which a host is never asked to run through a request.</summary>
    public const string CommandName = "host-hold";

    /// <summary>
    /// How often a hold reads its state again: how long, at most, the machine stays held once a command's own
    /// keepAwake has taken over, or a newer hold has replaced this one.
    /// </summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The hold the process of <paramref name="commandLine"/> was started for, or <see langword="null"/> where it is the
    /// process of no hold: read from the end of its line, where <see cref="CommandName"/> stands before the hold's
    /// generation, whatever the path of its program holds.
    /// </summary>
    /// <param name="commandLine">A DssHarness's command line, where the system gives one.</param>
    public static string? GenerationOf(string? commandLine)
        => commandLine?.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries) is [_, .., CommandName, var generation]
            ? generation
            : null;

    private readonly HoldAwakeStore _store = store;
    private readonly KeepAwake _keepAwake = keepAwake;
    private readonly TimeProvider _clock = clock;
    private readonly TimeSpan _pollInterval = pollInterval;

    /// <summary>
    /// Holds the machine awake with its <c>keepAwake</c> while the hold <paramref name="generation"/> stands:
    /// until its time is up, a newer hold replaces it, or a command's own keepAwake ends it.
    /// </summary>
    /// <param name="generation">The hold this process was started for.</param>
    /// <param name="cancellationToken">Stops the hold.</param>
    public async Task RunAsync(string generation, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(generation);

        if (_store.Read() is not { KeepAwake.Count: > 0 } state || state.Generation != generation)
        {
            return;
        }

        var host = new LocalHostConfig
        {
            KeepAwake = [.. state.KeepAwake],
            Env = new EnvironmentVariables(state.Environment),
        };

        // Filled in with this process, which ends with the hold: a command such as caffeinate -w stops with it,
        // however it ends. Started without ending the hold that stands, which is this one.
        await using (_keepAwake.Hold(CommandName, "between commands", host, state.ProgramDirectories, cancellationToken, endsHold: false))
        {
            while (_clock.GetUtcNow() < state.Until && _store.Read()?.Generation == generation)
            {
                var left = state.Until - _clock.GetUtcNow();

                try
                {
                    await Task.Delay(Waits.Shorter(_pollInterval, left), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }
}
