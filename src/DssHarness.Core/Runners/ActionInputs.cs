using System.Globalization;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runners;

/// <summary>
/// An action's inputs given their values, for the steps one run runs on one machine, with every input that could not be
/// given one it takes.
/// </summary>
public sealed record ResolvedInputs
{
    /// <summary>No input, as a runner of phases of its own, which runs no action, has none.</summary>
    public static ResolvedInputs None { get; } = new()
    {
        Action = new Dictionary<string, string>(StringComparer.Ordinal),
        Steps = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal),
    };

    /// <summary>The value of each input the action declares that has one, by name.</summary>
    public required IReadOnlyDictionary<string, string> Action { get; init; }

    /// <summary>Each step's own inputs that have a value, by step name; a step that declares none is absent.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Steps { get; init; }

    /// <summary>Each required input with no value, as a refusal names it: with its step, where it is a step's own.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>Each value its input's declaration refuses, as a refusal says it: the input, where the value came from, and why.</summary>
    public IReadOnlyList<string> Refused { get; init; } = [];
}

/// <summary>Who gave the values a run's inputs were given (<see cref="ActionInputs"/>), which says what each value may be.</summary>
public enum InputsGivenBy
{
    /// <summary>A person, with <c>run --input</c>: each value over what the runner's <c>.env</c> supplies and the input's default.</summary>
    Person,

    /// <summary>
    /// An agent's <c>run_runner</c> call: never a value over one the runner's <c>.env</c> or secrets supply, and never one
    /// that begins with <c>-</c>, which its program would read as an option, unless the input's own pattern takes it.
    /// </summary>
    Agent,
}

/// <summary>
/// How each giver gives an action's inputs their values, as every refusal that says it words it: a person with
/// <c>--input</c>, an agent's call in its <c>run_runner</c> call's inputs - the one owner of those words, so no refusal
/// tells an agent's call of an option it never types.
/// </summary>
internal static class InputsGiven
{
    /// <summary>The tool an agent's call runs a runner with, whose inputs give its values.</summary>
    private const string Tool = Agents.AgentLegCalls.RunRunnerToolName;

    /// <summary>Where a value <paramref name="by"/> gave came from, as a refusal says it: <c>given with --input</c>, or by an agent's call.</summary>
    /// <param name="by">Who gave it.</param>
    public static string Said(this InputsGivenBy by)
        => by == InputsGivenBy.Agent ? "given by an agent's call" : $"given with {CommandLineInputs.Option}";

    /// <summary>How <paramref name="by"/> gives an input a value, as a refusal says none was given: <c>with --input</c>, or in its call's inputs.</summary>
    /// <param name="by">Who gives the run its values.</param>
    public static string Way(this InputsGivenBy by)
        => by == InputsGivenBy.Agent ? $"in the {Tool} call's inputs" : $"with {CommandLineInputs.Option}";

    /// <summary>How <paramref name="by"/> gives <paramref name="name"/> a value, as a refusal offers it, a clause ready for "or in" to follow.</summary>
    /// <param name="by">Who gives the run its values.</param>
    /// <param name="name">The input.</param>
    public static string Offer(this InputsGivenBy by, string name)
        => by == InputsGivenBy.Agent ? $"in the {Tool} call's inputs, named '{name}'," : $"with {CommandLineInputs.Option} {name}=<value>";

    /// <summary>Why a runner a run check started is offered none of <paramref name="by"/>'s ways: what it gives reaches only the runner it names.</summary>
    /// <param name="by">Who gave the run that started the check its values.</param>
    public static string ReachesOnly(this InputsGivenBy by)
        => by == InputsGivenBy.Agent
            ? $"a {Tool} call's inputs reach only the runner it names"
            : $"{CommandLineInputs.Option} reaches only the runner the command line names";

    /// <summary>What names an input <paramref name="by"/> gave, with its verb, as a refusal of the name says it: <c>--input names</c>, or the call's inputs name.</summary>
    /// <param name="by">Who gave the values.</param>
    public static string Naming(this InputsGivenBy by)
        => by == InputsGivenBy.Agent ? $"the {Tool} call's inputs name" : $"{CommandLineInputs.Option} names";

    /// <summary>That what <paramref name="by"/> gives has nothing to give a value to, as a runner of phases, which declares no inputs, refuses it.</summary>
    /// <param name="by">Who gave the values.</param>
    public static string NothingToGive(this InputsGivenBy by)
        => by == InputsGivenBy.Agent
            ? $"the {Tool} call's inputs have nothing to give a value to"
            : $"{CommandLineInputs.Option} has nothing to give a value to";
}

/// <summary>
/// The one rule an action's inputs are given their values by - what <c>run --input</c> gave, else what the runner's
/// <c>.env</c> directory supplies under that name, else the input's own default - and held to what each declares: a
/// value when it is <c>required</c>, its <c>pattern</c>, and the items its <c>separator</c> parts. What an agent's call
/// gives (<see cref="InputsGivenBy.Agent"/>) is held to more: it never overrides a value the runner's <c>.env</c> or
/// secrets supply - the runner's own values, which may name where its work is sent - and never begins with <c>-</c>,
/// which the program it reaches would read as an option, unless the input's own pattern takes it.
/// </summary>
/// <remarks>
/// <para>
/// One owner, asked wherever the values are known, and always before a leg is admitted: by a run before any of its legs
/// is placed, synced, locked or admitted (<c>RunnerLegs</c>), from this machine's values for each leg it runs itself, and
/// again, with every other check its runner makes before its build, right before such a leg waits for its slot; by a
/// WSL distribution, from its own values, when the machine it runs on asks it before taking the leg's slot; by an ssh
/// host as its own run of the leg begins, before it admits the leg - so a run of a heavy runner is not refused only after
/// it waited for a slot of its machine; and by each leg as its runner starts (<see cref="RunnerRunService"/>), against the
/// values its own machine holds - the last line of defence, which no caller gets to assume another made. Resolved in two
/// places they drift, which is what shipped once: the load-time check knew the declared names while the expansion looked
/// somewhere else entirely, so a step naming a declared input passed the check, reached the program as the literal text
/// '{name}', and the leg reported passed.
/// </para>
/// <para>
/// Secrets are deliberately not a source. A value spliced into a command line reaches the process table, where anything
/// on the machine can read it; a secret reaches a step through the environment, which is what <c>.secrets</c> is for.
/// </para>
/// </remarks>
public static class ActionInputs
{
    /// <summary>
    /// The value of every input <paramref name="file"/> declares - the action's and each of its steps' own - with each
    /// required one that has none, and each value its declaration refuses.
    /// </summary>
    /// <param name="file">The action, holding only the steps one run runs on one machine.</param>
    /// <param name="given">What <c>run --input</c> gave, every name one the run's steps read.</param>
    /// <param name="values">
    /// What the runner's <c>.env</c> directory holds on the machine the steps run on, or <see langword="null"/> where they
    /// run on another machine, whose values are its own and not read here: then only what was given is resolved and held
    /// to its declaration - it is the value every machine uses - and an input given nothing is that machine's to resolve,
    /// a required one with none its to refuse.
    /// </param>
    /// <param name="givenBy">Who gave <paramref name="given"/>: a person, or an agent's call, whose values are held to more.</param>
    /// <param name="secretNames">
    /// The names the runner's secrets hold on the machine the steps run on, where <paramref name="values"/> is that
    /// machine's: an agent's call never gives an input so named. None where left out.
    /// </param>
    public static ResolvedInputs Resolve(
        ActionFile file,
        IReadOnlyDictionary<string, string> given,
        IReadOnlyDictionary<string, string>? values,
        InputsGivenBy givenBy = InputsGivenBy.Person,
        IReadOnlyCollection<string>? secretNames = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(given);

        var missing = new List<string>();
        var refused = new List<string>();
        var giver = new Giver(givenBy, secretNames ?? [], file);
        var action = Resolve(file.Inputs, given, values, giver, missing, refused, step: null);

        // Each step's own, by the same rule - only the steps this run runs are in the file by now, so a step left out
        // never refuses a run over an input nothing gave it.
        var steps = file.Steps
            .Where(step => step.Inputs.Count > 0)
            .ToDictionary(
                step => step.Name,
                step => Resolve(step.Inputs, given, values, giver, missing, refused, step.Name),
                StringComparer.Ordinal);

        return new ResolvedInputs { Action = action, Steps = steps, Missing = missing, Refused = refused };
    }

    /// <summary>Refuses a run in which an input is <see cref="ResolvedInputs.Missing"/> or <see cref="ResolvedInputs.Refused"/>.</summary>
    /// <param name="path">The action file, as the refusal names it.</param>
    /// <param name="valuesDirectory">Where the runner's plain values were read, as the refusal names it.</param>
    /// <param name="missing">Each required input with no value.</param>
    /// <param name="refused">Each value its input refuses.</param>
    /// <param name="redact">Masks any secret a value quoted in the refusal holds.</param>
    /// <param name="givenBy">
    /// Who gives the run its values, which says how a missing one is given: a person with <c>--input</c>, an agent's call
    /// in its <c>run_runner</c> call's inputs.
    /// </param>
    /// <exception cref="HarnessException">
    /// An input is missing or refused (<see cref="HarnessExit.UsageError"/>, as every value a run is given that the
    /// action cannot take is): every such input named in one refusal.
    /// </exception>
    public static void Require(
        string path,
        string valuesDirectory,
        IReadOnlyList<string> missing,
        IReadOnlyList<string> refused,
        Func<string, string> redact,
        InputsGivenBy givenBy)
    {
        ArgumentNullException.ThrowIfNull(missing);
        ArgumentNullException.ThrowIfNull(refused);
        ArgumentNullException.ThrowIfNull(redact);

        if (missing.Count == 0 && refused.Count == 0)
        {
            return;
        }

        var said = new List<string>();

        if (missing.Count > 0)
        {
            said.Add($"'{path}' requires input(s) {string.Join(", ", missing)}, and none was given "
                + $"{givenBy.Way()}, found in {valuesDirectory} or declared as a default, so its "
                + "steps would run with nothing where a value belongs.");
        }

        if (refused.Count > 0)
        {
            said.Add($"'{path}' declares what its inputs take, and this run's are not that: "
                + $"{redact(string.Join("; ", refused))}.");
        }

        throw new HarnessException(HarnessExit.UsageError, $"{string.Join(" ", said)} Nothing was run.");
    }

    /// <summary>
    /// Refuses a step that names, in a run line or its working directory, an input the file declares - the action's, or
    /// the step's own - to which this run gave no value, saying how it can have one.
    /// </summary>
    /// <param name="file">The steps one leg runs.</param>
    /// <param name="fillable">The names each step's lines can have filled in (<see cref="SuppliedTo"/>).</param>
    /// <param name="values">What the runner value directories hold, for what the refusal says of them.</param>
    /// <param name="valuesDirectory">Where the runner's plain values were read, as the refusal names it.</param>
    /// <param name="namedOnCommandLine">
    /// Whether the run names the runner - the command line, or an agent's <c>run_runner</c> call - and so reaches it with
    /// the values its giver gives.
    /// </param>
    /// <param name="givenBy">Who gives the run its values, which says how one is given: a person with <c>--input</c>, an agent's call in its <c>run_runner</c> call's inputs.</param>
    /// <exception cref="HarnessException">
    /// A step names a declared input this run gave no value (<see cref="HarnessExit.ConfigInvalid"/>: the file names, where
    /// it runs a program, an input it lets go without a value - neither required nor given a default).
    /// </exception>
    /// <remarks>
    /// Asked apart from the refusal of a name nothing can fill in, and before it: that check is given only the names that
    /// have a value, so such an input was refused as a name nothing here can fill in, and the names that refusal listed
    /// left it out, which read as an input nobody declared. Asked before the tool policy as well: a program written as such
    /// an input is judged there as the braces it was written as, and refused as a program nobody declared. Asked where the
    /// values are known, as the inputs are given them: by a run before any leg it runs is placed, by a WSL distribution
    /// before this machine admits its leg, by an ssh host before it admits its own, and by each leg's runner as it starts.
    /// </remarks>
    public static void RefuseUnvalued(
        ActionFile file,
        Func<ActionStep, IEnumerable<string>> fillable,
        ActionValues values,
        string valuesDirectory,
        bool namedOnCommandLine,
        InputsGivenBy givenBy)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(fillable);
        ArgumentNullException.ThrowIfNull(values);

        foreach (var step in file.Steps)
        {
            var unvalued = Unvalued(file, step, fillable(step));

            foreach (var (text, setting) in step.Written)
            {
                if (LegPathNames.NamesIn(text).FirstOrDefault(name => unvalued.Contains(name)) is { } name)
                {
                    var owner = step.Inputs.Any(input => input.Name == name) ? "the step's own input" : "an input of the action";

                    throw new HarnessException(
                        HarnessExit.ConfigInvalid,
                        $"{setting} names '{{{name}}}', {owner}, which has no value: {HowToGive(name, values, valuesDirectory, namedOnCommandLine, givenBy)}");
                }
            }
        }
    }

    /// <summary>
    /// The inputs <paramref name="step"/> may name - the action's, then its own - that this run gave no value: those
    /// <paramref name="fillable"/> leaves out.
    /// </summary>
    /// <param name="file">The steps one leg runs.</param>
    /// <param name="step">The step.</param>
    /// <param name="fillable">The names the step's lines can have filled in.</param>
    public static IReadOnlyList<string> Unvalued(ActionFile file, ActionStep step, IEnumerable<string> fillable)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(step);

        return [.. file.Inputs.Concat(step.Inputs).Select(input => input.Name).Except(fillable, StringComparer.Ordinal)];
    }

    /// <summary>
    /// What <paramref name="step"/>'s lines can have filled in: the runner's plain values, with the action's inputs and the
    /// step's own over them, as <paramref name="resolved"/> gave them their values.
    /// </summary>
    /// <param name="values">What the runner value directories hold.</param>
    /// <param name="resolved">The inputs, given their values by <see cref="Resolve(ActionFile, IReadOnlyDictionary{string, string}, IReadOnlyDictionary{string, string}, InputsGivenBy, IReadOnlyCollection{string})"/>.</param>
    /// <param name="step">The step.</param>
    public static IReadOnlyDictionary<string, string> SuppliedTo(ActionValues values, ResolvedInputs resolved, ActionStep step)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(step);

        return Supplied(values, ForStep(resolved.Action, resolved.Steps, step.Name));
    }

    /// <summary>
    /// The values a step's placeholders are filled from: the runner's own, and the inputs it can name over them. One map,
    /// because the check that refuses an unfillable name is given this same set: fed from two places they disagree, and a
    /// name the check accepted reached the program as literal text.
    /// </summary>
    /// <param name="values">What the runner value directories hold.</param>
    /// <param name="inputs">The inputs the step can name, already resolved.</param>
    public static IReadOnlyDictionary<string, string> Supplied(ActionValues values, IReadOnlyDictionary<string, string> inputs)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(inputs);

        if (inputs.Count == 0)
        {
            return values.Supplied;
        }

        var namable = new Dictionary<string, string>(values.Supplied, StringComparer.Ordinal);

        foreach (var (name, value) in inputs)
        {
            namable[name] = value;
        }

        return namable;
    }

    /// <summary>
    /// What the step <paramref name="stepName"/> can name: <paramref name="action"/>, with the step's own inputs over them;
    /// the action's alone for a step that declares none. The parser refuses a step input named like one of the action's,
    /// so neither ever hides the other.
    /// </summary>
    /// <param name="action">The action's inputs, resolved.</param>
    /// <param name="steps">Each step's own inputs, resolved, by step name.</param>
    /// <param name="stepName">The step.</param>
    public static IReadOnlyDictionary<string, string> ForStep(
        IReadOnlyDictionary<string, string> action,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> steps,
        string stepName)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(steps);

        if (!steps.TryGetValue(stepName, out var own) || own.Count == 0)
        {
            return action;
        }

        var merged = new Dictionary<string, string>(action, StringComparer.Ordinal);

        foreach (var (name, value) in own)
        {
            merged[name] = value;
        }

        return merged;
    }

    /// <summary>
    /// How the input <paramref name="name"/> can have a value on this run, as far as this run can say.
    /// </summary>
    /// <remarks>
    /// Said from what the run read rather than as one sentence for every run, since that sentence was wrong in each of
    /// these: a secret was offered the command line, where it would leak, and the plain values, which refuse a name the
    /// secrets hold; a runner a run check starts was offered <c>--input</c>, which reaches only the runner the command line
    /// names; a value written under another spelling was asked for where it already was; "the runner value directories"
    /// said neither which of the two, nor on which machine; and an agent's call was offered <c>--input</c>, which it never
    /// types - its giver says how it gives one (<see cref="InputsGiven.Offer"/>).
    /// </remarks>
    private static string HowToGive(string name, ActionValues values, string directory, bool namedOnCommandLine, InputsGivenBy givenBy)
    {
        if (values.SecretNames.FirstOrDefault(secret => string.Equals(secret, name, StringComparison.OrdinalIgnoreCase)) is { } secret)
        {
            return $"'{secret}' is one of the runner's secrets, and a secret never fills a run line, where the "
                + $"process table shows it to anything on the machine. Its step reads it from its environment, as {secret}.";
        }

        var ways = namedOnCommandLine
            ? $"give it one {givenBy.Offer(name)} or in {directory}, or declare a default for it."
            : $"give it one in {directory}, or declare a default for it. A run check started this runner, and {givenBy.ReachesOnly()}.";

        // Matched exactly, as a run line's names are, so a value written under another spelling is there and not read.
        return values.Values.Keys.FirstOrDefault(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) is { } spelled
            ? $"{ways} That directory holds '{spelled}', which is not '{name}' as written."
            : ways;
    }

    /// <summary>
    /// The value of every input in <paramref name="declared"/> that has one here, each value its declaration refuses added
    /// to <paramref name="refused"/> - and each an agent's call gave that it may not give (<see cref="Giver.Refusal"/>) -
    /// and each required one with none to <paramref name="missing"/> - named with its step, where it is one of a step's.
    /// </summary>
    private static IReadOnlyDictionary<string, string> Resolve(
        IEnumerable<ActionInput> declared,
        IReadOnlyDictionary<string, string> given,
        IReadOnlyDictionary<string, string>? values,
        Giver giver,
        List<string> missing,
        List<string> refused,
        string? step)
    {
        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var input in declared)
        {
            var named = $"input '{input.Name}'{(step is null ? string.Empty : $" of step '{step}'")}";

            if (given.TryGetValue(input.Name, out var asked) && giver.Refusal(input, asked, values) is { } kept)
            {
                refused.Add($"{named}, {giver.Said}, {kept}");
                continue;
            }

            var (value, from) = given.TryGetValue(input.Name, out var typed) ? (typed, giver.Said)
                : values is null ? (null, null)
                : values.TryGetValue(input.Name, out var supplied) ? (supplied, "from the runner's .env")
                : input.Default is { } fallback ? (fallback, "its default")
                : (null, null);

            if (value is null)
            {
                // Another machine's values are its own: an input given nothing is that machine's to resolve.
                if (input.Required && values is not null)
                {
                    missing.Add(step is null ? input.Name : $"{input.Name} (step '{step}')");
                }

                continue;
            }

            resolved[input.Name] = value;

            if (input.Refusal(value) is { } refusal)
            {
                refused.Add($"{named}, {from}, {refusal}");
            }
        }

        return resolved;
    }

    /// <summary>
    /// Who gave a run's values, and what the giver may not give: the one place an agent's values are held to more than a
    /// person's. How each gives a value is worded by <see cref="InputsGiven"/>.
    /// </summary>
    /// <param name="by">Who gave them.</param>
    /// <param name="secretNames">The names the runner's secrets hold on the machine the steps run on; none where its values are another machine's.</param>
    /// <param name="file">The steps one run runs on one machine, whose lines say where each value stands.</param>
    private sealed class Giver(InputsGivenBy by, IReadOnlyCollection<string> secretNames, ActionFile file)
    {
        /// <summary>
        /// Why an agent's value may not stand where each input stands in the steps' lines, by input (<see cref="Spliced"/>) -
        /// a step's own input named only in its own lines, every other name of it refused as no name it can fill: read once,
        /// when a value of an agent's first asks it.
        /// </summary>
        private ILookup<string, string>? _spliced;

        /// <summary>Where a given value came from, as a refusal says it.</summary>
        public string Said => by.Said();

        /// <summary>
        /// Why <paramref name="value"/>, given <paramref name="input"/>, is one this giver may not give, as what follows
        /// where it came from; null where it may - every value a person gives, whatever its declaration says of it then.
        /// An agent's call never overrides what the runner's <c>.env</c> supplies here - the match a value is supplied by,
        /// exact - or names one of its secrets - matched as the environment a secret is handed in may match it, whatever
        /// the case - never gives one that a step's line lets choose what runs: a shell's commands, an interpreter's
        /// code, or a word where a program, a script, a module, a package, what an interpreter installs or loads or where it
        /// takes it from, or a variable that chooses what runs goes, or one after a program another input's value names,
        /// or one in a line read by an option nothing reads, or where what it is to its program cannot be told
        /// (<see cref="Spliced"/>) - unless the input
        /// declares a pattern, the person's own word on what its value may be, and never one that begins with <c>-</c>,
        /// which its program would read as an option, unless the input's pattern takes it.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <param name="value">What the call gave it.</param>
        /// <param name="values">What the runner's <c>.env</c> supplies on the machine the steps run on, or null where that is another's.</param>
        public string? Refusal(ActionInput input, string value, IReadOnlyDictionary<string, string>? values)
        {
            if (by != InputsGivenBy.Agent)
            {
                return null;
            }

            if (values is not null && values.ContainsKey(input.Name))
            {
                return "is one the runner's .env supplies, which an agent's call never overrides: leave it out of the call";
            }

            if (secretNames.Any(secret => string.Equals(secret, input.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return "is named as one of the runner's secrets, which an agent's call never gives a value in place of: leave it out of the call";
            }

            _spliced ??= Spliced(file).ToLookup(spliced => spliced.Input, spliced => spliced.Why, StringComparer.Ordinal);

            if (input.Pattern is null && _spliced[input.Name].FirstOrDefault() is { } why)
            {
                return why;
            }

            return value.StartsWith('-') && (input.Pattern is null || input.Refusal(value) is not null)
                ? $"is '{value}', which begins with '-', so its program would read it as an option: an agent's call gives none unless the input's pattern takes it"
                : null;
        }
    }

    /// <summary>
    /// Each name a run line of <paramref name="file"/> holds where what runs would read it as what runs, with why - its step
    /// and its line named: in a script the line hands a shell - <c>sh -c</c>'s and the words after it, which the script may
    /// run, <c>bash -c</c>'s, <c>cmd /c</c>'s, <c>pwsh -Command</c>'s, <c>fish -c</c>'s, the command line ssh hands the
    /// remote shell - in the code it hands an interpreter on its command line - <c>python -c</c>'s, <c>node -e</c>'s,
    /// <c>perl -e</c>'s - or where it names what runs: the program a command runs, a shell's script file, a variable's name
    /// and the value of one that chooses what runs (<c>LD_LIBRARY_PATH</c>, <c>NODE_OPTIONS</c>), and the script, module,
    /// package, command, program or loader an interpreter or a package runner runs, installs or loads, or where it takes it
    /// from (<c>node x.js</c>, <c>python -m x</c>, <c>node -r x</c>, <c>npm install x</c>, <c>php -c x</c>, <c>npx x</c>),
    /// each the one table of them names: each the one owner of what a line hands on to run reads
    /// (<see cref="CommandAnalysis.Handed"/>), the first that holds a name saying why - and where what a word is to the
    /// program that reads it cannot be told (<see cref="HandedRun.Unread"/>), a variable of a program's own the table does not
    /// name, why not. And, after a program the line names by an input's value, each name in the words that program is
    /// handed, which it reads by a grammar of its own, unknown - or anywhere in a line that reading cannot read whole, where
    /// it may be any of these. A value there is spliced into the commands a shell runs or the code an interpreter runs, or
    /// chooses what runs, so what it holds is a command line or a program of its giver's.
    /// </summary>
    /// <param name="file">The steps one run runs on one machine.</param>
    /// <remarks>
    /// Each line is read with each name it holds put in place by the grammar every line is filled in by
    /// (<see cref="LegPathNames.Fill"/>) - a doubled brace one brace, a <c>${...}</c> as written - as a mark of its own
    /// (<see cref="Marks"/>), so the line is read as its own shape says, whatever value each name is given, and a script
    /// holding a name's mark holds the name. Each line read once, and each script it hands a shell searched once: linear in
    /// what the reading reads.
    /// </remarks>
    private static IEnumerable<(string Input, string Why)> Spliced(ActionFile file)
    {
        const string Unless = "an agent's call gives none there unless the input declares a pattern";

        foreach (var step in file.Steps)
        {
            // The names a value is given for - the action's inputs and the step's own - as against the names the tool fills.
            var valued = file.Inputs.Concat(step.Inputs).Select(input => input.Name).ToHashSet(StringComparer.Ordinal);

            foreach (var command in step.Commands)
            {
                var names = command.Arguments.SelectMany(LegPathNames.NamesIn).Distinct(StringComparer.Ordinal).ToList();

                if (names.Count == 0)
                {
                    continue;
                }

                var stem = Marks.Stem(command.Arguments);
                var filled = names.Select((name, at) => (name, at)).ToDictionary(named => named.name, named => Marks.Of(stem, named.at), StringComparer.Ordinal);
                var spliced = new HandedRun?[names.Count];
                var after = new int?[names.Count];
                string? unread = null;

                try
                {
                    foreach (var handed in CommandAnalysis.Handed([.. command.Arguments.Select(word => LegPathNames.Fill(word, filled, $"'{step.Name}' run line"))]))
                    {
                        int? program = null;

                        foreach (var at in Marks.In(handed.Text, stem, names.Count))
                        {
                            spliced[at] ??= handed;

                            if (program is null && valued.Contains(names[at]))
                            {
                                program = at;
                            }
                        }

                        // A program a value names reads the words after it by a grammar of its own, which nothing here knows.
                        if (program is not null)
                        {
                            foreach (var word in handed.After)
                            {
                                foreach (var at in Marks.In(word, stem, names.Count))
                                {
                                    after[at] ??= program;
                                }
                            }
                        }
                    }
                }
                catch (NotSupportedException exception)
                {
                    unread = Unmarked(exception.Message, names, filled);
                }

                for (var at = 0; at < names.Count; at++)
                {
                    if (unread is not null)
                    {
                        yield return (names[at], $"stands in '{command.Line}' of step '{step.Name}', which cannot be read whole - {unread} - so what the value would be read as cannot be told: {Unless}");
                    }
                    else if (spliced[at] is { Unread: { } why, Names: { } unreadNamed })
                    {
                        yield return (names[at], $"stands where step '{step.Name}' names {Unmarked(unreadNamed, names, filled)} in '{command.Line}', which cannot be read - {Unmarked(why, names, filled)} - so what the value would be read as cannot be told: {Unless}");
                    }
                    else if (spliced[at] is { Names: { } named })
                    {
                        yield return (names[at], $"stands where step '{step.Name}' names {Unmarked(named, names, filled)} in '{command.Line}', so the value would choose what runs: {Unless}");
                    }
                    else if (spliced[at] is { Interpreter: { } interpreter })
                    {
                        yield return (names[at], $"is spliced into the code step '{step.Name}' hands '{interpreter}' in '{command.Line}', where it is run as code, not read as a value: {Unless}");
                    }
                    else if (spliced[at] is not null)
                    {
                        yield return (names[at], $"is spliced into the script step '{step.Name}' hands a shell in '{command.Line}', where it is read as commands, not as a value: {Unless}");
                    }
                    else if (after[at] is { } program)
                    {
                        yield return (names[at], $"stands after '{{{names[program]}}}' in '{command.Line}' of step '{step.Name}', where the program that value names reads it by a grammar of its own, which cannot be told: {Unless}");
                    }
                }
            }
        }
    }

    /// <summary>
    /// <paramref name="text"/>, what the reading of a line says, with each mark it holds (<see cref="Marks"/>) said as the
    /// name it stands for, in braces: <c>{name}</c>.
    /// </summary>
    private static string Unmarked(string text, IReadOnlyList<string> names, IReadOnlyDictionary<string, string> filled)
        => names.Aggregate(text, (said, name) => said.Replace(filled[name], $"{{{name}}}", StringComparison.Ordinal));

    /// <summary>
    /// The word each name of a run line stands as while the line is read for where a shell reads it or an interpreter runs it
    /// (<see cref="Spliced"/>):
    /// its number between two of a stem - <c>harness_value</c> and one <c>x</c> more than any the line holds after it -
    /// which the line holds nowhere, and which no part of the line can make with a mark beside it, the stem beginning with
    /// no character it ends with. Letters, digits and <c>_</c>: no shell, cmd or PowerShell expands, splits or quotes one,
    /// and the <c>_</c> keeps one from being read as base64, as PowerShell's <c>-EncodedCommand</c> would decode it away.
    /// </summary>
    private static class Marks
    {
        /// <summary>What every stem begins with.</summary>
        private const string Start = "harness_value";

        /// <summary>The stem of <paramref name="words"/>' marks: <see cref="Start"/> and one <c>x</c> more than any of the words holds after it.</summary>
        /// <param name="words">The line's words.</param>
        public static string Stem(IEnumerable<string> words)
        {
            var longest = 0;

            foreach (var word in words)
            {
                for (var at = word.IndexOf(Start, StringComparison.Ordinal); at >= 0; at = word.IndexOf(Start, at + Start.Length, StringComparison.Ordinal))
                {
                    var end = at + Start.Length;

                    while (end < word.Length && word[end] == 'x')
                    {
                        end++;
                    }

                    longest = Math.Max(longest, end - at - Start.Length);
                }
            }

            return Start + new string('x', longest + 1);
        }

        /// <summary>The mark of the name numbered <paramref name="at"/>.</summary>
        /// <param name="stem">The line's stem.</param>
        /// <param name="at">The name's number.</param>
        public static string Of(string stem, int at) => $"{stem}{at.ToString(CultureInfo.InvariantCulture)}{stem}";

        /// <summary>The number of each name whose mark <paramref name="text"/> holds, searched once.</summary>
        /// <param name="text">A script the line hands a shell, or code it hands an interpreter.</param>
        /// <param name="stem">The line's stem.</param>
        /// <param name="count">How many names the line holds.</param>
        public static IEnumerable<int> In(string text, string stem, int count)
        {
            for (var at = text.IndexOf(stem, StringComparison.Ordinal); at >= 0; at = text.IndexOf(stem, at + stem.Length, StringComparison.Ordinal))
            {
                var digits = at + stem.Length;
                var end = digits;

                while (end < text.Length && char.IsAsciiDigit(text[end]))
                {
                    end++;
                }

                if (end > digits
                    && text.AsSpan(end).StartsWith(stem, StringComparison.Ordinal)
                    && int.TryParse(text.AsSpan(digits, end - digits), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                    && number < count)
                {
                    yield return number;
                }
            }
        }
    }
}
