using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The <c>shard-form</c> step: a shard form an agent answered, written into the configuration of the worktree the step
/// works in and kept there only where it holds. It is written for every leg that would use it - the one the step names,
/// those the run splits the same way, and each other that takes their settings on a system of theirs
/// (<see cref="FlowShards.AlikeTo"/>) - and then each of them is built and its tests are run in shards, as many as any of
/// them is asked for, and held to its whole command (<see cref="ShardSplit.Proves"/>). Where one was not shown to run
/// what its command does, the configuration is put back as it was, however the step ended: a leg that did not pass, a
/// stop and a refusal alike. Its answer is what its legs reached, as every step that runs legs answers it.
/// </summary>
/// <remarks>
/// <para>
/// It is the engine that writes the configuration, and only the form's text of it (<see cref="ShardForms.Kept"/>): no
/// agent may write that file, which says what runs. A form there is replaced, so the step takes a better one.
/// </para>
/// <para>
/// A step cut off by a crash leaves the form in its agent's worktree. It is in no other tree, for nothing folds it before
/// the step has passed, and the step's next attempt writes its own in its place.
/// </para>
/// </remarks>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the record of the agent the step works in.</param>
/// <param name="fileSystem">Reads and writes the worktree's configuration, and keeps the step's records.</param>
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run began.</param>
/// <param name="children">Records the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="tests">Tests the legs.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
/// <param name="configs">Reads the worktree's configuration.</param>
public sealed class ShardFormStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, ITestLegs tests, IAgentIsolation isolation, FlowGraphSyncs graph, IConfigStore configs)
    : LegStepRunner(contextLoader, platform, store, fileSystem, output, children, isolation, graph), IFlowAnswerCheckRunner
{
    /// <summary>The key whose expression yields the leg.</summary>
    public const string LegKey = "leg";

    /// <summary>The key whose expression yields the form, which is what the step judges of an agent's answer.</summary>
    public const string FormKey = "form";

    /// <inheritdoc/>
    public override string Type => WorkflowStepTypes.ShardForm;

    /// <inheritdoc/>
    protected override async Task<LegRunResult> RunLegsAsync(FlowStepRun run, HarnessContext context, string tree, ILegRunWatch watch, ILegIsolation isolation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var file = Path.Combine(tree, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);

        // Without one of its own, the worktree's legs are run by the main checkout's, which the form is not written into.
        if (!Files.IsFileOrUnlooked(file))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{run.Spelling}' writes a form into the configuration of the worktree it works in, and '{tree}' has no '{HarnessLayout.ConfigFileRelative}'. Commit that file, and run the step again. No test was run.");
        }

        var before = Files.ReadAllBytes(file);
        var config = Loaded(file, "cannot be read");
        var legs = AlikeOf(run, (await PlaceOfAsync(run, cancellationToken).ConfigureAwait(false)).Place, config, tree);
        var (form, problems) = Answered(run, legs);

        if (problems.Count > 0)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, $"'{run.Spelling}' cannot keep the form its '{FormKey}' yields: {string.Join("; ", problems)}. No test was run.");
        }

        if (form is null)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{run.Spelling}' keeps the form its '{FormKey}' yields, and it yields none: no way was found to split the tests of {Names(legs)}. No test was run.");
        }

        var holds = false;

        try
        {
            await Files.WriteAllBytesAtomicAsync(file, ShardForms.Kept(before, config, legs, form), cancellationToken).ConfigureAwait(false);
            _ = Loaded(file, "cannot be read with the form in it, so it was put back as it was");

            var result = await tests.RunAsync(
                new TestLegsRequest
                {
                    Directory = tree,
                    LegNames = [.. legs.Legs.Select(leg => leg.Name)],
                    Split = ShardSplit.Of(legs.Shards, shard: null, isolated: false, proves: true),
                    ShardsAtOnce = run.Processes,
                    Watch = watch,
                    WaitsForLocks = true,
                    Isolation = isolation,
                    Priority = PriorityOf(run),
                },
                RunId.New(),
                cancellationToken).ConfigureAwait(false);

            var lines = result.Report.Lines;

            holds = !result.Stopped && !result.Cancelled && legs.Legs.All(leg => lines.Any(line => line.Leg == leg.Name && Shown(line)));

            // What ended the run, or a leg that did not pass, decides the step, as of every step that runs legs. Where
            // neither did, a form that was not shown to hold is refused: it never passes for one that was.
            return holds || result.Stopped || result.Cancelled || lines.Any(line => FlowLegVerdicts.ClassOf(line.Verdict) != FlowLegClass.None)
                ? result
                : result with
                {
                    Stopped = true,
                    ExitCode = HarnessExit.Refused,
                    Message = $"'{run.Spelling}' did not keep its form: none of {Names(legs)} failed, and not each was shown to run in its shards what its whole command does. "
                        + $"One that was not run never is, and nor is one whose machine has an older {ToolPackage.Command}.",
                };
        }
        finally
        {
            if (!holds)
            {
                // Put back whatever ended the step, so nothing of the step's own token reaches it.
                await Files.WriteAllBytesAtomicAsync(file, before, CancellationToken.None).ConfigureAwait(false);
            }
        }

        HarnessConfig Loaded(string path, string how)
        {
            try
            {
                return configs.Load(path);
            }
            catch (ConfigException refused)
            {
                throw new HarnessException(HarnessExit.ConfigInvalid, $"the configuration '{run.Spelling}' writes its form into {how}: {ReportText.Sentence(refused.Message)}", refused);
            }
        }
    }

    /// <summary>
    /// What this step, run as <paramref name="check"/> is with an agent's answer in its read, would find wrong with the form
    /// that answer gives, before it runs a test by it. None where the answer gives none, which an agent that found no way
    /// says; and none where the step could not say for which legs, which is nothing that agent can put right.
    /// </summary>
    /// <param name="check">The step's run, as the engine would hand it the run as it stands, with what it reads of the answer.</param>
    /// <param name="cancellationToken">Stops the loading of the repository's context.</param>
    /// <remarks>
    /// Read with the main checkout's configuration: the agent whose worktree the step works in is made after the answer.
    /// </remarks>
    public async Task<IReadOnlyList<string>> AnswerProblemsAsync(FlowStepRun check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);

        var (place, context) = await PlaceOfAsync(check, cancellationToken).ConfigureAwait(false);

        try
        {
            return Answered(check, AlikeOf(check, place, context.Config, context.Layout.MainCheckoutRoot)).Problems;
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught))
        {
            return [];
        }
    }

    /// <summary>The legs the step writes its form for, by <paramref name="config"/> and <paramref name="tree"/>.</summary>
    /// <param name="run">The step's run, with what the engine read for it.</param>
    /// <param name="place">The run the step belongs to.</param>
    /// <param name="config">The configuration the form goes into.</param>
    /// <param name="tree">The tree it is of.</param>
    /// <exception cref="HarnessException">What its keys yield is no leg that runs tests, or no count.</exception>
    private LegsAlike AlikeOf(FlowStepRun run, FlowRunPlace place, HarnessConfig config, string tree)
    {
        var leg = ReadOf(run, LegKey).AsTemplateText();

        if (FlowShards.CountOf(ReadOf(run, ShardSplit.ShardsKey)) is not { } shards)
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"'{run.Spelling}' splits tests into as many shards as its '{ShardSplit.ShardsKey}' yields, and it yields '{ReadOf(run, ShardSplit.ShardsKey).AsTemplateText()}': "
                + $"it is {ShardSplit.CountAllowed}, and more than {ShardDealer.Fewest}. No test was run.");
        }

        return FlowShards.AlikeTo(place.Definition, config, tree, Files, leg, shards)
            ?? throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"'{run.Spelling}' splits the tests of the leg its '{LegKey}' yields, and '{leg}' is no leg that runs tests. No test was run.");
    }

    /// <summary>The form the step's answer gives and everything wrong with it; neither where it gives none.</summary>
    /// <param name="run">The step's run, with what the engine read for it.</param>
    /// <param name="legs">The legs it is for.</param>
    private static (ShardForm? Form, IReadOnlyList<string> Problems) Answered(FlowStepRun run, LegsAlike legs)
    {
        if (ReadOf(run, FormKey).ToNode() is not { } answered)
        {
            return (null, []);
        }

        try
        {
            var form = ShardForms.Read(answered);

            return (form, [.. ConfiguredShardStrategy.Misread(legs.Invocation with { Shard = form })]);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return (null, [unread.Message]);
        }
    }

    /// <summary>Whether <paramref name="line"/> says that its leg passed, and that its shards ran what its whole command does.</summary>
    private static bool Shown(LedgerLine line) => line is { Verdict: LegVerdict.Passed, Shards.Whole.Holds: true };

    private static FlowValue ReadOf(FlowStepRun run, string key)
        => run.Read is { } read && read.TryGetValue(key, out var value) ? value : FlowValue.Missing;

    private static string Names(LegsAlike legs) => string.Join(", ", legs.Legs.Select(leg => $"'{leg.Name}'"));
}
