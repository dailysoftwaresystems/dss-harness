using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>Where a name leads: its real place and what stands there, or why that cannot be told.</summary>
/// <param name="Real">The place, every link on the way followed; where the walk ended, the name it ended at.</param>
/// <param name="Kind">What stands there; null where it cannot be told.</param>
/// <param name="Round">The link the way leads back to; null where it does not lead round.</param>
/// <param name="Why">Why a link on the way cannot be followed; null where each can.</param>
internal readonly record struct HiddenWay(string Real, PathKind? Kind, string? Round = null, string? Why = null);

/// <summary>
/// Where the hidden places lead at one moment - as a command line is made (<see cref="HiddenStanding"/>), as an agent's tool is
/// called (<see cref="Policy.AgentPolicyCall"/>): each name, and each directory on the way to one, looked at once for all of them.
/// </summary>
/// <param name="fileSystem">Looks at the names.</param>
internal sealed class HiddenWays(IFileSystem fileSystem)
{
    private readonly Dictionary<string, HiddenWay> _ways = new(StringComparer.Ordinal);

    /// <summary>
    /// Where <paramref name="path"/> leads: from where the directory it is in leads, so each directory is looked at once however
    /// many places are below it, and none below one that is not there; below one that may not be looked at each name is asked itself.
    /// </summary>
    /// <param name="path">A name, whole, with no separator at its end.</param>
    public HiddenWay Of(string path)
    {
        if (_ways.TryGetValue(path, out var known))
        {
            return known;
        }

        return _ways[path] = PlatformPaths.DirectoryAbove(path) is not { } above ? new HiddenWay(path, PathKind.Directory)
            : Of(above) is var way && (way.Round ?? way.Why) is not null ? way
            : In(way.Real, path) is var at && way.Kind is (PathKind.File or PathKind.None) ? new HiddenWay(at, PathKind.None)
            : fileSystem.KindAtNameOrUnlooked(at) is var kind && kind is not (PathKind.Link or null) ? new HiddenWay(at, kind)
            : Followed(at) is var led && kind is null && led.Why is not null ? new HiddenWay(at, null)
            : led;
    }

    /// <summary>The last name of <paramref name="path"/> in <paramref name="directory"/>, with the separator before it there.</summary>
    /// <param name="directory">The directory.</param>
    /// <param name="path">The path whose last name it is.</param>
    public static string In(string directory, string path)
        => PlatformPaths.Joined(windows: path[path.Length - Path.GetFileName(path).Length - 1] == '\\', directory, [Path.GetFileName(path)]);

    /// <summary>Where the link at <paramref name="link"/> leads.</summary>
    private HiddenWay Followed(string link)
    {
        try
        {
            var led = Path.TrimEndingDirectorySeparator(fileSystem.ResolveLinks(link));

            return new HiddenWay(led, fileSystem.KindAtNameOrUnlooked(led));
        }
        catch (LinkCycleException ex)
        {
            return new HiddenWay(link, null, Round: Path.TrimEndingDirectorySeparator(ex.Step));
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return new HiddenWay(link, null, Why: ex.Message.TrimEnd('.'));
        }
    }
}
