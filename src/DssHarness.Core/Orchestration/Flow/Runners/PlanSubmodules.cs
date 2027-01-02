using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The submodules a plan's work items change - each that a path an item owns names (<see cref="SubmoduleMends"/>) - and what keeps this run from changing one, asked
/// before an agent is started on any: the plan's approval shows each by the remote its mend is pushed to, and a plan that names one that cannot be changed is no plan to approve.
/// </summary>
/// <param name="git">Asks the main checkout, and its checkout of each submodule named.</param>
/// <param name="files">Looks at whether the main checkout names a submodule at all: where none is, git is asked nothing.</param>
/// <param name="platform">The system git runs on.</param>
/// <param name="publisher">Asks a submodule's remote whether it would take a push, and which branch is its default.</param>
/// <param name="sshHosts">Says which host an address over ssh reaches.</param>
public sealed class PlanSubmodules(IGitClient git, IFileSystem files, IHostPlatform platform, IGitPublisher publisher, SshHostNames sshHosts)
{
    /// <summary>What a plan changes beside its own repository, and what keeps this run from it.</summary>
    /// <param name="Named">Each submodule it changes, one around another that it names among them: that one gets a commit too, which records the inner one's.</param>
    /// <param name="Problems">What another plan would put right: a submodule this repository lets no run change.</param>
    /// <param name="Kept">What a person alone puts right: a submodule that is not here, stands elsewhere, has no remote, or whose remote takes no push from this user.</param>
    internal sealed record Found(IReadOnlyList<FlowSubmodule> Named, IReadOnlyList<string> Problems, IReadOnlyList<string> Kept);

    /// <summary>Which repositories a plan that changes <paramref name="named"/> changes, in words for the person who approves it.</summary>
    internal static string Said(IReadOnlyList<FlowSubmodule> named)
        => named.Count == 0
            ? "It changes this repository alone."
            : $"Beside this repository it changes {(named.Count == 1 ? "a submodule, which gets" : $"{named.Count} submodules, each of which gets")} a branch and a pull request of its own: "
                + $"{string.Join("; ", named.Select(one => one.Said))}. {Written}";

    /// <summary>What a person who approves it is told of the words that go there.</summary>
    internal const string Written = "The title and the commit messages go there as they are written; nothing else there names this repository.";

    /// <summary>The submodules <paramref name="items"/> change, in order, and what is in the way of each.</summary>
    /// <param name="items">The plan's work items.</param>
    /// <param name="context">The repository.</param>
    /// <param name="run">The run, whose name the branch asked about bears: one no remote has.</param>
    /// <param name="looked">Whether the submodules and their remotes are looked at; false asks for the problems alone.</param>
    /// <param name="cancellationToken">Stops git.</param>
    internal async Task<Found> OfAsync(IReadOnlyList<JsonNode?> items, HarnessContext context, string run, bool looked, CancellationToken cancellationToken)
    {
        var main = context.Layout.MainCheckoutRoot;
        var submodules = new AgentSubmodules(git, files);
        List<string> owned = [.. items.OfType<JsonObject>().SelectMany(item => item["ownedPaths"] as JsonArray ?? []).Select(TextOf).OfType<string>()];

        if (owned.Count == 0 || !submodules.NamesAny(main) || await git.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false) is not { } head)
        {
            return new([], [], []);
        }

        var recorded = await submodules.RecordedAsync(main, head, cancellationToken).ConfigureAwait(false);
        var byPath = recorded.ToDictionary(one => one.Path, StringComparer.Ordinal);
        var written = SubmoduleMends.Of(owned, [.. byPath.Keys]);
        var named = new List<FlowSubmodule>();
        var (problems, kept) = (new List<string>(), new List<string>());

        foreach (var path in SubmoduleMends.WithThoseAround(written, [.. byPath.Keys]))
        {
            var one = byPath[path];
            var found = problems.Count + kept.Count;
            var said = $"submodule '{ReportText.Printable(path)}', {(written.Contains(path, StringComparer.Ordinal) ? "which a work item owns paths of" : "which is to record a commit made in one inside it")}, ";

            if (!SubmoduleMends.May(context.Config.Submodules, path))
            {
                problems.Add($"{said}is none this repository lets a run change: submodules.mayChange names {(context.Config.Submodules!.MayChange is { Count: > 0 } may ? Names.Line([.. may.Select(name => $"'{ReportText.Printable(name)}'")], "config.json") : "none")}");
            }

            if (!looked)
            {
                continue;
            }

            if (one.Missing is { } missing)
            {
                kept.Add($"{said}cannot be changed by this run: {missing}");
                named.Add(new(path, null));
                continue;
            }

            var checkout = await SubmoduleBranches.CheckoutAsync(git, Path.Combine(main, path), platform, cancellationToken).ConfigureAwait(false);

            if (checkout.Head != one.Commit)
            {
                kept.Add($"{said}stands in the main checkout at {(checkout.Head is { } stands ? ReportText.Commit(stands) : "no commit")}, and the main tree records {ReportText.Commit(one.Commit)}, which its mend is made on: "
                    + $"commit the newer one in the main tree, or run git submodule update --init -- {ReportText.Printable(one.Outermost)} in the main checkout");
            }

            if (checkout.Remote is not { } remote)
            {
                kept.Add($"{said}has nowhere its mend can be pushed to: {(checkout.HasRemote ? "none of its remotes is named origin, and it has more than one" : FlowCheckout.NoneShown)}");
                named.Add(new(path, null));
                continue;
            }

            if (await SubmoduleBranches.NotOneRepositoryAsync(git, Path.Combine(main, path), checkout, platform, sshHosts, cancellationToken).ConfigureAwait(false) is { } many)
            {
                kept.Add($"{said}has no one repository to go to: {many}");
            }

            // Asked before any agent is paid for, and only where nothing else keeps the run from it: a mend nobody may push is found out then, not at the run's end.
            if (problems.Count + kept.Count == found && await RefusedAsync(Path.Combine(main, path), remote, one.Commit, $"dssharness-asks-{run}", cancellationToken).ConfigureAwait(false) is { } refused)
            {
                kept.Add(said + refused);
            }

            named.Add(await SubmoduleBranches.ReadAsync(path, git, Path.Combine(main, path), checkout, platform, sshHosts, cancellationToken).ConfigureAwait(false));
        }

        return new(named, problems, kept);
    }

    /// <summary>Why the remote would not have the mend, by asking it: it takes no push of this user's, or does not say which branch is its default.</summary>
    private async Task<string?> RefusedAsync(string directory, string remote, string commit, string branch, CancellationToken cancellationToken)
    {
        var named = ReportText.Printable(remote);

        if (await publisher.PushRefusedAsync(directory, remote, commit, branch, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return $"cannot be pushed to by this user, as its remote '{named}' answered when asked: {refused}";
        }

        try
        {
            return (await publisher.HeadsAsync(directory, remote, cancellationToken).ConfigureAwait(false)).Default is null ? $"cannot be pushed to by a run: {SubmoduleBranches.NoDefault(named)}" : null;
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return $"cannot be pushed to by a run: {ReportText.Clause(unread.Message)}";
        }
    }

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
