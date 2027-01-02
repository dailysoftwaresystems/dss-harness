using System.Collections.Concurrent;
using System.Text.Json;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One leg's listing, as a run keeps it for the next call of the same leg on the same tree (<see cref="ListedOnce"/>).</summary>
/// <param name="Leg">The leg, as the configuration declares it.</param>
/// <param name="Build">The build of the tool that listed it (<see cref="CommittedHarness.Build"/>).</param>
/// <param name="Tree">What the tree held as it was built and listed, the same before and after.</param>
/// <param name="RunDirectory">Where the leg run that listed it keeps its records.</param>
/// <param name="Units">Each unit listed.</param>
internal sealed record LegListingKept(string Leg, string Build, LegTreeStand Tree, string RunDirectory, IReadOnlyList<LegListedUnit> Units);

/// <summary>
/// A run's listings of its legs' tests, each made once: a build and a listing are the same for the same leg of the same tree -
/// the same commit, with each file that is not as the commit holds it alike (<see cref="LegTreeStand.HoldsAs"/>), its
/// .harness-config among them - by the same build of this tool on the same machine, so a call that asks for one a call of the run
/// made already is answered from it and builds nothing. Two that ask for one at once make it once: the second waits for the
/// first, and makes its own only where that one listed nothing. A listing is kept only where the tree held the same before
/// and after it, and none where git cannot say what a tree holds. What git ignores is not compared, and the answer says so: a build
/// writes there itself, so none would ever be held the same.
/// </summary>
/// <param name="fileSystem">Keeps the listings.</param>
/// <param name="git">Says what a tree holds.</param>
internal sealed class ListedOnce(IFileSystem fileSystem, IGitClient git)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _making = new(PathCase.Comparer);

    /// <summary>
    /// The listing of <paramref name="leg"/> on <paramref name="tree"/>: the one kept in <paramref name="kept"/> where the
    /// run made it already, else what <paramref name="list"/> makes, kept there for the next.
    /// </summary>
    /// <param name="kept">Where the run keeps its listings; null for a caller that keeps none, whose every call lists.</param>
    /// <param name="leg">The leg, as the configuration declares it.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="list">Builds the leg and lists it.</param>
    /// <param name="cancellationToken">Stops the wait and the listing.</param>
    public async Task<AgentTestListing> OfAsync(string? kept, string leg, string tree, Func<Task<AgentTestListing>> list, CancellationToken cancellationToken)
    {
        if (kept is null || await LegTreeStand.OfAsync(git, tree, cancellationToken).ConfigureAwait(false) is not { } stand)
        {
            return await list().ConfigureAwait(false);
        }

        var file = Path.Combine(kept, FileContentHash.OfText(CompositeKey.Of([leg, CommittedHarness.Build, stand.Head, .. stand.Files.OrderBy(held => held.Key, StringComparer.Ordinal).SelectMany(held => new[] { held.Key, held.Value })])) + ".json");
        var making = _making.GetOrAdd(file, _ => new SemaphoreSlim(1, 1));
        await making.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (Read(file) is { } made && made.Leg == leg && made.Build == CommittedHarness.Build && stand.HoldsAs(made.Tree))
            {
                return new AgentTestListing(made.Units, Reason: null)
                {
                    Detail = $"nothing was built: this run listed the leg on a tree that held the same already, what git ignores not compared, in '{made.RunDirectory}'",
                };
            }

            var listing = await list().ConfigureAwait(false);

            if (listing is { Units: { } units, RunDirectory: { } run } && stand.HoldsAs(await LegTreeStand.OfAsync(git, tree, cancellationToken).ConfigureAwait(false)))
            {
                fileSystem.CreateDirectory(kept);
                fileSystem.WriteAllTextAtomic(file, JsonSerializer.Serialize(new LegListingKept(leg, CommittedHarness.Build, stand, run, units), JsonStateFile.LineOptions), CancellationToken.None);
            }

            return listing;
        }
        finally
        {
            _ = making.Release();
        }
    }

    /// <summary>The listing kept in <paramref name="file"/>; null where none is, or it does not read, and the leg is listed again.</summary>
    private LegListingKept? Read(string file)
    {
        try
        {
            return fileSystem.IsFileOrUnlooked(file) ? JsonSerializer.Deserialize<LegListingKept>(fileSystem.ReadAllText(file), JsonStateFile.LineOptions) : null;
        }
        catch (Exception unread) when (unread is JsonException || KnownCauses.FileFailure(unread))
        {
            return null;
        }
    }
}
