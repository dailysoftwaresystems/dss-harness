using DssHarness.Core.Configuration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Runners;

/// <summary>
/// Every key an action file takes, with what each does: the parser reads exactly these, and
/// <c>help runners</c> lists them.
/// </summary>
/// <remarks>
/// One list for both, so a key cannot be read without being listed, nor listed without being read:
/// the parser refuses a key missing from here before it looks at it, and a key here that it has no
/// reader for is a defect it reports as one. A key a step shares with a runner's phase, where it
/// means the same on both, says what the phase's says, read from the phase's own key.
/// </remarks>
public static class ActionFileKeys
{
    /// <summary>What one declared input takes, an action's or a step's.</summary>
    public static IReadOnlyList<KeyDescription> Input { get; } =
    [
        new("kind", $"what its value is, of {string.Join(", ", InputKinds.All)}; an agent's call gives a value only to an input that declares one"),
        new("items", $"a list's kind of item, of {string.Join(", ", InputKinds.ItemKinds)}"),
        new("values", "the values a choice takes, matched exactly"),
        new("minimum", "the least whole number an integer takes"),
        new("maximum", "the greatest whole number an integer takes"),
        new("whenTrue", $"the word a boolean fills a run line's word with when {InputKinds.True}; empty, none (default {InputKinds.True})"),
        new("whenFalse", $"the word a boolean fills a run line's word with when {InputKinds.False}; empty, none (default {InputKinds.False})"),
        new("access", $"what a path is to the agent that gives it, {ReportText.Listed(InputKinds.Accesses, "or")}, as its policy decides the place (default {InputKinds.Spell(PathAccess.Read)})"),
        new("exists", "a path names a file or a directory the tree holds"),
        new("default", $"its value when neither {CommandLineInputs.Option} nor the runner's .env gives one"),
        new("required", "refuse a run that gives it no value"),
        new("description", "what the value is for"),
        new("pattern", "a .NET regular expression its whole value must match"),
        new("separator", "the text between the items of a value of no kind, which minItems and maxItems count"),
        new("minItems", "the fewest items its value may hold: a list's, or those separator parts"),
        new("maxItems", "the most items its value may hold: a list's, or those separator parts"),
    ];

    /// <summary>
    /// What only a step that runs a program takes: what its <c>run</c> block reads, and whether that work is heavy. A
    /// step that performs a predefined action runs no program, so nothing would read any of these, and it is refused
    /// with them.
    /// </summary>
    public static IReadOnlyList<KeyDescription> RunBlock { get; } =
    [
        new("workingDirectory", "where it runs, under workingDirectoryRoot; absent, that root"),
        new("workingDirectoryRoot", $"what workingDirectory starts from: {string.Join(", ", WorkingDirectoryRoots.All)}"),
        Phase("env"),
        new("successPattern", "what its last run line must print, besides exiting 0"),
        Phase("stallSeconds"),
        Phase("continueOnError"),
        Phase("watchContention"),
        Phase("requireInputsUnmoved"),
        new("outputs", "what it writes, relative to its build directory, {stepBuild}"),
        new("persist", "keep its outputs when the action finishes"),
        new("heavy", "a run that runs it takes a heavy-leg slot ('help admission'), whatever its runner says"),
        new("inputs", "values this step alone reads, declared as the action's are") { Keys = Input },
    ];

    /// <summary>What one step takes: what any step does, then what only a <c>run</c> block reads.</summary>
    public static IReadOnlyList<KeyDescription> Step { get; } =
    [
        new("name", "names its log file and its build directory, {stepBuild}") { Required = true },
        new("uses", $"{ReportText.Listed(PredefinedActions.All, "or")}, in place of run"),
        new("ref", $"the commit or branch {PredefinedActions.Checkout} confirms the tree is at"),
        new("run", "its commands, run in turn: a list of them, each a list of words - its program, then its arguments; no shell"),
        new("runOn", $"the systems it runs on, of {string.Join(", ", PlatformNames.OperatingSystems)}; absent, all"),
        new("manual", "run only where a run names it"),
        new("needs", "steps declared before it that run first whenever it does"),
        .. RunBlock,
    ];

    /// <summary>What the file itself takes.</summary>
    public static IReadOnlyList<KeyDescription> File { get; } =
    [
        new("name", "what the action is called"),
        new("description", "what it does"),
        new("inputs", "values its steps read, each by name") { Keys = Input },
        new("steps", "what it runs, in order") { Required = true, Keys = Step },
    ];

    private static KeyDescription Phase(string name) => ConfigKeys.Of<RunnerPhase>().Single(key => key.Name == name);
}
