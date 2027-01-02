using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Execution;

/// <summary>
/// The operating system's isolation every phase a leg's work starts runs inside, for as long as that work runs: entered by
/// the run of a leg of a run's machine step on this machine (<see cref="Runs.LegRunRequest.Isolation"/>), read by
/// <see cref="PhaseRunner"/> for each phase that names none of its own and is not left running. The work of one leg holds
/// its own: legs run at once, each in a flow of its own, and what one enters never reaches another's. What the tool itself
/// reads for that work it reads as the work would, with nothing in a place the isolation hides
/// (<see cref="Agents.Isolation.IsolatedFiles"/>).
/// </summary>
/// <remarks>
/// Held for the work alone - the configure, build and test commands, a runner's steps, a sweep's arms, and each program
/// asked what they are to do (<see cref="RunAsync"/>) - and never for a set-up's commands, which the configuration gives and
/// which bring up what outlives the leg, nor for the tool's own git and transports, which start no phase.
/// </remarks>
public static class PhaseIsolation
{
    private static readonly AsyncLocal<HeldIsolation?> Ambient = new();

    private static readonly AsyncLocal<IReadOnlyList<string>?> Kept = new();

    /// <summary>The names of this process's environment the phases started here run without, in an isolation or in none; empty where none are kept from them.</summary>
    public static IReadOnlyList<string> Withheld => Kept.Value ?? [];

    /// <summary>Keeps <paramref name="names"/> from every phase started in this flow until the answer is disposed.</summary>
    /// <param name="names">The names, which a phase may still be given by its own request.</param>
    /// <returns>What puts back those kept before.</returns>
    public static IDisposable Withholding(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        var before = Kept.Value;
        Kept.Value = names;

        return new Given(before);
    }

    /// <summary>The isolation the phases started here run inside; null where none is held.</summary>
    public static ProcessIsolation? Current => Ambient.Value?.Isolation;

    /// <summary>The same, as it was entered; null where none is held.</summary>
    internal static HeldIsolation? Held => Ambient.Value;

    /// <summary>
    /// Holds <paramref name="isolation"/> for every phase started in this flow until the answer is disposed. Not held where
    /// a place of the isolation's own stands by a drive letter whose device this tool cannot tell: refused by name, before
    /// any work is held over it (<see cref="IsolationNotHeldException"/>).
    /// </summary>
    /// <param name="isolation">The isolation.</param>
    /// <param name="windows">What Windows says of where a place is: the one owner of what a drive letter's device is linked to, held with the isolation for every path read while it is.</param>
    /// <returns>What puts back the isolation held before.</returns>
    /// <exception cref="IsolationNotHeldException">A place of the isolation's own is on a device that is neither a disk of this machine's nor a share's.</exception>
    public static IDisposable Enter(ProcessIsolation isolation, IWindowsPlaces windows)
    {
        ArgumentNullException.ThrowIfNull(isolation);

        // A place of the isolation's own behind a drive letter whose device this tool cannot tell would be hidden as another
        // machine's the whole while, and every path of the tool's own there would name nothing: refused here, by name.
        if (SpeltPath.UntoldDrive(Own(isolation.Profile), windows) is { } untold)
        {
            throw new IsolationNotHeldException(untold.Path, untold.Drive.Letter, untold.Drive.Device);
        }

        return Set(new HeldIsolation(isolation, windows));
    }

    /// <summary>
    /// The places the isolation calls its own: those whose writes it decides, those the child reads as they stand wherever the
    /// mechanism gives it a place of its own in their stead, and its own temporary directory where it has one.
    /// </summary>
    private static IEnumerable<string?> Own(IsolationProfile profile)
        => [.. profile.Writes.Select(write => (string?)write.Path), .. profile.Reads.Select(read => (string?)read), profile.Temp];

    /// <summary>
    /// Holds <paramref name="held"/> as <see cref="Enter(ProcessIsolation, IWindowsPlaces)"/> holds one, or none where it is null: for what
    /// is asked for a leg's work in another flow than the one that holds it, as of a watch that began there.
    /// </summary>
    /// <param name="held">What was held there.</param>
    /// <returns>What puts back the isolation held before.</returns>
    internal static IDisposable Enter(HeldIsolation? held) => Set(held);

    /// <summary>
    /// Holds the isolation held here, with <paramref name="directory"/> written too, for what is started in this flow until the answer is disposed; nothing
    /// where none is held. What was started under it before, and what is started after, never writes there.
    /// </summary>
    /// <param name="directory">The directory, absolute, as the file system names it: every link along it followed. It stands before anything is started.</param>
    /// <param name="led">Asked for each command line: why nothing is started with it to write now, a link having come to stand there or on the way; null where none has.</param>
    /// <returns>What puts back the isolation held before.</returns>
    public static IDisposable Writing(string directory, Func<string?> led)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(led);

        if (Held is not { } held)
        {
            return Set(null);
        }

        var profile = held.Isolation.Profile;

        return Set(new HeldIsolation(
            held.Isolation with { Profile = profile with { Writes = [.. profile.Writes, new IsolatedWrite(directory, Directory: true, Writable: true)], LedAway = () => profile.LedAway?.Invoke() ?? led() } },
            held.Windows));
    }

    /// <summary>
    /// Holds none until the answer is disposed: for what the tool reads by itself of a hidden place, and hands on masked -
    /// the runner's secrets - never for a path that anything else names.
    /// </summary>
    /// <returns>What puts back the isolation held before.</returns>
    public static IDisposable Leave() => Set(null);

    /// <summary>
    /// Runs <paramref name="request"/>, a program asked about the work rather than a phase of it - a compiler its version,
    /// ninja its records, ctest its tests - inside the isolation that is held: the work's own files name that program, or say
    /// what it runs.
    /// </summary>
    /// <param name="runner">Runs it.</param>
    /// <param name="request">The program, where it names no isolation of its own.</param>
    /// <param name="cancellationToken">Ends it.</param>
    internal static Task<ProcessResult> RunAsync(IProcessRunner runner, ProcessRequest request, CancellationToken cancellationToken)
        => runner.RunAsync(request with { Isolation = request.Isolation ?? Current, Withheld = Withheld }, cancellationToken);

    private static Left Set(HeldIsolation? isolation)
    {
        var before = Ambient.Value;
        Ambient.Value = isolation;

        return new Left(before);
    }

    private sealed class Given(IReadOnlyList<string>? before) : IDisposable
    {
        public void Dispose() => Kept.Value = before;
    }

    private sealed class Left(HeldIsolation? before) : IDisposable
    {
        public void Dispose() => Ambient.Value = before;
    }
}

/// <summary>
/// An isolation that is held (<see cref="PhaseIsolation"/>): what the tool works out of its work's files is worked out anew
/// each time it is asked, as what it lets that work write can change at any moment (<see cref="Agents.Isolation.HiddenPlaces.Of"/>).
/// </summary>
/// <param name="isolation">The isolation.</param>
/// <param name="windows">
/// What Windows says of where a place is: the one reference every path read while it is held is judged by - each path's way
/// (<see cref="SpeltPath"/>) and its hidden places (<see cref="Agents.Isolation.IsolatedFiles"/>) alike.
/// </param>
internal sealed class HeldIsolation(ProcessIsolation isolation, IWindowsPlaces windows)
{
    /// <summary>The isolation.</summary>
    public ProcessIsolation Isolation { get; } = isolation;

    /// <summary>What Windows says of where a place is, which every path read while the isolation is held is judged by.</summary>
    public IWindowsPlaces Windows { get; } = windows;
}
