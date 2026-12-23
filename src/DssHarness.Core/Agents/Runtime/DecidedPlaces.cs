using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Runners;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The one decision of a place an agent's read or write reaches, on one ground: held to its roots (<see cref="Paths"/>), then
/// asked of its policy (<see cref="Policy"/>) as that read or write - a path as it is given, and the place an open file
/// stands at, decided again as the path was. What the harness's runtime decides each tool's read and write by, its
/// <c>graph</c> tool's file and an edit's landing among them (<see cref="Codebase.CodebaseGraphService.PlacesOf"/>), what a value an agent
/// produced is held to (<see cref="AgentValuePlaces"/>), a run's own file inputs (<see cref="Orchestration.Flow.FlowInputs"/>)
/// and a file the engine hands a step (<see cref="FileReaches"/>) - each by this, so none decides a read or a write otherwise.
/// What a tool takes away is held to the roots as a write is, and asked of the policy by its rule of a delete
/// (<see cref="AgentPolicy.Delete"/>), which reads what git says of the path besides.
/// </summary>
/// <param name="Paths">Where the agent's paths may lead.</param>
/// <param name="Policy">What the policy answers a place read and a place written, on the same ground.</param>
public sealed record DecidedPlaces(ConfinedPaths Paths, PlacePolicy Policy)
{
    /// <summary>
    /// Whether a place, by its absolute path, is one a search passes over and says nothing of - no agent's to read there or not, for nothing asked
    /// of the tool is about it; none where it is null.
    /// </summary>
    public Func<string, bool>? PassedOver { get; init; }

    /// <summary>The decision on <paramref name="ground"/>: its roots and its policy, built over the same ground.</summary>
    /// <param name="fileSystem">Resolves the links, and says how each root compares names.</param>
    /// <param name="platform">The platform, whose spellings are refused.</param>
    /// <param name="ground">The ground the places are decided on.</param>
    public static DecidedPlaces On(IFileSystem fileSystem, IHostPlatform platform, AgentPolicyGround ground)
        => On(fileSystem, platform, ground, out _);

    /// <summary>The decision on <paramref name="ground"/> (<see cref="On(IFileSystem, IHostPlatform, AgentPolicyGround)"/>), and the policy it is decided by, for a caller that asks it more: both made of one asking of the file system.</summary>
    /// <param name="fileSystem">Resolves the links, and says how each root compares names.</param>
    /// <param name="platform">The platform, whose spellings are refused.</param>
    /// <param name="ground">The ground the places are decided on.</param>
    /// <param name="policy">The policy on that ground.</param>
    public static DecidedPlaces On(IFileSystem fileSystem, IHostPlatform platform, AgentPolicyGround ground, out AgentPolicy policy)
    {
        var asking = new PathCase.Asking(fileSystem);
        policy = new AgentPolicy(fileSystem, platform, ground, asking);

        return new(new ConfinedPaths(fileSystem, platform, ground, asking), new PlacePolicy(policy.Read, policy.Write));
    }

    /// <summary>The place a read of <paramref name="path"/> reaches, decided: held to the roots, then asked of the policy as a read.</summary>
    /// <param name="path">The path as it is given.</param>
    public ConfinedPath Read(string path) => Paths.Read(path).Allowed(Policy.Read);

    /// <summary>The place a write of <paramref name="path"/> reaches, decided: held to the writable roots and through no link, then asked of the policy as a write.</summary>
    /// <param name="path">The path as it is given.</param>
    public ConfinedPath Write(string path) => Paths.Write(path).Allowed(Policy.Write);

    /// <summary>The place <paramref name="path"/> reaches as <paramref name="access"/> says, decided (<see cref="Read"/>, <see cref="Write"/>).</summary>
    /// <param name="path">The path as it is given.</param>
    /// <param name="access">Whether it names a place read or written.</param>
    public ConfinedPath Reached(string path, PathAccess access) => access == PathAccess.Write ? Write(path) : Read(path);

    /// <summary>
    /// The place an open file stands at, decided: held to the roots by their own names as the system gives an open file's
    /// (<see cref="ConfinedPaths.Opened"/>), then asked of the policy as a write where it is written, else as a read.
    /// </summary>
    /// <param name="final">Where the open file stands, as the system names it.</param>
    /// <param name="write">Whether the file is open to be written.</param>
    public ConfinedPath Opened(string final, bool write) => Paths.Opened(final, write).Allowed(write ? Policy.Write : Policy.Read);
}

/// <summary>What a policy answers of a place, by its absolute path: read, and written.</summary>
/// <param name="Read">Whether the place may be read.</param>
/// <param name="Write">Whether the place may be written.</param>
public sealed record PlacePolicy(Func<string, AgentPolicyAnswer> Read, Func<string, AgentPolicyAnswer> Write);
