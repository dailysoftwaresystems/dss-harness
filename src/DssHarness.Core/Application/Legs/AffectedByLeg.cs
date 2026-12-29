using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Application.Legs;

/// <summary>
/// The asks of <c>test --affected</c>, one for each tree the selected legs act on: a leg that names a worktree is given
/// what that worktree changed, every other what the checkout the command was typed in did. Each is made before any leg is
/// placed and is given to its legs as a work item's is, here and on a host alike, so each leg chooses after its own build.
/// </summary>
/// <param name="contexts">Finds the checkout and its legs.</param>
/// <param name="affected">Asks what a checkout changed.</param>
/// <param name="fileSystem">Writes each ask into the run's records.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="output">Says what each tree changed, and where its ask is kept.</param>
public sealed class AffectedByLeg(
    IHarnessContextLoader contexts,
    ICheckoutAffected affected,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IHarnessOutput output)
{
    /// <summary>
    /// <paramref name="request"/> with each leg's ask in place of what the person asked (<see cref="TestLegsRequest.Since"/>),
    /// each kept in the run's records as they begin. Refused before anything is read where the command line alone asks two
    /// things of one choice.
    /// </summary>
    /// <param name="request">The test's request, which asks what changed.</param>
    /// <param name="since">What it asks.</param>
    /// <param name="cancellationToken">Stops the asks.</param>
    /// <exception cref="HarnessException">
    /// The command line asks two things of one choice, or no leg of its names is declared (<see cref="HarnessExit.UsageError"/>);
    /// or an ask of the checkout the command was typed in could not be made (<see cref="ICheckoutAffected.AskAsync"/>).
    /// </exception>
    public async Task<TestLegsRequest> AskedAsync(TestLegsRequest request, AffectedSince since, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(since);

        Refuse(request, since);

        var context = await contexts.LoadAsync(request.Directory, cancellationToken).ConfigureAwait(false);
        var trees = LegSelection.Resolve(context.Config, request.LegNames).Legs
            .Select(leg => (leg.Name, leg.Leg, Tree: LegTrees.Here(context, leg.Leg, request.Here)))
            .GroupBy(leg => leg.Tree, platform.PathComparer());
        var asks = new Dictionary<string, AffectedAsk>(StringComparer.OrdinalIgnoreCase);
        var kept = new List<(string File, AffectedAsk Ask)>();

        foreach (var tree in trees)
        {
            var own = string.Equals(tree.Key, context.Layout.RepositoryRoot, platform.PathComparison);
            var ask = await AskOfAsync(tree.Key, own, since, AffectedRunners.StartPrograms(context.Config, tree.Key, fileSystem, tree.Select(leg => leg.Leg)), cancellationToken).ConfigureAwait(false);

            // The checkout's under the plain name, and one of another tree under each of its legs' (LegRecords.Ask), by which it is found.
            kept.AddRange(own ? [(OrchestratorLayout.AffectedAskFileName, ask)] : tree.Select(leg => (LegRecords.AskOf(leg.Name), ask)));

            foreach (var leg in tree)
            {
                asks[leg.Name] = ask;
            }
        }

        return request with
        {
            Since = null,
            AffectedOf = leg => asks[leg],
            Watch = new AsksKept(fileSystem, output, kept, request.Watch),
        };
    }

    /// <summary>Whether <paramref name="ask"/> selects nothing on <paramref name="leg"/>, so it is not built (<see cref="AffectedRunners.SelectsNothing"/>).</summary>
    /// <param name="ask">The leg's ask.</param>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the leg runs in.</param>
    /// <param name="leg">The leg.</param>
    public bool SelectsNothing(AffectedAsk ask, HarnessConfig config, string tree, LegConfig leg) => AffectedRunners.SelectsNothing(ask, config, tree, fileSystem, leg);

    /// <summary>Whether it does but for what the leg's own build may say (<see cref="AffectedRunners.AsksItsBuild(AffectedAsk, HarnessConfig, string, IFileSystem, LegConfig)"/>).</summary>
    /// <param name="ask">The leg's ask.</param>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the leg runs in.</param>
    /// <param name="leg">The leg.</param>
    public bool AsksItsBuild(AffectedAsk ask, HarnessConfig config, string tree, LegConfig leg) => AffectedRunners.AsksItsBuild(ask, config, tree, fileSystem, leg);

    /// <summary>
    /// Refuses, before anything is read, what cannot be asked beside what changed: a filter, for nothing says whether it adds
    /// tests to the choice or takes them from it; a proof of shards, which holds them to the whole command; and a host's copy
    /// as it was left, which need not hold the changes the tests are chosen by.
    /// </summary>
    private static void Refuse(TestLegsRequest request, AffectedSince since)
    {
        if (since.Reference is { } reference && string.IsNullOrWhiteSpace(reference))
        {
            throw new HarnessException(HarnessExit.UsageError, $"{AffectedSince.Option} was given an empty commit, so nothing was run: name one, or leave it out to compare with the repository's default branch.");
        }

        var beside = request.Filters.Count > 0 ? ("--filter", "the changes choose the tests, and nothing says whether a filter adds to them or takes from them; --exclude and --label leave tests out of the choice")
            : request.Split is { Proves: true } ? (ShardSplit.ProveOption, "it holds a leg's shards to what its whole command runs, and the leg runs what its changes choose")
            : request.UseStaged ? ("--use-staged", "a host's copy as it was left need not hold the changes the tests are chosen by")
            : ((string Option, string Why)?)null;

        if (beside is var (option, why))
        {
            throw new HarnessException(HarnessExit.UsageError, $"{AffectedSince.Option} and {option} cannot be given together, so nothing was run: {why}. Give one or the other.");
        }
    }

    /// <summary>
    /// The ask of <paramref name="tree"/>, said as it is made. A worktree a leg names that cannot be asked of leaves its legs
    /// whole, saying why, where placing them would not turn them away for the same cause; the checkout the command was typed
    /// in is refused.
    /// </summary>
    private async Task<AffectedAsk> AskOfAsync(string tree, bool own, AffectedSince since, bool programs, CancellationToken cancellationToken)
    {
        CheckoutAsk asked;

        try
        {
            asked = await affected.AskAsync(tree, since, programs, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (!own && KnownCauses.Answerable(ex))
        {
            var why = $"what the worktree '{tree}' changed could not be told: {HarnessException.CauseOf(ex).TrimEnd('.')}";
            output.Warn(TestService.CommandName, $"{why}. Its legs run whole.");

            return AffectedAsk.NoGraph(CheckoutAffected.Item, $"what '{tree}' changed", [], why);
        }

        var answer = asked.Ask.Answer;

        output.Info(
            TestService.CommandName,
            $"{(own ? string.Empty : $"'{tree}': ")}{ReportText.Counted(asked.Files, "file")} changed since '{asked.Reference}' ({ReportText.Commit(asked.Commit)}): "
                + $"{ReportText.Counted(answer.Tests.Count, "test")} reached"
                + (answer.Untested.Count == 0 ? string.Empty : $", {ReportText.Counted(answer.Untested.Count, "change")} reaching none")
                + (answer.Files.Count == 0 ? string.Empty : $"; which programs are made of the {ReportText.Counted(answer.Files.Count, "file")} they come to, and which tests run those, each leg's build tells"));

        return asked.Ask;
    }

    /// <summary>
    /// Keeps each ask in the run's directory as the run claims it, whole - each test reached, by what path, each change that
    /// reaches none - so a person can read what chose the tests while the legs work, and after a run that was cut off.
    /// </summary>
    private sealed class AsksKept(IFileSystem fileSystem, IHarnessOutput output, IReadOnlyList<(string File, AffectedAsk Ask)> asks, ILegRunWatch? watch) : ILegRunWatch
    {
        /// <inheritdoc/>
        public void Began(RunId run, string runDirectory)
        {
            foreach (var (name, ask) in asks)
            {
                var file = Path.Combine(runDirectory, name);

                JsonStateFile.Write(fileSystem, file, ask, CancellationToken.None);
                output.Info(TestService.CommandName, $"what chose the tests: {file}");
            }

            watch?.Began(run, runDirectory);
        }

        /// <inheritdoc/>
        public void Placed(IReadOnlyList<LegPlace> legs) => watch?.Placed(legs);

        /// <inheritdoc/>
        public void CopyMade(string leg) => watch?.CopyMade(leg);

        /// <inheritdoc/>
        public void Ended(LegEntry line) => watch?.Ended(line);

        /// <inheritdoc/>
        public void HostRunNamed(string leg, Hosts.HostId host, RunId run, string tree) => watch?.HostRunNamed(leg, host, run, tree);

        /// <inheritdoc/>
        public void OutagesKept(string leg, string record) => watch?.OutagesKept(leg, record);

        /// <inheritdoc/>
        public void Admitting(string leg, string asking, AdmissionTold told) => watch?.Admitting(leg, asking, told);
    }
}
