using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Hosts;

/// <summary>Every copy of <c>dotnet</c> on this machine.</summary>
/// <remarks>A seam, like the program this process is: which copy <c>update-tool</c> runs turns on what is installed here.</remarks>
public interface IDotnetCopies
{
    /// <summary>Each copy, by its path, in the order they are asked: the PATH's, then those where an installer puts one.</summary>
    IReadOnlyList<string> Here();
}

/// <inheritdoc cref="IDotnetCopies"/>
public sealed class DotnetCopies(LocalProgramResolver programs, IHostPlatform platform) : IDotnetCopies
{
    private readonly LocalProgramResolver _programs = programs;
    private readonly IHostPlatform _platform = platform;

    public IReadOnlyList<string> Here()
        => _programs.Copies(HostInspector.DotnetProgram, ToolSearchDirectories.BuiltIn(_platform.PlatformKey)).Copies;
}

/// <summary>
/// Which <c>dotnet</c> installs and updates the tool on a machine that may hold several: the first whose SDKs hold one new
/// enough for it (<see cref="ToolPackage.MinimumSdkMajor"/>).
/// </summary>
/// <remarks>
/// The PATH's first is not always the one: Homebrew's stands ahead of the .NET installer's on a Mac, and a distribution's own
/// ahead of one put in the home directory, each at a release of its own. Only the tool's own installation is made with the one
/// chosen here: a leg's build runs the <c>dotnet</c> its repository's run finds, whatever its release.
/// </remarks>
/// <typeparam name="T">How a copy is started: a path here, a connection that spells it on a host.</typeparam>
/// <param name="Dotnet">The copy: the first new enough, else the first there is.</param>
/// <param name="Listing">What that copy answered <c>--list-sdks</c> with.</param>
/// <param name="Sdks">The SDKs that copy listed.</param>
/// <param name="Listed">The SDKs of every copy asked, each once.</param>
internal sealed record DotnetSdks<T>(T Dotnet, ProcessResult Listing, IReadOnlyList<SdkListing> Sdks, IReadOnlyList<SdkListing> Listed)
{
    /// <summary>Whether the copy holds an SDK that installs and runs the tool.</summary>
    public bool Enough => Listing.Succeeded && Sdks.Any(sdk => sdk.Major >= ToolPackage.MinimumSdkMajor);

    /// <summary>Every SDK listed, by its version, or <c>none</c>.</summary>
    public string Versions => Listed.Count == 0 ? "none" : string.Join(", ", Listed.Select(sdk => sdk.Version).Distinct(StringComparer.Ordinal));

    /// <summary>Asks <paramref name="first"/>, and each of <paramref name="others"/> only where it holds no SDK new enough.</summary>
    /// <param name="first">The copy a name starts.</param>
    /// <param name="others">The rest, in order; asked for only where the first does not do.</param>
    /// <param name="list">Runs one copy's <c>--list-sdks</c>.</param>
    public static async Task<DotnetSdks<T>> ChooseAsync(T first, Func<Task<IReadOnlyList<T>>> others, Func<T, Task<ProcessResult>> list)
    {
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(list);

        var asked = await ReadAsync(first).ConfigureAwait(false);

        // A machine that did not answer says nothing of its other copies either.
        if (asked.Enough || !HostProbes.Answered(asked.Listing))
        {
            return asked;
        }

        var listed = new List<SdkListing>(asked.Sdks);

        foreach (var other in await others().ConfigureAwait(false))
        {
            var read = await ReadAsync(other).ConfigureAwait(false);

            if (read.Enough)
            {
                return read;
            }

            listed.AddRange(read.Sdks);
        }

        return asked with { Listed = listed };

        async Task<DotnetSdks<T>> ReadAsync(T copy)
        {
            var listing = await list(copy).ConfigureAwait(false);
            var sdks = listing.Succeeded ? HostProbes.ReadSdks(listing.StandardOutput) : [];

            return new DotnetSdks<T>(copy, listing, sdks, sdks);
        }
    }
}

/// <summary>What is said of a release put in a directory of its own and started there, before it replaces the one installed.</summary>
internal static class ToolTrial
{
    /// <summary>
    /// The file a tool's package holds for each .NET it is built for. An SDK older than the .NET a release is built for looks
    /// for the one of its own, and says this name as not found, in whatever language it speaks: exit 1, and the release
    /// installed before stays as it was. Measured with the .NET SDK 10.0.116, of a package built for .NET 11.
    /// </summary>
    private const string SettingsFile = "DotnetToolSettings.xml";

    /// <summary>What to do about a .NET too old, or one the tool's program does not find.</summary>
    public static string Remedy { get; } =
        $"install the .NET {ToolPackage.MinimumSdkMajor} SDK or newer (https://dotnet.microsoft.com/download) with the system's own installer, "
        + "or in the directory DOTNET_ROOT names";

    /// <summary>Whether putting a release on trial failed because the SDK is older than the .NET the release is built for.</summary>
    /// <param name="put">How it ended.</param>
    public static bool SdkTooOld(ProcessResult put)
    {
        ArgumentNullException.ThrowIfNull(put);

        return !put.Succeeded && (put.StandardError + put.StandardOutput).Contains(SettingsFile, StringComparison.Ordinal);
    }

    /// <summary>Whether <paramref name="started"/> is the release <paramref name="version"/> saying its version.</summary>
    /// <param name="started">How the release put on trial ended, asked for its version.</param>
    /// <param name="version">The release.</param>
    public static bool Runs(ProcessResult started, string version)
    {
        ArgumentNullException.ThrowIfNull(started);

        return started.Succeeded && LineSplitter.LinesOf(started.StandardOutput).Any(line => line.Trim() == version);
    }
}
