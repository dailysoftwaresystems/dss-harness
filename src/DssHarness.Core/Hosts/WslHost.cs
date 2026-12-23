using System.Collections.Concurrent;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>
/// What a WSL distribution of this Windows machine tells of itself, asked from Windows: where this tool keeps this user's
/// own records there, and what tells that system from every other - the mirror of <see cref="IWindowsHost"/>, which a
/// distribution asks of its Windows machine.
/// </summary>
public interface IWslHost
{
    /// <summary>
    /// What <paramref name="distribution"/> tells, asked once for this process: a later ask of it answers what the first that
    /// was answered told.
    /// </summary>
    /// <param name="distribution">The distribution, by its name.</param>
    /// <param name="cancellationToken">Stops the ask.</param>
    Task<WslHostTold> TellAsync(string distribution, CancellationToken cancellationToken);

    /// <summary>
    /// Where <paramref name="place"/>, a whole path of <paramref name="distribution"/>, leads there, every link on its way
    /// followed by the distribution itself - its links are its own, which a program of Windows cannot be relied on to
    /// follow through the share - asked each time, as a link may be led elsewhere between two asks.
    /// </summary>
    /// <param name="distribution">The distribution, by its name.</param>
    /// <param name="place">The place, whole, as the distribution names it: it need not be there yet.</param>
    /// <param name="cancellationToken">Stops the ask.</param>
    Task<WslPlaceTold> PlaceAsync(string distribution, string place, CancellationToken cancellationToken);
}

/// <summary>Where a place of a WSL distribution leads there, or why that could not be told.</summary>
/// <param name="Place">Where it leads, as the distribution names it; <see langword="null"/> where it could not be told.</param>
/// <param name="OnWindows">
/// That place on the Windows machine, as that machine spells it, where the distribution reaches it through its mount of that
/// machine's drive (<see cref="WindowsMountTable.PlaceOf"/>); <see langword="null"/> where it lies on the distribution's own files.
/// </param>
/// <param name="Why">Why it could not be told; <see langword="null"/> where it was.</param>
public sealed record WslPlaceTold(string? Place, string? OnWindows, string? Why);

/// <summary>What a WSL distribution told of itself, or why it told nothing.</summary>
/// <param name="MachineId">
/// What tells that system from every other: its <c>machine-id</c>, the very identifier the harness running there reads for
/// it (<see cref="IHostPlatform.MachineId"/>); <see langword="null"/> where it could not be asked or keeps none.
/// </param>
/// <param name="StateDirectory">
/// This user's own directory for this tool there, as that system names it (<see cref="UserState.OnLinux"/>);
/// <see langword="null"/> where it could not be asked or names none.
/// </param>
/// <param name="Why">Why one of the two is not told, where one is not; <see langword="null"/> where both are.</param>
public sealed record WslHostTold(string? MachineId, string? StateDirectory, string? Why);

/// <summary>
/// Asks a WSL distribution of this Windows machine through <c>wsl.exe</c> - the one way a program of Windows reaches what the
/// distribution keeps for its user - by programs of the distribution started for its default user, each with its arguments
/// as a list and no shell (<see cref="IHostCommandRunner"/>, the one owner of how <c>wsl.exe</c> is invoked): <c>env</c>,
/// whose lines name what a program there is given - read by the rule the harness keeps there
/// (<see cref="UserState.OnLinux"/>), with no shell's start-up file read, as a program WSL starts is given them - and
/// <c>cat</c> of each file a Linux system keeps its <c>machine-id</c> in, in the order the harness reads them there
/// (<see cref="HostPlatform.LinuxMachineIdFiles"/>): the first that is there, holding one; one that is there and cannot be read tells none, as
/// the harness there then names its system by its name, which a record of holds is never named by. Where a place there leads
/// is told by <c>readlink -f</c>, which every Linux system's own tools answer - what is not there yet shown not to be by
/// <c>test</c> - and whether that is on the Windows machine by
/// the distribution's table of mounts (<see cref="WindowsDriveMounts.MountsFile"/>), read once for the process.
/// </summary>
/// <param name="hostCommands">Starts the programs in the distribution.</param>
public sealed class WslHost(IHostCommandRunner hostCommands) : IWslHost
{
    private readonly IHostCommandRunner _hostCommands = hostCommands ?? throw new ArgumentNullException(nameof(hostCommands));

    private readonly ConcurrentDictionary<string, WslHostTold> _told = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each distribution has mounted of the Windows machine, read once for this process.</summary>
    private readonly ConcurrentDictionary<string, WindowsMountTable> _mounts = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<WslHostTold> TellAsync(string distribution, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(distribution);

        if (_told.TryGetValue(distribution, out var told))
        {
            return told;
        }

        var connection = new HostConnection { Host = HostId.Wsl(distribution), Distribution = distribution };

        try
        {
            var environment = await RunAsync(connection, "env", [], cancellationToken).ConfigureAwait(false);

            if (environment.ExitCode != 0 || environment.TimedOut)
            {
                return _told.GetOrAdd(distribution, Untold(distribution, HostProbes.Failure("told nothing of its user's environment", environment, connection)));
            }

            var (directory, why) = Read(environment.StandardOutput);
            var (machine, unread) = await MachineIdAsync(connection, cancellationToken).ConfigureAwait(false);

            return _told.GetOrAdd(
                distribution,
                new WslHostTold(
                    machine,
                    directory,
                    machine is null ? Asked(distribution, unread!)
                        : why is null ? null
                        : Asked(distribution, $"says {why}")));
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.HostUnavailable)
        {
            return _told.GetOrAdd(distribution, new WslHostTold(null, null, ReportText.Sentence(ex.Message).TrimEnd('.')));
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>readlink -f</c> answers a place whose last name alone is not there yet, and fails for one more of whose names are
    /// not: the nearest place before it that it does answer is asked for, one name shorter each time, and the names after
    /// that follow as they are spelt - but only where the first of them is shown not to be there (<see cref="UnshownAsync"/>),
    /// so nothing after it is a link. It fails as well for a link that leads round or into nothing, for a directory this user
    /// may not pass, and where <c>wsl.exe</c> itself failed: where the place leads is then told by nothing, and said so.
    /// </remarks>
    public async Task<WslPlaceTold> PlaceAsync(string distribution, string place, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(distribution);
        ArgumentNullException.ThrowIfNull(place);

        if (!place.StartsWith('/'))
        {
            throw new ArgumentException($"'{place}' is no whole path of a WSL distribution.", nameof(place));
        }

        var connection = new HostConnection { Host = HostId.Wsl(distribution), Distribution = distribution };

        try
        {
            string led;

            for (var end = place.Length; ; end = place.LastIndexOf('/', end - 1))
            {
                // The names before the last separator of a place in the root itself are none: the root is what is asked then.
                var read = await RunAsync(connection, "readlink", ["-f", "--", end == 0 ? "/" : place[..end]], cancellationToken).ConfigureAwait(false);

                if (read is { ExitCode: 0, TimedOut: false } && read.StandardOutput.StartsWith('/'))
                {
                    // The one line's end readlink writes after the place, never one of the place's own.
                    var answered = read.StandardOutput.EndsWith('\n') ? read.StandardOutput[..^1] : read.StandardOutput;

                    if (await UnshownAsync(connection, answered, place[end..].Trim('/'), cancellationToken).ConfigureAwait(false) is { } unshown)
                    {
                        return UntoldPlace(distribution, $"told nothing of where '{place}' leads: {unshown}");
                    }

                    led = answered.TrimEnd('/') + place[end..] is { Length: > 0 } whole ? whole : "/";
                    break;
                }

                if (end == 0 || place == "/" || read.TimedOut)
                {
                    return UntoldPlace(distribution, HostProbes.Failure($"told nothing of where '{place}' leads", read, connection));
                }
            }

            if (!_mounts.TryGetValue(distribution, out var mounts))
            {
                var listed = await RunAsync(connection, "cat", ["--", WindowsDriveMounts.MountsFile], cancellationToken).ConfigureAwait(false);

                if (listed.ExitCode != 0 || listed.TimedOut)
                {
                    return UntoldPlace(distribution, HostProbes.Failure($"told nothing of what is mounted there, so not whether '{led}' is on Windows' own files", listed, connection));
                }

                mounts = _mounts.GetOrAdd(distribution, WindowsMountTable.Read(listed.StandardOutput));
            }

            var lies = mounts.OnWindows(led);

            return lies?.Why is { } untold
                ? UntoldPlace(distribution, $"told nothing of whether '{led}' is on Windows' own files: {untold}")
                : new WslPlaceTold(led, lies?.Place, null);
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.HostUnavailable)
        {
            return new WslPlaceTold(null, null, ReportText.Sentence(ex.Message).TrimEnd('.'));
        }
    }

    /// <summary>
    /// Why the names <paramref name="rest"/> after <paramref name="answered"/> - the place <c>readlink -f</c> answered, which
    /// it did not answer with a name of them more - are not shown to be of nothing that is there; or <see langword="null"/>
    /// where they are, or there are none: <paramref name="answered"/> is not there itself, or is a directory this user may
    /// pass in which the first of them is neither a link nor there. Each is asked so that only an answer of <c>test</c>'s own
    /// shows it - a success - and a <c>wsl.exe</c> that failed shows nothing.
    /// </summary>
    /// <param name="connection">Reaches the distribution.</param>
    /// <param name="answered">The place answered, every link on its way followed.</param>
    /// <param name="rest">The names after it, a slash between each, none at either end.</param>
    /// <param name="cancellationToken">Stops the ask.</param>
    private async Task<string?> UnshownAsync(HostConnection connection, string answered, string rest, CancellationToken cancellationToken)
    {
        if (rest.Length == 0)
        {
            return null;
        }

        async Task<bool> HoldsAsync(params string[] condition)
            => await RunAsync(connection, "test", condition, cancellationToken).ConfigureAwait(false) is { ExitCode: 0, TimedOut: false };

        if (!await HoldsAsync("-x", answered).ConfigureAwait(false))
        {
            return await HoldsAsync("!", "-e", answered).ConfigureAwait(false) ? null : $"'{answered}', on its way, is not shown to be a directory that can be passed";
        }

        var next = $"{answered.TrimEnd('/')}/{rest.Split('/')[0]}";

        return await HoldsAsync("!", "-L", next).ConfigureAwait(false) && await HoldsAsync("!", "-e", next).ConfigureAwait(false)
            ? null
            : $"'{next}', on its way, could not be followed, and is not shown to be missing";
    }

    /// <summary>
    /// This user's own directory for this tool in the distribution, from <paramref name="output"/>, what <c>env</c> printed
    /// there - each line a variable's name, <c>=</c> and its value - read by the rule the harness keeps there
    /// (<see cref="UserState.OnLinux"/>); or why none is named.
    /// </summary>
    /// <param name="output">What <c>env</c> printed.</param>
    internal static (string? Directory, string? Why) Read(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in LineSplitter.LinesOf(output))
        {
            var separator = line.IndexOf('=', StringComparison.Ordinal);

            if (separator > 0)
            {
                values.TryAdd(line[..separator], line[(separator + 1)..]);
            }
        }

        return UserState.OnLinux(values.GetValueOrDefault(UserState.Variable), values.GetValueOrDefault("XDG_DATA_HOME"), values.GetValueOrDefault("HOME"));
    }

    /// <summary>
    /// The distribution's <c>machine-id</c>, as the harness there reads it: each of <see cref="HostPlatform.LinuxMachineIdFiles"/> in order, the
    /// first there that holds one; or why it tells none - neither holds one, or one there cannot be read.
    /// </summary>
    private async Task<(string? Id, string? Why)> MachineIdAsync(HostConnection connection, CancellationToken cancellationToken)
    {
        foreach (var file in HostPlatform.LinuxMachineIdFiles)
        {
            var read = await RunAsync(connection, "cat", ["--", file], cancellationToken).ConfigureAwait(false);

            if (read.ExitCode == 0 && !read.TimedOut)
            {
                if (read.StandardOutput.Trim() is { Length: > 0 } id)
                {
                    return (id, null);
                }

                continue;
            }

            // Not there is the next file's turn; there and unread tells none, as the harness there then names its system by its name.
            var there = await RunAsync(connection, "test", ["-e", file], cancellationToken).ConfigureAwait(false);

            if (there.ExitCode != 1 || there.TimedOut)
            {
                return (null, HostProbes.Failure($"could not read its machine-id from '{file}'", read, connection));
            }
        }

        return (null, $"keeps no machine-id: {HostPlatform.NoLinuxMachineId}");
    }

    /// <summary>Runs <paramref name="program"/> with <paramref name="arguments"/> in the distribution <paramref name="connection"/> reaches, given no input.</summary>
    private Task<ProcessResult> RunAsync(HostConnection connection, string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        => _hostCommands.RunAsync(connection, new HostCommand { Program = program, Arguments = arguments, StandardInput = string.Empty }, cancellationToken);

    private static WslHostTold Untold(string distribution, string why) => new(null, null, Asked(distribution, why));

    private static WslPlaceTold UntoldPlace(string distribution, string why) => new(null, null, Asked(distribution, why));

    /// <summary>What a distribution did not tell, as every such reason names who was asked, and how.</summary>
    private static string Asked(string distribution, string why) => $"the WSL distribution '{distribution}', asked through wsl.exe, {why}";
}
