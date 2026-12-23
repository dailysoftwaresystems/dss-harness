using DssHarness.Core.Hosts;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runners;

/// <summary>
/// The values <c>run --input name=value</c> gives an action's inputs: over what the runner value
/// directories hold and each input's own default, for this run alone.
/// </summary>
/// <remarks>
/// A value on a command line is a plain one. It reaches the process table and the shell's history,
/// so a secret still belongs in <c>.secrets</c>, which reaches a step through its environment and is
/// never printed.
/// </remarks>
public static class CommandLineInputs
{
    /// <summary>The option that gives one input its value.</summary>
    public const string Option = "--input";

    /// <summary>
    /// The hidden option that says the values <see cref="Option"/> gives are an agent's call's (<see cref="InputsGivenBy.Agent"/>):
    /// given by the machine that dispatched an agent's run to the machine one of its legs runs on, so that machine holds
    /// them to what an agent may give, by its own values; typed by nobody.
    /// </summary>
    public const string AgentOption = "--inputs-of-an-agent";

    /// <summary>
    /// The hidden option that says the values <see cref="Option"/> gives are a workflow's run step's
    /// (<see cref="InputsGivenBy.Step"/>): given by the machine whose run step dispatched the run to the machine one of its
    /// legs runs on, so refusals there say the step's way; typed by nobody.
    /// </summary>
    public const string StepOption = "--inputs-of-a-step";

    /// <summary>
    /// The hidden option that names one input whose value a run step read from what an agent produced, beside
    /// <see cref="StepOption"/>, once for each: the machine the leg runs on holds that value as an agent's call's, by its
    /// own values; typed by nobody.
    /// </summary>
    public const string AgentMadeOption = "--agent-made-input";

    /// <summary>Reads each <c>name=value</c> a person gave, in the order given.</summary>
    /// <param name="pairs">What each <c>--input</c> was given.</param>
    /// <exception cref="HarnessException">
    /// A pair has no <c>=</c>, no name or no value, or a name is given twice. Every problem is named
    /// together, before anything is read or connected to.
    /// </exception>
    /// <remarks>
    /// Split at the first <c>=</c>, so a value may hold one. An empty value is refused rather than
    /// given: <c>--input root="$ROOT"</c> with the variable never set is not a request to run with
    /// nothing, and read as one it would override the value the runner's .env holds. A name given
    /// twice is refused rather than letting the later win, as a name defined twice in the value
    /// directories is: which value ran would depend on where it sat on the line. A line the harness
    /// writes for another giver is read by <see cref="Read"/>.
    /// </remarks>
    public static IReadOnlyDictionary<string, string> Parse(IReadOnlyList<string> pairs) => Pairs(pairs, InputsGivenBy.Person);

    /// <summary>
    /// What a run's command line gives: each <c>name=value</c> <see cref="Option"/> gives, read as the giver's
    /// <see cref="GiverArguments"/> wrote - a person, where neither hidden option is given; an agent's call; or a run step,
    /// with the names whose values it read from what an agent produced - held as that giver's
    /// (<see cref="InputsGiven.FromCommandLine"/>). A person's as <see cref="Parse"/> reads it; a line the harness wrote for
    /// an agent's call or a run step carries an empty value as given - an agent's empty list
    /// (<see cref="ActionInput.ListValue"/>), a template filled with nothing - so a leg on the machine it reaches runs with
    /// what a leg on the machine that wrote it would.
    /// </summary>
    /// <param name="pairs">What each <see cref="Option"/> was given.</param>
    /// <param name="agent">Whether <see cref="AgentOption"/> was given.</param>
    /// <param name="step">Whether <see cref="StepOption"/> was given.</param>
    /// <param name="agentMade">What each <see cref="AgentMadeOption"/> named.</param>
    /// <exception cref="HarnessException">
    /// Both givers are said, a pair is refused as <see cref="Parse"/> says, but for an empty value on a line another
    /// giver's, or the names an agent produced the values of are refused as <see cref="InputsGiven.FromCommandLine"/> says
    /// (<see cref="HarnessExit.UsageError"/>).
    /// </exception>
    public static InputsGiven Read(
        IReadOnlyList<string> pairs,
        bool agent,
        bool step,
        IReadOnlyList<string> agentMade)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        ArgumentNullException.ThrowIfNull(agentMade);

        if (agent && step)
        {
            throw new HarnessException(HarnessExit.UsageError, $"{AgentOption} and {StepOption} say two givers of one run's values, and a run's values have one.");
        }

        var by = agent ? InputsGivenBy.Agent : step ? InputsGivenBy.Step : InputsGivenBy.Person;

        return InputsGiven.FromCommandLine(Pairs(pairs, by), by, agentMade);
    }

    /// <summary>Each <c>name=value</c> given, read as <paramref name="by"/>'s (<see cref="Read"/>).</summary>
    private static Dictionary<string, string> Pairs(IReadOnlyList<string> pairs, InputsGivenBy by)
    {
        ArgumentNullException.ThrowIfNull(pairs);

        var given = new Dictionary<string, string>(StringComparer.Ordinal);
        var problems = new List<string>();

        foreach (var pair in pairs)
        {
            var separator = pair.IndexOf('=', StringComparison.Ordinal);

            if (separator <= 0)
            {
                problems.Add(separator < 0
                    ? $"{Option} '{pair}' is not name=value"
                    : $"{Option} '{pair}' names no input");
                continue;
            }

            var name = pair[..separator];

            if (separator == pair.Length - 1 && by == InputsGivenBy.Person)
            {
                problems.Add($"{Option} '{pair}' gives '{name}' no value; leave it out to use the value the input has without it");
                continue;
            }

            if (!given.TryAdd(name, pair[(separator + 1)..]))
            {
                problems.Add($"{Option} gives '{name}' a value more than once");
            }
        }

        return problems.Count == 0
            ? given
            : throw new HarnessException(HarnessExit.UsageError, string.Join("; ", problems.Distinct(StringComparer.Ordinal)) + ".");
    }

    /// <summary>
    /// Refuses a value given to an input <paramref name="file"/> does not declare - to any input at
    /// all, where the runner runs its own phases and so has no file.
    /// </summary>
    /// <param name="runnerName">The runner, as the refusal names it.</param>
    /// <param name="file">The runner's action, or <see langword="null"/> for a runner of phases.</param>
    /// <param name="given">What the run was given, whose giver's words the refusal says it in (<see cref="InputsGiven"/>).</param>
    /// <exception cref="HarnessException">A name is not an input the action declares.</exception>
    /// <remarks>
    /// Declared inputs only, matched exactly as a run line names them. A value for a name the file
    /// never reads changes nothing, so accepting it would let a mistyped name run the action on its
    /// default while the command line said otherwise.
    /// </remarks>
    public static void RequireDeclared(string runnerName, ActionFile? file, InputsGiven given)
        => RequireRead(runnerName, file is null ? null : new SelectedSteps(file, [], []) { Declared = file }, given);

    /// <summary>
    /// Refuses a value given to an input no step of <paramref name="selected"/> reads: neither one the
    /// action declares for every step, nor one a step this run runs declares for itself.
    /// </summary>
    /// <param name="runnerName">The runner, as the refusal names it.</param>
    /// <param name="selected">The steps the run runs, or <see langword="null"/> for a runner of phases.</param>
    /// <param name="given">What the run was given, whose giver's words the refusal says it in (<see cref="InputsGiven"/>).</param>
    /// <exception cref="HarnessException">A name is not an input a step this run runs reads.</exception>
    /// <remarks>
    /// An input of a step the run leaves out is refused as surely as a mistyped one, and said as that:
    /// given on a plain run, a manual step's input would change nothing while the command line read as
    /// though the step had run with it.
    /// </remarks>
    public static void RequireRead(string runnerName, SelectedSteps? selected, InputsGiven given)
    {
        ArgumentNullException.ThrowIfNull(given);

        if (given.Values.Count == 0)
        {
            return;
        }

        if (selected is null)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Runner '{runnerName}' runs phases of its own, which declare no inputs, so {given.NothingToGive}.");
        }

        var file = selected.File;
        var declared = file.Inputs.Select(input => input.Name)
            .Concat(file.Steps.SelectMany(step => step.Inputs).Select(input => input.Name))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var unknown = given.Values.Keys.Where(name => !declared.Contains(name, StringComparer.Ordinal)).ToList();

        if (unknown.Count == 0)
        {
            return;
        }

        // An input of a step this run leaves out, said as that, and apart from a name nothing declares.
        var leftOut = unknown
            .Select(name => (Name: name, Steps: selected.Declared.Steps
                .Where(step => !file.Steps.Contains(step) && step.Inputs.Any(input => string.Equals(input.Name, name, StringComparison.Ordinal)))
                .Select(step => step.Name)
                .ToList()))
            .Where(entry => entry.Steps.Count > 0)
            .ToList();

        var unread = unknown.Where(name => leftOut.All(entry => entry.Name != name)).ToList();
        var said = new List<string>();

        if (unread.Count > 0)
        {
            said.Add($"{given.Naming} {string.Join(", ", unread.Select(name => $"'{name}'"))}, which '{file.Path}' does not "
                + "declare under inputs");
        }

        foreach (var (name, steps) in leftOut)
        {
            said.Add($"{given.Naming} '{name}', which only step(s) {string.Join(", ", steps.Select(step => $"'{step}'"))} "
                + $"read{(steps.Count == 1 ? "s" : string.Empty)}, and this run of runner '{runnerName}' does not run "
                + $"{(steps.Count == 1 ? "it" : "them")}");
        }

        // Said as the file declares them where no step declares its own, as it always was; where one does,
        // what this run's steps read, since that is what a value can reach.
        var stepsDeclareTheirOwn = selected.Declared.Steps.Any(step => step.Inputs.Count > 0);

        throw new HarnessException(
            HarnessExit.UsageError,
            $"{string.Join("; ", said)}; "
            + (stepsDeclareTheirOwn
                ? declared.Count == 0 ? "the steps this run runs read none." : $"the steps this run runs read {string.Join(", ", declared)}."
                : declared.Count == 0 ? "it declares none." : $"it declares {string.Join(", ", declared)}."));
    }

    /// <summary>
    /// The arguments that say who gave a run's values, for a host running one of its legs - nothing for a person's,
    /// <see cref="AgentOption"/> for an agent's call's, and for a run step's <see cref="StepOption"/> with each name an
    /// agent produced the value of after <see cref="AgentMadeOption"/>, one word apiece (<see cref="ToolCommandLine.Valued"/>):
    /// the one writing of who gave them that <see cref="Read"/> reads back.
    /// </summary>
    /// <param name="given">What the run was given, by whom.</param>
    public static IEnumerable<string> GiverArguments(InputsGiven given)
    {
        ArgumentNullException.ThrowIfNull(given);

        return given.By switch
        {
            InputsGivenBy.Agent => [AgentOption],
            InputsGivenBy.Step => [StepOption, .. given.AgentMade.SelectMany(name => ToolCommandLine.Valued(AgentMadeOption, name))],
            _ => [],
        };
    }

    /// <summary>
    /// The arguments that give <paramref name="given"/> again, for a host running one of this run's legs: each pair one word
    /// with its option (<see cref="ToolCommandLine.Valued"/>), so a value that begins with <c>-</c> is that value there.
    /// </summary>
    /// <param name="given">What <see cref="Parse"/> read.</param>
    public static IEnumerable<string> Arguments(IReadOnlyDictionary<string, string> given)
    {
        ArgumentNullException.ThrowIfNull(given);

        return given.SelectMany(pair => ToolCommandLine.Valued(Option, $"{pair.Key}={pair.Value}"));
    }
}
