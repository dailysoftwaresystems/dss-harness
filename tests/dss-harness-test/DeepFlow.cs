using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Tests;

/// <summary>
/// Workflows whose steps nest as deep as a row asks, made as the YAML reader's nodes in a loop, so at any depth: the text of
/// a file that deep is no measure of a reading, for block nesting writes each level's indentation again on every line below
/// it, and the YAML reader scans flow nesting in time that grows faster than its depth. A step a row names at a level is a
/// word and the level written to one width (<see cref="Name"/>), so no name grows longer as the rows' sizes do.
/// </summary>
internal static class DeepFlow
{
    /// <summary>The name of the step <paramref name="word"/> at <paramref name="level"/>: the level written to seven digits.</summary>
    /// <param name="word">The name's word.</param>
    /// <param name="level">The level, from 1.</param>
    public static string Name(string word, int level) => $"{word}{level:D7}";

    /// <summary>A scalar holding <paramref name="value"/>.</summary>
    /// <param name="value">The scalar's text.</param>
    public static YamlScalarNode Text(string value) => new(value);

    /// <summary>A mapping of <paramref name="pairs"/>, in their order, each key a scalar.</summary>
    /// <param name="pairs">The keys and their values.</param>
    public static YamlMappingNode Map(params (string Key, YamlNode Value)[] pairs)
    {
        var map = new YamlMappingNode();

        foreach (var (key, value) in pairs)
        {
            map.Add(new YamlScalarNode(key), value);
        }

        return map;
    }

    /// <summary>A sequence of <paramref name="items"/>.</summary>
    /// <param name="items">The items, in order.</param>
    public static YamlSequenceNode List(params YamlNode[] items) => new(items);

    /// <summary>A step named <paramref name="name"/> of <paramref name="type"/>, with <paramref name="keys"/> after the two.</summary>
    /// <param name="name">The step's name.</param>
    /// <param name="type">The step's type.</param>
    /// <param name="keys">Its other keys.</param>
    public static YamlMappingNode Step(string name, string type, params (string Key, YamlNode Value)[] keys)
        => Map([("name", Text(name)), ("type", Text(type)), .. keys]);

    /// <summary>
    /// The steps of <paramref name="depth"/> levels, made from the deepest out: <paramref name="deepest"/> at the bottom,
    /// and each level's steps what <paramref name="level"/> makes of its number and the steps of the level below it - the
    /// first level's the flow's own.
    /// </summary>
    /// <param name="depth">How many levels.</param>
    /// <param name="level">A level's steps, given its number, from 1, and the steps of the level below it.</param>
    /// <param name="deepest">The steps below the deepest level.</param>
    public static YamlSequenceNode Nest(int depth, Func<int, YamlSequenceNode, YamlNode[]> level, params YamlNode[] deepest)
    {
        var steps = new YamlSequenceNode(deepest);

        for (var at = depth; at > 0; at--)
        {
            steps = new YamlSequenceNode(level(at, steps));
        }

        return steps;
    }

    /// <summary>The workflow <c>flow</c> whose steps are <paramref name="steps"/>, with <paramref name="keys"/> its own top-level keys after them, as the reader reads it.</summary>
    /// <param name="steps">The flow's steps.</param>
    /// <param name="keys">The workflow's other keys.</param>
    public static WorkflowDefinition Read(YamlSequenceNode steps, params (string Key, YamlNode Value)[] keys)
        => WorkflowFileParser.Read("workflows/flow/flow.yml", Map([("name", Text("flow")), ("steps", steps), .. keys]));

    /// <summary>The workflow <see cref="Read"/> reads, naming the test's advisor as a run's definition names one (<see cref="TestAdvice.Named(WorkflowDefinition)"/>): for a row that checks the definition itself.</summary>
    /// <param name="steps">The flow's steps.</param>
    /// <param name="keys">The workflow's other keys.</param>
    public static WorkflowDefinition Advised(YamlSequenceNode steps, params (string Key, YamlNode Value)[] keys) => TestAdvice.Named(Read(steps, keys));

    /// <summary>
    /// <paramref name="definition"/> with what a name is looked up in - the inputs and params of the run; each step of
    /// its top level with its members and the lists it gathers; the inputs, params and outputs of the workflow it uses - each
    /// read through a view that counts every read of it (<see cref="Work.Looked"/>): so a search of a whole list for each name
    /// counts as the work it is, however it is written.
    /// </summary>
    /// <param name="definition">A definition, as it was read.</param>
    public static WorkflowDefinition Looked(WorkflowDefinition definition)
        => definition with
        {
            Inputs = Work.Looked(definition.Inputs),
            Params = Work.Looked(definition.Params),
            Steps = Work.Looked(definition.Steps.Select(step => step with
            {
                Steps = Work.Looked(step.Steps),
                Gather = Work.Looked(step.Gather),
                Use = step.Use is { } use
                    ? use with { Inputs = Work.Looked(use.Inputs), Params = Work.Looked(use.Params), Outputs = Work.Looked(use.Outputs) }
                    : null,
            }).ToList()),
        };

    /// <summary>A recovery of one orient step, <c>diagnose</c>, that sends a step it put right back to run again and pauses where it fails: as a workflow's <c>recover</c> key holds it.</summary>
    public static (string Key, YamlNode Value) Recovery()
        => ("recover", Map(("onSuccess", Text("failed-step")), ("onFailure", Text("pause")), ("steps", List(Step("diagnose", "orient")))));
}
