using DssHarness.Core.Configuration;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>
/// The keys help lists are the keys the files take: a runner's read from the contract config.json is
/// read with, an action file's from the list its parser reads, each saying what it does.
/// </summary>
public sealed class ConfigKeysTests
{
    /// <summary>Every key a runner takes, and every key an action file takes, says what it does.</summary>
    [Fact]
    public void EveryKey_SaysWhatItDoes()
    {
        var unexplained = Flattened(ConfigKeys.Of<RunnerConfig>(), "predefinedRunners.<name>")
            .Concat(Flattened(ActionFileKeys.File, "action file"))
            .Where(key => string.IsNullOrWhiteSpace(key.Key.Meaning))
            .Select(key => key.Path)
            .ToList();

        Assert.Empty(unexplained);
    }

    /// <summary>
    /// A runner's keys are the ones config.json reads it with, spelled as the file spells them, each
    /// nested section's with its own, and required exactly where the file must name them.
    /// </summary>
    [Fact]
    public void ARunnersKeys_AreTheOnesTheFileIsReadWith()
    {
        var runner = ConfigKeys.Of<RunnerConfig>();

        Assert.Equal(
            ["description", "legs", "matchers", "writesTree", "phases", "action", "steps", "requireBuild", "heavy", "stallSeconds", "expectedExceptions", "cleanDirectories", "env", "setUp"],
            KeyDescription.Names(runner));
        Assert.DoesNotContain(runner, key => key.Required);

        var expected = Section(runner, "expectedExceptions");
        Assert.Equal(
            ["exceptionType", "messages", "message", "earnedOn", "earnedAt", "mechanism", "anchor"],
            expected.Where(key => key.Required).Select(key => key.Name));

        var checks = Section(expected, "runChecks");
        Assert.Equal(["predefinedRunner", "expects", "minStepsInFailureWindow", "minStepSeconds"], KeyDescription.Names(checks));
        Assert.Equal(["sameException", "success", "resultCode", "message"], KeyDescription.Names(Section(checks, "expects")));
    }

    /// <summary>
    /// A set-up takes its up and its down commands, both required: one without the other would bring up what nothing
    /// brings down, or bring down what nothing brought up. Its inputs are optional, each with a default and what it is
    /// for, neither required. A command written in a phase's shape takes a phase's command, workingDirectory and env, the
    /// command alone required and said as a phase's is. Every key is explained.
    /// </summary>
    [Fact]
    public void ASetUpsKeys_AreUpAndDown_BothRequired_ItsInputs_AndWhoSharesIt_EachExplained()
    {
        var setUp = ConfigKeys.Of<SetUpConfig>();
        var input = Section(setUp, "inputs");
        var command = ConfigKeys.Of<SetUpCommand>();

        Assert.Equal(["up", "down", "inputs", "shared"], KeyDescription.Names(setUp));
        Assert.Equal(["up", "down"], setUp.Where(key => key.Required).Select(key => key.Name));
        Assert.Equal(["default", "description"], KeyDescription.Names(input));
        Assert.DoesNotContain(input, key => key.Required);
        Assert.Equal(["command", "workingDirectory", "env"], KeyDescription.Names(command));
        Assert.Equal(["command"], command.Where(key => key.Required).Select(key => key.Name));
        Assert.Equal(
            Section(ConfigKeys.Of<RunnerConfig>(), "phases").Single(key => key.Name == "command").Meaning,
            command.Single(key => key.Name == "command").Meaning);
        Assert.All(
            setUp.Concat(input).Concat(command),
            key => Assert.False(string.IsNullOrWhiteSpace(key.Meaning), $"{key.Name} says nothing of what it does"));
    }

    /// <summary>
    /// A phase takes stepName, and neither outputs nor persist, for the reason
    /// <see cref="RunnerPhase.Outputs"/> gives.
    /// </summary>
    [Fact]
    public void APhasesKeys_HoldStepName_AndNeitherOutputsNorPersist()
    {
        var phase = Section(ConfigKeys.Of<RunnerConfig>(), "phases");

        Assert.Equal(
            ["name", "command", "workingDirectory", "env", "successPattern", "stallSeconds", "continueOnError", "watchContention", "requireInputsUnmoved", "stepName"],
            KeyDescription.Names(phase));
        Assert.Equal(["name", "command"], phase.Where(key => key.Required).Select(key => key.Name));
    }

    /// <summary>
    /// A key a step shares with a phase, where it means the same on both, says what the phase's says:
    /// one sentence for one rule, read from the phase's own key.
    /// </summary>
    [Fact]
    public void AKeyMeaningTheSameOnAStepAndAPhase_SaysWhatThePhasesSays()
    {
        var phase = ConfigKeys.Of<RunnerPhase>();

        foreach (var name in new[] { "env", "stallSeconds", "continueOnError", "watchContention", "requireInputsUnmoved" })
        {
            Assert.Equal(
                Assert.Single(phase, key => key.Name == name).Meaning,
                Assert.Single(ActionFileKeys.Step, key => key.Name == name).Meaning);
        }
    }

    /// <summary>
    /// An action file's inputs, and a step's own, take the keys one declared input takes; its steps
    /// take a step's keys; and a step's name and the file's steps are the ones it is refused without.
    /// </summary>
    [Fact]
    public void AnActionFilesSections_TakeTheirOwnKeys()
    {
        Assert.Equal(Listed(ActionFileKeys.Input), Listed(Section(ActionFileKeys.File, "inputs")));
        Assert.Equal(Listed(ActionFileKeys.Step), Listed(Section(ActionFileKeys.File, "steps")));
        Assert.Equal(Listed(ActionFileKeys.Input), Listed(Section(ActionFileKeys.Step, "inputs")));
        Assert.Equal(["steps"], ActionFileKeys.File.Where(key => key.Required).Select(key => key.Name));
        Assert.Equal(["name"], ActionFileKeys.Step.Where(key => key.Required).Select(key => key.Name));
    }

    /// <summary>
    /// What only a run block reads is a step's own keys, and what a step that performs a predefined
    /// action reads is what is left: its name, its action, the ref it checks out, the systems it runs
    /// on and the steps it needs, beside the run block and manual that the parser refuses there by
    /// rules of their own.
    /// </summary>
    [Fact]
    public void WhatOnlyARunBlockReads_IsAStepsOwn_AndLeavesWhatAPredefinedActionReads()
    {
        var runBlock = KeyDescription.Names(ActionFileKeys.RunBlock);

        Assert.All(runBlock, key => Assert.Contains(key, KeyDescription.Names(ActionFileKeys.Step)));
        Assert.Equal(
            ["name", "uses", "ref", "run", "runOn", "manual", "needs"],
            KeyDescription.Names(ActionFileKeys.Step).Except(runBlock, StringComparer.Ordinal));
    }

    /// <summary>Each key as help lists it: its name, what it does and whether the file must name it.</summary>
    private static IEnumerable<(string Name, string Meaning, bool Required)> Listed(IReadOnlyList<KeyDescription> keys)
        => keys.Select(key => (key.Name, key.Meaning, key.Required));

    private static IReadOnlyList<KeyDescription> Section(IReadOnlyList<KeyDescription> keys, string name)
        => Assert.Single(keys, key => key.Name == name).Keys;

    private static IEnumerable<(KeyDescription Key, string Path)> Flattened(IReadOnlyList<KeyDescription> keys, string path)
        => keys.SelectMany(key => Flattened(key.Keys, $"{path}.{key.Name}").Prepend((key, $"{path}.{key.Name}")));
}
