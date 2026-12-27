using System.Text;
using DssHarness.Core.Agents;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Testing;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The run context of a reason step (<see cref="AgentStepRequest.RunContext"/>): the facts of the run no prompt holds and
/// every agent otherwise opens the configuration and the workflow's own files for - whether it may ask the person, the legs
/// the repository builds and tests on, where its anchor and arms registries are, that what binds the step is in its messages whole, and that a call's number says nothing to a reader.
/// The one owner of its words, which the shipped prompts name as "your run context". It is part of every first message, so
/// it says each fact once: what is alike in every leg on one line, and on a leg's own line only what tells it from another.
/// </summary>
public static class StepRunContext
{
    /// <summary>How a prompt names this part; a prompt that does may count on what <see cref="Of"/> says and nothing more.</summary>
    public const string Named = "your run context";

    /// <summary>The run context of a step.</summary>
    /// <param name="config">The configuration, as it stands when the step starts.</param>
    /// <param name="output">What the step's answer is held to; null where it is held to no schema.</param>
    /// <param name="definition">The workflow the run runs, whose steps say whether its arms are driven; null for a run of none that drives them.</param>
    /// <param name="empty">What is said of each submodule that is an empty directory in the step's tree; null or none where every one is there.</param>
    public static string Of(HarnessConfig config, AgentOutput? output, WorkflowDefinition? definition = null, IReadOnlyList<string>? empty = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        var said = new StringBuilder(Asking(output)).Append("\n\n").Append(Legs(config)).Append("\n\n").Append(Anchors(config.Anchors, definition)).Append("\n\n").Append(Arms(config, definition));

        if (empty is [_, ..])
        {
            said.Append("\n\nThese submodules are empty in your tree; the command is a person's to run, so say so where your answer rests on what one holds:")
                .AppendJoin(string.Empty, empty.Select(one => $"\n- {one}"));
        }

        return said.Append("\n\n").Append(
            $"Your instructions and these messages hold whole what binds this step, the schema of its answer among it: the workflow's own files under {HarnessLayout.WorkflowsDirectoryRelative} tell the other steps their work, and add nothing to yours. The number a call's answer begins with is asked for by name where it is wanted; whoever reads anything else you write has none of your calls, so say there what the call showed and never its number.").ToString();
    }

    /// <summary>
    /// Whether the step may ask the person, said in every case by what its answer's envelope offers
    /// (<see cref="AgentEnvelope.Offers"/>): a step told nothing records an assumption where a person would have answered.
    /// </summary>
    /// <param name="output">What the step's answer is held to; null where it is held to no schema.</param>
    private static string Asking(AgentOutput? output)
        => output is null ? "You may not ask the person: decide what is open yourself, and say in your answer what you took and why."
            : AgentEnvelope.Offers(output) ? $"You may ask the person, under {AgentEnvelope.Questions} in your answer: {ReportText.Counted(output.AskRounds!.Value, "round")} left."
            : $"You may not ask the person{(output.AskRounds is null ? string.Empty : " again")}: decide what is open yourself, and record each under {AgentEnvelope.Assumptions}.";

    /// <summary>The legs: what is alike in all of them once, then a line each of what differs.</summary>
    private static string Legs(HarnessConfig config)
    {
        var legs = LegSelection.Resolve(config, null).Legs;

        if (legs.Count == 0)
        {
            return $"{HarnessLayout.ConfigFileRelative} declares no leg, so this run builds and tests nothing.";
        }

        var facts = legs.Select(leg => FactsOf(config, leg.Leg)).ToList();
        var alike = Enumerable.Range(0, facts[0].Count).Where(at => legs.Count > 1 && facts.All(each => each[at] == facts[0][at])).ToHashSet();
        var said = new StringBuilder($"The legs this repository builds and tests on, as {HarnessLayout.ConfigFileRelative} declares them:");

        if (alike.Select(at => facts[0][at]).OfType<string>().ToList() is [_, ..] shared)
        {
            said.Append("\nEvery leg: ").AppendJoin(", ", shared);
        }

        foreach (var (leg, each) in legs.Zip(facts))
        {
            said.Append("\n- ").Append(leg.Name);

            if (each.Where((_, at) => !alike.Contains(at)).OfType<string>().ToList() is [_, ..] own)
            {
                said.Append(": ").AppendJoin(", ", own);
            }
        }

        return said.ToString();
    }

    /// <summary>What a leg builds and tests, a fact to a place, the same place in every leg; null where it has none there.</summary>
    private static List<string?> FactsOf(HarnessConfig config, LegConfig leg)
    {
        var project = VariantKey.ProjectFor(config, leg);
        var adapter = BuildAdapters.Find(project?.Type);
        var variant = VariantKey.For(config, leg, leg.Os);
        var tests = TestInvocationResolver.SettingsFor(config, leg, project) is { } settings ? TestInvocationResolver.InvocationFor(settings, leg.Os)?.Runner : null;

        return
        [
            project is null ? null : $"project {project.Name} ({project.Type})",
            $"{leg.Os} {leg.Processor}",
            leg.Emulator is { Length: > 0 } emulator ? $"emulated by {emulator}" : null,
            leg.Ssh is not null ? "over ssh" : leg.Wsl is not null ? "in WSL" : null,
            adapter?.BuildTypeOf(config, leg.Config) is { Length: > 0 } type ? $"config {leg.Config} ({type})" : $"config {leg.Config}",
            // A project type that picks its own compiler names no toolchain of the configuration's.
            variant.Buildable && variant.Toolchain != adapter?.Type ? $"toolchain {variant.Toolchain}" : null,
            adapter?.GeneratorOf(config, variant.Toolchain) is { Length: > 0 } generator ? $"generator {generator}" : null,
            leg.Sanitizer is { Length: > 0 } sanitizer ? $"sanitizer {sanitizer}" : null,
            tests is { Length: > 0 } ? $"tests by {tests}" : "no tests",
        ];
    }

    /// <summary>The anchor registry, by the rule the orient step tells a flow of one by: where it is and how the run's agents change it, or that there is none.</summary>
    private static string Anchors(AnchorSettings anchors, WorkflowDefinition? definition)
        => Core.Anchors.AnchorCitationService.RootsOf(anchors).Count == 0
            ? "This repository keeps no anchor registry of deferred work."
            : $"This repository keeps an anchor registry of deferred work: what is open in {anchors.PendingAnchorsPath}, what is closed in {anchors.DoneAnchorsPath}.{KeptIssueWords.Short(definition)}";

    /// <summary>
    /// The mutation arms: what an arm is and where they are kept, or that there are none and what the work says in an arm's
    /// place - what a planner, its auditor and a builder each read the whole help of <c>mutations</c> for.
    /// </summary>
    private static string Arms(HarnessConfig config, WorkflowDefinition? definition)
        => config.Mutations.Registry is not { Length: > 0 } registry
            ? "This repository keeps no mutation arms: plan none, and where a record asks for a class's arm, its why says the repository keeps none."
            : $"This repository keeps mutation arms in {registry}{(config.Mutations.TextDirectory is { Length: > 0 } texts ? $", the texts they cite in {texts}" : string.Empty)}: an arm is one edit that breaks a class at its home, with the test that must then fail; {(Drives(config, definition) ? "the run drives them itself" : "no step of this run drives them")}.";

    /// <summary>Whether the run drives the arms: a step of its definition sweeps them, on a leg the configuration declares.</summary>
    private static bool Drives(HarnessConfig config, WorkflowDefinition? definition)
        => config.Legs.Count > 0 && definition is not null && WorkflowFiles.Steps(definition).Any(entry => entry.Step.Type == "check-mutations");
}
