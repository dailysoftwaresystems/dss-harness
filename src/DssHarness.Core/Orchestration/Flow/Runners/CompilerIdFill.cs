using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A leg CMake configured with another compiler than its toolchain's <c>compilerId</c> declares is red, and built nothing:
/// the declaration and the machine differ, which no change of the code mends. A person is asked, shown what CMake found:
/// <c>yes</c> declares it, written into config.json and committed alone (<see cref="ConfigCommit"/>), and the step runs
/// again. It loosens a guard a person wrote, so no model decides it, and the engine recommends the toolchain put right first.
/// </summary>
/// <param name="commit">Writes and commits it.</param>
/// <param name="configs">Reads the configuration.</param>
/// <param name="fileSystem">Reads the step's ledger.</param>
internal sealed class CompilerIdFill(ConfigCommit commit, IConfigStore configs, IFileSystem fileSystem)
{
    /// <summary>One difference: the leg that met it, its toolchain, and what each side says.</summary>
    private sealed record Met(string Leg, string Toolchain, CompilerContradiction Difference);

    /// <summary>
    /// The legs of <paramref name="lines"/> red for the difference alone: CMake named another compiler than the
    /// configuration their tree holds declares, and no phase of theirs failed, for none built.
    /// </summary>
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="tree">The tree the legs worked in.</param>
    /// <param name="lines">Each line of the step's legs.</param>
    public IReadOnlySet<string> LegsOf(HarnessContext context, string tree, IReadOnlyList<LedgerLine> lines)
    {
        if (!lines.Any(Red))
        {
            return new HashSet<string>();
        }

        // An agent's tree has the configuration of the commit it was made from, which its legs are held to.
        var own = Path.Combine(tree, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var config = context.Config;

        if (own != context.Layout.ConfigFile && fileSystem.IsFileOrUnlooked(own))
        {
            try
            {
                config = configs.Load(own);
            }
            catch (ConfigException)
            {
                return new HashSet<string>();
            }
        }

        return MetBy(config, lines).Select(met => met.Leg).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The question a step of the main checkout asks whose legs met the difference.</summary>
    /// <param name="run">The step.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="lines">Each line of the step's legs.</param>
    public static FlowStepResult Asked(FlowStepRun run, HarnessContext context, IReadOnlyList<LedgerLine> lines)
        => Asks(run, MetBy(context.Config, lines), problem: null);

    /// <summary>
    /// Takes the answer <c>yes</c> a person gave the step's question, by the ledger its attempt kept and config.json as it
    /// stands. Null where there is no such answer, and the step's legs run.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="place">The run.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="cancellationToken">Stops the wait for the main tree's lock.</param>
    public async Task<FlowStepResult?> AnsweredAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, CancellationToken cancellationToken)
    {
        if (run.Answers.LastOrDefault() is not { Kind: FlowQuestions.CompilerId, Answer: FlowQuestions.Yes } answer || answer.Attempt != run.Attempt)
        {
            return null;
        }

        var ledger = LegStepRunner.LedgerOf(fileSystem, layout, run.Instance, run.WorksIn);
        IReadOnlyList<LedgerLine> lines;

        try
        {
            lines = fileSystem.IsFileOrUnlooked(ledger) ? LedgerDocument.Read(fileSystem.ReadAllText(ledger))?.Report(said => said, durationWarningFactor: 0).Lines ?? [] : [];
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread) || unread is JsonException or InvalidOperationException)
        {
            // What was shown cannot be told any more: the legs run, and the question is asked anew of what they meet.
            return null;
        }

        var met = MetBy(context.Config, lines);

        if (met.Count == 0)
        {
            // Declared so since, or taken by this answer before a crash cut the step off: the legs run on what is there.
            return null;
        }

        if (Disagreeing(met))
        {
            return Asks(run, met, problem: null);
        }

        var values = met.DistinctBy(each => (each.Toolchain, each.Difference.Language)).ToList();
        var edit = new ConfigEdit(
            $"what CMake found as compilerId: {string.Join("; ", values.Select(each => $"toolchain '{each.Toolchain}' {each.Difference.Language}: {each.Difference.Found.Id}, not {each.Difference.Declared}"))}",
            (file, _) => values.Aggregate(file, (text, each) => ConfigText.With(
                text,
                [new("toolchains"), new(each.Toolchain), new("compilerId"), new(each.Difference.Language)],
                JsonValue.Create(each.Difference.Found.Id))),
            $"Declare the compiler CMake finds as compilerId\n\n{string.Concat(values.Select(each => $"- {each.Toolchain}, {each.Difference.Language}: {Said(each.Difference.Found)}, where {each.Difference.Declared} was declared\n"))}\n"
                + $"Step '{run.Spelling}' of run '{place.Run}' met the difference, and a person took what CMake found ({answer.Question}).\n",
            FlowQuestions.Yes);
        var (said, refused) = await commit.WrittenAsync(run, place, context, layout, edit, cancellationToken).ConfigureAwait(false);

        return refused is not null
            ? Asks(run, met, refused)
            : new FlowStepResult { Asked = null, Passed = false, Exit = Verdicts.ExitCodeFor(LegVerdict.Failed), Again = $"{said}; the step runs again" };
    }

    private static bool Red(LedgerLine line) => line is { Verdict: LegVerdict.Failed, TailPhase: null, Compilers.Count: > 0 };

    private static List<Met> MetBy(HarnessConfig config, IReadOnlyList<LedgerLine> lines)
        => [.. lines.Where(Red).SelectMany(line =>
            config.Legs.TryGetValue(line.Leg, out var leg) && VariantKey.For(config, leg, leg.Os).Toolchain is var toolchain
                ? CompilerFacts.Contradictions(config, toolchain, line.Compilers).Select(difference => new Met(line.Leg, toolchain, difference))
                : [])];

    /// <summary>Whether two legs of one toolchain met different compilers for one language, which no one declaration holds.</summary>
    private static bool Disagreeing(IReadOnlyList<Met> met)
        => met.GroupBy(each => (each.Toolchain, each.Difference.Language)).Any(of => of.Select(each => each.Difference.Found.Id).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any());

    private static string Said(CompilerFact found) => found.Version.Length > 0 ? $"{found.Id} {found.Version}" : found.Id;

    private static FlowStepResult Asks(FlowStepRun run, IReadOnlyList<Met> met, string? problem)
    {
        var disagreeing = Disagreeing(met);

        // Where no one declaration holds them there is nothing to say yes to: the step runs again once it is put right.
        IReadOnlyList<string> options = disagreeing ? ["retry", "abort"] : FlowQuestions.OptionsOf(FlowQuestions.CompilerId, run.Step);
        var said = (problem is null ? string.Empty : $"{ReportText.Sentence(problem)}\n")
            + $"'{run.Spelling}': CMake configured a build with another compiler than its toolchain's compilerId declares, so nothing was built: "
            + ReportText.Sentence(string.Join("; ", met.Select(each => $"toolchain '{each.Toolchain}' declares {each.Difference.Language} as {each.Difference.Declared}, and CMake found {Said(each.Difference.Found)} (leg '{each.Leg}')")))
            + $" To keep the declaration, name the compiler it means under the toolchain's env or cacheVars, commit it, and answer {(disagreeing ? "retry" : FlowQuestions.No)}. "
            + (disagreeing
                ? "One toolchain's legs found different compilers, so no one declaration holds them: give each its own toolchain."
                : "To declare what CMake found, answer yes: it is written into config.json and committed alone.");

        return new() { Asked = new FlowQuestion(FlowQuestions.CompilerId, FlowQuestions.CompilerId, run.Instance, said, options), Passed = false, Exit = Verdicts.ExitCodeFor(LegVerdict.Failed) };
    }
}
