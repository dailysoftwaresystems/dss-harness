using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The one judgment of the places an agent's value names: each path an action's <see cref="InputKind.Path"/> input is
/// given - by an agent's <c>run_runner</c> call, or by a workflow's <c>run</c> step from what an agent produced - held to
/// the ground's roots (<see cref="ConfinedPaths"/>), then asked of the policy's place tables (<see cref="AgentPolicy"/>) as
/// an agent's own read or write of it is, as the input's <c>access</c> says: the places no agent reaches - every
/// credential slot, every Claude Code directory, every place the user keeps credentials in - git's own files, the tool's
/// own state and policy, the protected paths and every restriction that applies. A value inside the tree is not enough:
/// no agent's value names a place an agent's own file tool may not reach, whoever hands it on.
/// </summary>
public static class AgentValuePlaces
{
    /// <summary>
    /// Why an agent may not reach <paramref name="path"/> as <paramref name="access"/> says, by <paramref name="places"/>' roots
    /// and policy (<see cref="DecidedPlaces.Reached"/>); null where it may.
    /// </summary>
    /// <param name="places">The agent's roots and policy, on one ground.</param>
    /// <param name="path">The path as the value gives it, relative to the tree the agent works in.</param>
    /// <param name="access">Whether the value names a place read or written.</param>
    public static string? Refusal(DecidedPlaces places, string path, PathAccess access)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(path);

        return places.Reached(path, access).Denied?.Reason;
    }

    /// <summary>
    /// The judgment on the ground <paramref name="ground"/> builds, built once, as the first path is asked of it: what a
    /// caller that holds no agent's runtime - a workflow's <c>run</c> step - hands a run as its values' places
    /// (<see cref="InputsGiven.Step"/>), so a run whose values name no path reads nothing of the machine for it; and what a
    /// reader of a file a value names opens it by (<see cref="AgentValueReach.OpenRead"/>).
    /// </summary>
    /// <param name="fileSystem">Resolves the links, and says how each root compares names.</param>
    /// <param name="platform">The platform, whose spellings are refused.</param>
    /// <param name="ground">Builds the ground the values are decided on (<see cref="AgentStepGround.OfAgentValues"/>).</param>
    public static AgentValueReach Of(IFileSystem fileSystem, IHostPlatform platform, Func<AgentPolicyGround> ground)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(ground);

        return new AgentValueReach(fileSystem, new Lazy<DecidedPlaces>(() => DecidedPlaces.On(fileSystem, platform, ground())));
    }

    /// <summary>
    /// The judgment of the places a value an agent produced names in <paramref name="tree"/> (<see cref="Of"/>), on the ground of
    /// such values (<see cref="AgentStepGround.OfAgentValues"/>) under <paramref name="context"/>'s configuration and this
    /// machine's places no agent reaches, read as <paramref name="isolation"/> reads them - built once, where a path is first
    /// asked: what a workflow's <c>run</c> step's values and a closing record's paths are held to alike.
    /// </summary>
    /// <param name="fileSystem">Resolves the links, and says how each root compares names.</param>
    /// <param name="platform">The platform, whose spellings are refused.</param>
    /// <param name="isolation">Reads this machine's places no agent reaches.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="tree">The tree the values name places of.</param>
    /// <param name="cancellationToken">Stops the ask of the Windows machine a WSL distribution runs on, made where a path is first asked.</param>
    public static AgentValueReach In(IFileSystem fileSystem, IHostPlatform platform, IAgentIsolation isolation, HarnessContext context, string tree, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(isolation);
        ArgumentNullException.ThrowIfNull(context);

        return Of(
            fileSystem,
            platform,
            () => AgentStepGround.OfAgentValues(context.Config, tree, context.Layout.MainCheckoutRoot, isolation.GroundReader.OfAsync(context.Config, context.Layout.MainCheckoutRoot, cancellationToken).GetAwaiter().GetResult()));
    }
}

/// <summary>
/// The judgment of the places the values of one tree name (<see cref="AgentValuePlaces"/>), its ground built once, where it is
/// first asked: why a path a value names may not be reached, whether such a file stands (<see cref="Standing"/>) - decided and
/// looked at here, in one act, so no reader is ever handed a place to look at later - and the one way a reader of such a file opens it - as an agent's
/// own file tools open one, the place the open file stands at decided again by the same tables
/// (<see cref="AgentFiles.OpenedOrRefused(IFileSystem, string, Func{string, AgentPolicyAnswer.Denied?})"/>), so a link put on its way
/// after the path was judged reaches nothing they refuse, never a path read again after an earlier judgment of it.
/// </summary>
public sealed class AgentValueReach
{
    private readonly IFileSystem _fileSystem;

    private readonly Lazy<DecidedPlaces> _decider;

    /// <summary>The judgment over <paramref name="decider"/>'s tables, its files opened by <paramref name="fileSystem"/>.</summary>
    /// <param name="fileSystem">Opens a file and names where it stands.</param>
    /// <param name="decider">Builds the tables, once.</param>
    internal AgentValueReach(IFileSystem fileSystem, Lazy<DecidedPlaces> decider)
    {
        _fileSystem = fileSystem;
        _decider = decider;
    }

    /// <summary>Why an agent may not reach <paramref name="path"/> as <paramref name="access"/> says (<see cref="AgentValuePlaces.Refusal"/>); null where it may.</summary>
    /// <param name="path">The path as the value gives it, relative to the tree the agent works in.</param>
    /// <param name="access">Whether the value names a place read or written.</param>
    public string? Refusal(string path, PathAccess access) => AgentValuePlaces.Refusal(_decider.Value, path, access);

    /// <summary>
    /// Whether <paramref name="file"/> stands now, a place a value names that was judged readable (<see cref="Refusal"/>): its
    /// place decided again, as an agent's read of it is (<see cref="Decided"/>), then looked at where that led, through the
    /// directories held from its root with no link followed on the way (<see cref="UnfollowedFiles.StandingOf"/>). A link
    /// that leads to a file is that file; one that leads to a directory or to nothing holds none, as a directory at the place
    /// does. A link met on the way was put there since the place was decided: nothing is told of what it leads to, and the look
    /// is refused, with why the place, decided once more, is, or naming the link where it is not. So a link put on its way at any
    /// moment tells nothing of a place the tables refuse, whether a file stands there or none does.
    /// </summary>
    /// <param name="file">The file, absolute.</param>
    /// <exception cref="IOException">It could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look at it.</exception>
    public AgentValueStanding Standing(string file)
    {
        var place = Decided(file);

        if (place.Denied is { } denied)
        {
            return AgentValueStanding.Refused(denied);
        }

        try
        {
            // The root itself is a directory, and no file.
            return HeldDirectory.Names(place.Root!, place.Real!).Count > 0
                && UnfollowedFiles.StandingOf(_fileSystem, place.Root!, place.Real!, file) is { Directory: false } standing
                    ? AgentValueStanding.There(standing.Length)
                    : AgentValueStanding.None;
        }
        catch (LinkOnTheWayException ex)
        {
            return AgentValueStanding.Refused(Decided(file).Denied
                ?? ConfinedPath.Refused(ConfinedPaths.LinksRule, $"'{file}' was not looked at: the link '{ex.Link}' was put on its way after it was decided").Denied!);
        }
    }

    /// <summary>
    /// The place a read of <paramref name="file"/> reaches, decided now (<see cref="DecidedPlaces.Read"/>), the policy asked of
    /// where its links led as well: the place then looked at, whatever a link on the way of the path leads to by the time the
    /// policy follows it.
    /// </summary>
    private ConfinedPath Decided(string file)
    {
        var place = _decider.Value.Read(file);

        return place.Real is { } real && !string.Equals(real, place.Full, StringComparison.Ordinal) ? place.Allowed(_ => _decider.Value.Policy.Read(real)) : place;
    }

    /// <summary>
    /// The file at <paramref name="file"/>, a place a value names that was judged readable (<see cref="Refusal"/>), opened to
    /// read as itself, once the place the open file stands at is decided again as an agent's read of it is: one that stands at
    /// a place the tables refuse raises the refusal (<see cref="AgentReadRefusedException"/>), nothing read, nothing left open.
    /// An open that failed is said by the file looked at again (<see cref="Standing"/>), whatever the open met: refused where that
    /// look is, for what it met was then a link's; no file where none stands now - a directory put in its place, or a link to
    /// one, no more than nothing at all; and, where the open found nothing and a file stands now, a file that changed while it was
    /// read. Any other failure over a file that stands is raised as it came.
    /// </summary>
    /// <param name="file">The file, absolute.</param>
    /// <exception cref="AgentReadRefusedException">The open file stands at a place an agent may not read, or a link put on its way leads the open to one.</exception>
    /// <exception cref="FileNotFoundException">No file is there; what the open met is inside.</exception>
    /// <exception cref="CodeTextChangedException">Nothing was there as it was opened, and a file stands there now.</exception>
    /// <exception cref="IOException">The file could not be opened or named, or is no regular file.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public Stream OpenRead(string file)
    {
        try
        {
            return AgentFiles.OpenedOrRefused(_fileSystem, file, opened => _decider.Value.Opened(opened, write: false).Denied);
        }
        catch (Exception ex) when (ex is not AgentReadRefusedException && KnownCauses.FileFailure(ex))
        {
            var now = Standing(file);

            if (now.Denied is { } denied)
            {
                throw new AgentReadRefusedException(denied);
            }

            if (now.Length is null)
            {
                throw new FileNotFoundException($"no file is at '{file}'", file, ex);
            }

            if (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new CodeTextChangedException(file, ex);
            }

            throw;
        }
    }
}

/// <summary>
/// What one look at a file a value names found (<see cref="AgentValueReach.Standing"/>): a file, by its length; none; or a look
/// refused, with why, which tells nothing of whether one is there. Never a place to look at again.
/// </summary>
public sealed record AgentValueStanding
{
    private AgentValueStanding(long? length, AgentPolicyAnswer.Denied? denied)
    {
        Length = length;
        Denied = denied;
    }

    /// <summary>No file is there: nothing, a directory, or a link that leads to either.</summary>
    internal static AgentValueStanding None { get; } = new(null, null);

    /// <summary>How many bytes the file there holds; null where none is, or the look was refused.</summary>
    public long? Length { get; }

    /// <summary>Why the look was refused; null where it was not.</summary>
    public AgentPolicyAnswer.Denied? Denied { get; }

    /// <summary>A file of <paramref name="length"/> bytes is there.</summary>
    internal static AgentValueStanding There(long length) => new(length, null);

    /// <summary>The look was refused as <paramref name="denied"/> says.</summary>
    internal static AgentValueStanding Refused(AgentPolicyAnswer.Denied denied) => new(null, denied);
}
