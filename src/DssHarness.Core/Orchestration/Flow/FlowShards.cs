using System.Globalization;
using DssHarness.Core.Commands;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The legs whose tests a workflow runs in shards, those one way to split them is for, and the step a workflow has to hold
/// where nothing says how some are split. The one owner of each: a run's <c>orient</c> step, the check of a workflow and
/// the step that writes a way ask here.
/// </summary>
public static class FlowShards
{
    /// <summary>
    /// The step that builds each way a workflow lacks, as the shipped workflow holds it, on one line a workflow's
    /// <c>steps</c> can take.
    /// </summary>
    public const string WaysStep
        = "- {name: shard-ways, dependsOn: [codebase], when: '!empty(orient.unsharded)', forEach: 'orient.unsharded', onFailure: recover, "
            + "use: ./shard-tests/shard-tests.yml, with: {leg: 'item.leg', shards: 'item.shards', orient: 'orient'}}";

    /// <summary>
    /// Each leg a <c>test</c> step of <paramref name="definition"/> runs the tests of in more than one shard, and how many,
    /// once for each step that does: the flow's steps, its recovery's and those of each workflow it uses. A step that names
    /// no legs runs every declared one; a name that is no leg or leg set is left to the check that refuses it.
    /// </summary>
    /// <param name="definition">The definition, its uses resolved.</param>
    /// <param name="config">The configuration that declares the legs.</param>
    public static IEnumerable<LegAsked> Asked(WorkflowDefinition definition, HarnessConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        return FlowScope.Of(definition)
            .OfType("test")
            .Select(declared => (declared.Step, Shards: FlowUse.ShardsOf(definition, declared, declared.Step)))
            .Where(asked => asked.Shards > ShardDealer.Fewest)
            .SelectMany(asked => LegsOf(asked.Step, config).Select(leg => new LegAsked(leg, asked.Shards!.Value)));
    }

    /// <summary>
    /// The legs one way to split the tests of <paramref name="leg"/> as <paramref name="shards"/> shards is for, with
    /// whatever <paramref name="definition"/> asks of them; <see langword="null"/> where it is no leg that runs tests.
    /// </summary>
    /// <param name="definition">The run's definition, its uses resolved.</param>
    /// <param name="config">The configuration.</param>
    /// <param name="tree">The tree the legs are read against.</param>
    /// <param name="files">Reads the tree.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="shards">How many shards.</param>
    public static LegsAlike? AlikeTo(WorkflowDefinition definition, HarnessConfig config, string tree, IFileSystem files, string leg, int shards)
        => UnshardedLegs
            .Alike(config, tree, files, [.. Asked(definition, config), new LegAsked(leg, shards)])
            .FirstOrDefault(legs => legs.Legs.Any(each => string.Equals(each.Name, leg, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// How many shards <paramref name="value"/> says - a whole number, or a text of one, as a run's input is - where a
    /// leg's tests may be split into so many; <see langword="null"/> otherwise, of one shard too, which splits nothing.
    /// </summary>
    /// <param name="value">What an expression yielded.</param>
    public static int? CountOf(FlowValue value)
        => int.TryParse(value.AsTemplateText(), NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > ShardDealer.Fewest && ShardDealer.Holds(count)
            ? count
            : null;

    /// <summary>
    /// What is wrong where <paramref name="definition"/> runs tests in shards that nothing says how to split, and holds no
    /// step that would write a way: one line for each way that is missing, with the legs it is for, and the step to add.
    /// </summary>
    /// <param name="definition">The definition, its uses resolved.</param>
    /// <param name="config">The configuration.</param>
    /// <param name="tree">The tree the legs are read against.</param>
    /// <param name="files">Reads the tree.</param>
    public static IEnumerable<string> Problems(WorkflowDefinition definition, HarnessConfig config, string tree, IFileSystem files)
        => FlowScope.Of(definition).OfType(WorkflowStepTypes.ShardForm).Any()
            ? []
            : UnshardedLegs.Of(config, tree, files, Asked(definition, config)).Select(legs =>
                $"it runs the tests of {string.Join(", ", legs.Legs.Select(leg => $"'{leg.Name}'"))} in {ReportText.Counted(legs.Shards, "shard")}, nothing says how "
                + $"those of '{legs.Invocation.Runner}' are split, and no step of it builds a way: take shards out of each step that runs them, or add before "
                + $"them the step the {WorkflowTemplates.ShippedWorkflowName} workflow has for that, with the files it names - which "
                + $"'{ToolPackage.Command} {InitService.CommandName}' writes for that workflow, and '{ToolPackage.Command} {WorkflowExportService.CommandName} "
                + $"{WorkflowTemplates.ShippedWorkflowName} --shipped --to <dir>' for any other: {WaysStep}");

    private static IEnumerable<string> LegsOf(WorkflowStep step, HarnessConfig config)
    {
        if (step.Legs.Count == 0)
        {
            return config.Legs.Keys;
        }

        List<string> known = [.. step.Legs.Where(name => config.Legs.ContainsKey(name) || config.LegSets.ContainsKey(name))];

        return known.Count == 0 ? [] : LegSelection.Resolve(config, known).Legs.Select(leg => leg.Name);
    }
}
