using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Projects;

namespace DssHarness.Tests;

/// <summary>
/// The run context every reason step's first message holds: whether it may ask, the legs, the anchor registry, and that its
/// messages hold what binds it - the facts live runs showed every agent opening the configuration and the workflow's own
/// files for.
/// </summary>
public sealed class StepRunContextTests
{
    private const string Whole = "Your instructions and these messages hold whole what binds this step, the schema of its answer among it: the workflow's own files under .harness-config/workflows tell the other steps their work, and add nothing to yours. The number a call's answer begins with is asked for by name where it is wanted; whoever reads anything else you write has none of your calls, so say there what the call showed and never its number.";

    private const string NoArms = "This repository keeps no mutation arms: plan none, and where a record asks for a class's arm, its why says the repository keeps none.";

    private const string NoRegistry = "This repository keeps no anchor registry of deferred work.";

    /// <summary>What is alike in every leg is said once, and on a leg's own line only what tells it from another; the whole text, as a step is given it.</summary>
    [Fact]
    public void WhatIsAlikeInEveryLeg_IsSaidOnce_AndEachLegsLineHoldsOnlyWhatDiffers()
    {
        Assert.Equal(
            "You may ask the person, under questions in your answer: 2 round(s) left.\n\n"
                + "The legs this repository builds and tests on, as .harness-config/config.json declares them:\n"
                + "Every leg: project main (cmake), windows x86_64, toolchain msvc, generator Ninja, tests by ctest\n"
                + "- debug: config debug (Debug)\n"
                + "- release: config release (Release)\n\n"
                + NoRegistry + "\n\n" + NoArms + "\n\n" + Whole,
            StepRunContext.Of(Config(Leg("debug", "windows", "debug"), Leg("release", "windows", "release")), Output(2)));
    }

    /// <summary>
    /// Legs of several systems say on their own lines the system, where they run, the toolchain and the sanitizer; one leg
    /// alone has nothing to be alike with and says it all on its line; a repository with none is said to build nothing.
    /// </summary>
    [Fact]
    public void ALegsLine_SaysWhereItRunsAndWithWhat_AndNoLegIsSaidToo()
    {
        var several = StepRunContext.Of(
            Config(
                Leg("w", "windows", "debug"),
                new("l", new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Wsl = "a-distribution", Sanitizer = "asan" }),
                new("m", new LegConfig { Os = "macos", Processor = "arm64", Config = "release", Ssh = "a-host" })),
            Output(null));

        Assert.Contains(
            "declares them:\nEvery leg: project main (cmake), generator Ninja, tests by ctest\n"
                + "- w: windows x86_64, config debug (Debug), toolchain msvc\n"
                + "- l: linux arm64, in WSL, config debug (Debug), toolchain gcc, sanitizer asan\n"
                + "- m: macos arm64, over ssh, config release (Release), toolchain clang\n\n",
            several,
            StringComparison.Ordinal);

        // A host's own name is no fact a step needs.
        Assert.DoesNotContain("a-host", several, StringComparison.Ordinal);
        Assert.DoesNotContain("a-distribution", several, StringComparison.Ordinal);

        Assert.Contains(
            "declares them:\n- only: project main (cmake), windows x86_64, config debug (Debug), toolchain msvc, generator Ninja, tests by ctest\n\n",
            StepRunContext.Of(Config(Leg("only", "windows", "debug")), Output(null)),
            StringComparison.Ordinal);
        Assert.Contains("\n\n.harness-config/config.json declares no leg, so this run builds and tests nothing.\n\n", StepRunContext.Of(Config(), Output(null)), StringComparison.Ordinal);
    }

    /// <summary>
    /// A step is told whether it may ask in every case, never left to look for it: how often it still may, that it has asked
    /// as often as it may, that it may not and where its assumptions go - by what its answer's envelope offers.
    /// </summary>
    [Fact]
    public void WhetherItMayAsk_IsSaidInEveryCase()
    {
        static string First(AgentOutput? output) => StepRunContext.Of(Config(), output).Split("\n\n")[0];

        Assert.Equal("You may ask the person, under questions in your answer: 1 round(s) left.", First(Output(1)));
        Assert.Equal("You may not ask the person again: decide what is open yourself, and record each under assumptions.", First(Output(0)));
        Assert.Equal("You may not ask the person: decide what is open yourself, and record each under assumptions.", First(Output(null)));
        Assert.Equal("You may not ask the person: decide what is open yourself, and say in your answer what you took and why.", First(null));
    }

    /// <summary>A repository that keeps an anchor registry is told where it is; nothing is said of where a row is filed.</summary>
    [Fact]
    public void AnAnchorRegistry_IsNamedByItsFiles()
    {
        var config = Config();
        config.Anchors.CitationRoots.Add("src");

        Assert.Contains(
            "\n\nThis repository keeps an anchor registry of deferred work: what is open in .plans/_deferred-anchor-registry.md, what is closed in .plans/_deferred-anchor-registry-done.md.\n\n",
            StepRunContext.Of(config, null),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A step given none of the tools that change the issues kept for later is told how they are changed: in its run context
    /// that no agent edits the registry's files, where a step of the run files issues at all; and by orient's issueTools,
    /// which the planner's prompt and its auditor's give, which steps do it and each tool in the registry's own words, with
    /// every field it takes and those it must have. Red where neither is said: a planner spent three quarters of what it read,
    /// and its auditor over half, on the help and the workflow's files to learn it, and planned an id the tool does not take.
    /// </summary>
    [Fact]
    public void HowTheIssuesKeptForLaterAreChanged_IsSaidToTheStepsThatPlanIt()
    {
        const string Short = "-done.md. No agent edits those files: the agent whose work leaves or finishes an issue files, adds to or closes it with tools of its own, and that goes in as its work is folded.\n\n";
        var shipped = WorkflowTemplates.ShippedDefinition();
        var none = new WorkflowDefinition("flow", new Dictionary<string, FlowAnswer>(), [], [], [], [new WorkflowStep { Name = "one", Type = "reason" }], "flow.yml");
        var config = Config();

        Assert.DoesNotContain("No agent edits", StepRunContext.Of(config, null, shipped), StringComparison.Ordinal);
        Assert.Equal("This repository keeps no issues for later, and no step of this run is given a tool that files one.", KeptIssueWords.Whole(config, shipped));

        config.Anchors.CitationRoots.Add("src");

        Assert.Contains(Short, StepRunContext.Of(config, null, shipped), StringComparison.Ordinal);
        Assert.DoesNotContain("No agent edits", StepRunContext.Of(config, null, none), StringComparison.Ordinal);
        Assert.Equal("This repository keeps issues for later in its anchor registry, and no step of this run is given the tools that change them.", KeptIssueWords.Whole(config, none));

        var whole = KeptIssueWords.Whole(config, shipped);
        var lines = whole.Split('\n');

        Assert.Contains("what they change goes in as their work is folded: implement, redo, undo, deferrals. So", whole, StringComparison.Ordinal);
        Assert.Equal(["file_issue", "amend_issue", "close_issue"], AgentTools.KeptIssueTools.Select(tool => tool.Name));
        Assert.Equal(1 + AgentTools.KeptIssueTools.Count, lines.Length);

        foreach (var (tool, line) in AgentTools.KeptIssueTools.Zip(lines.Skip(1)))
        {
            var schema = JsonNode.Parse(tool.Schema)!;
            var parts = line.Split(" It has to be given ")[1].Split(". Where there is something to say, it takes ");

            Assert.StartsWith($"- `{tool.Name}`: {tool.Description} It has to be given ", line, StringComparison.Ordinal);
            Assert.All(schema["properties"]!.AsObject(), field => Assert.Contains(field.Key, parts[schema["required"]!.AsArray().Any(must => (string?)must == field.Key) ? 0 : 1], StringComparison.Ordinal));
        }

        Assert.Contains("priority (P0, P1, P2, P3, P4, P5)", lines[1], StringComparison.Ordinal);
        Assert.All(["prompts/plan.md", "prompts/plan-audit.md"], prompt => Assert.Contains("\n\n{orient.issueTools}\n\n", WorkflowTemplates.TextOf(prompt)!, StringComparison.Ordinal));
    }

    /// <summary>
    /// A repository that keeps mutation arms is told where and what an arm is; one that keeps none is told what its work says
    /// in an arm's place. Red where neither is said: a planner read the whole help of mutations to learn it.
    /// </summary>
    [Fact]
    public void MutationArms_AreNamedByTheirRegistry_OrSaidToBeNone()
    {
        var armed = new HarnessConfig { Mutations = new MutationSettings { Registry = "tests/arms.txt", TextDirectory = "tests/arms" } };
        const string Kept = "\n\nThis repository keeps mutation arms in tests/arms.txt, the texts they cite in tests/arms: an arm is one edit that breaks a class at its home, with the test that must then fail; ";
        static WorkflowDefinition Flow(string type) => new("flow", new Dictionary<string, FlowAnswer>(), [], [], [], [new WorkflowStep { Name = "outer", Steps = [new WorkflowStep { Name = "one", Type = type }] }], "flow.yml");

        // Said to be driven only where a step of the run's definition sweeps them on a leg there is.
        Assert.Contains($"{Kept}no step of this run drives them.\n\n", StepRunContext.Of(armed, null, Flow("check-mutations")), StringComparison.Ordinal);
        armed.Legs["w"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug" };
        Assert.Contains($"{Kept}no step of this run drives them.\n\n", StepRunContext.Of(armed, null, Flow("test")), StringComparison.Ordinal);

        Assert.Contains(
            $"{Kept}the run drives them itself.\n\n",
            StepRunContext.Of(armed, null, Flow("check-mutations")),
            StringComparison.Ordinal);
        Assert.Contains($"\n\n{NoArms}\n\n", StepRunContext.Of(Config(), null), StringComparison.Ordinal);
    }

    /// <summary>
    /// What every message pays for the block, in characters, of one leg, two and six: it grows by a leg's own line alone, not
    /// by what the legs share.
    /// </summary>
    [Fact]
    public void WhatTheBlockCosts_GrowsByALegsOwnLineAlone()
    {
        static int Of(int legs) => StepRunContext.Of(
            Config([.. Enumerable.Range(1, legs).Select(at => Leg($"windows-x86_64-debug{at}", "windows", at % 2 == 0 ? "release" : "debug"))]),
            Output(2)).Length;

        var line = "\n- windows-x86_64-debug1: config debug (Debug)".Length + "\n- windows-x86_64-debug2: config release (Release)".Length;

        Assert.Equal(2 * line, Of(6) - Of(2));
        TestContext.Current.SendDiagnosticMessage($"run context, characters: 1 leg {Of(1)}, 2 legs {Of(2)}, 6 legs {Of(6)}");
        Assert.InRange(Of(6), 1, 1200);
    }

    /// <summary>
    /// No shipped prompt or agent file names a fact as the run context's that the run context does not hold: every sentence
    /// that names it claims one of the facts listed here, and each is in the run context of every kind of step - one that may
    /// ask, one that asked out, one that may not, one with no schema. A sentence with a new claim is red until the engine
    /// says that fact and it is listed: an agent sent to a part its message does not hold searches the repository for it.
    /// </summary>
    [Fact]
    public void NoShippedPrompt_NamesAFactTheRunContextDoesNotHold()
    {
        var facts = new Dictionary<string, string>(StringComparer.Ordinal) { ["your run context says whether you may ask the person"] = " ask the person" };
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new List<string>();

        foreach (var file in WorkflowTemplates.Files.Where(file => file.EndsWith(".md", StringComparison.Ordinal)))
        {
            foreach (var sentence in Regex.Split(Prose.Words(WorkflowTemplates.TextOf(file)!), @"(?<=[.:;])\s").Where(each => each.Contains("run context", StringComparison.OrdinalIgnoreCase)))
            {
                if (facts.Keys.FirstOrDefault(fact => sentence.Contains(fact, StringComparison.OrdinalIgnoreCase)) is { } fact)
                {
                    claimed.Add(fact);
                }
                else
                {
                    unknown.Add($"{file}: {sentence}");
                }
            }
        }

        Assert.Empty(unknown);
        Assert.Equal(facts.Keys.Order(StringComparer.Ordinal), claimed.Order(StringComparer.Ordinal));

        foreach (var output in new[] { Output(2), Output(0), Output(null), null })
        {
            Assert.All(facts.Values, said => Assert.Contains(said, StepRunContext.Of(Config(), output), StringComparison.Ordinal));
        }
    }

    private static AgentOutput Output(int? askRounds) => new("answer", """{"type":"object"}""", AskRounds: askRounds);

    private static KeyValuePair<string, LegConfig> Leg(string name, string os, string config)
        => new(name, new LegConfig { Os = os, Processor = "x86_64", Config = config });

    /// <summary>A CMake project as init seeds it, with these legs alone.</summary>
    private static HarnessConfig Config(params KeyValuePair<string, LegConfig>[] legs)
    {
        var config = DefaultConfigFactory.Create([new DetectedProject("cmake", ".", "CMakeLists.txt")], "windows", "x86_64");

        config.Legs.Clear();

        foreach (var (name, leg) in legs)
        {
            config.Legs[name] = leg;
        }

        return config;
    }
}
