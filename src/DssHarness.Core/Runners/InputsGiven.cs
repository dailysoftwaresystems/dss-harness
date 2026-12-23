using DssHarness.Core.Results;

namespace DssHarness.Core.Runners;

/// <summary>Who gave the values a run's inputs were given (<see cref="InputsGiven"/>), which says what each value may be.</summary>
public enum InputsGivenBy
{
    /// <summary>A person, with <c>run --input</c>: each value over what the runner's <c>.env</c> supplies and the input's default.</summary>
    Person,

    /// <summary>
    /// An agent's <c>run_runner</c> call: a value only to an input that declares a kind (<see cref="ActionInput.Kind"/>),
    /// each path it names asked of the agent's own policy, and never a value over one the runner's <c>.env</c> or secrets
    /// supply.
    /// </summary>
    Agent,

    /// <summary>
    /// A workflow's <c>run</c> step, whose <c>inputs</c> are templates the engine fills: each value read from what an agent
    /// produced - as the workflow's check reads the template (<c>WorkflowValidator.AgentMadeInputs</c>) - held as an
    /// agent's call's is, each path it names to the same place tables in the tree the step's legs run in
    /// (<c>AgentValuePlaces</c>); every other value, read from the person's own configuration alone, as a person's.
    /// </summary>
    Step,
}

/// <summary>
/// The values a run's inputs were given, who gave them and how they are held: one value, made only by its factories - a
/// person's (<see cref="Person"/>), an agent's call's (<see cref="Agent"/>), a workflow's run step's (<see cref="Step"/>),
/// or what a run's command line says of them (<see cref="FromCommandLine"/>) - its values copied as it is made, and
/// carried whole from the caller to every check of the values (<see cref="ActionInputs"/>); to the machine each leg runs
/// on, the giver and the names an agent produced travel with the values, never the place tables
/// (<see cref="CommandLineInputs.GiverArguments"/>). It holds which values an agent produced (<see cref="AgentMade"/>) and
/// the place tables each path they name is judged by (<c>AgentValuePlaces</c>), which every factory that takes an agent's
/// value requires but one - a dispatched leg's, whose places were judged where the run was started
/// (<see cref="FromCommandLine"/>, internal, the one reading of a host's command line): no agent's value can be carried
/// without the judge of its places, no name is said to be an agent's that was given no value, and only a run step's
/// values say which of them an agent produced. The one owner, too, of what a
/// giver may not give (<see cref="Refusal"/>) and of the words every refusal says a giver's ways in - a person with
/// <c>--input</c>, an agent's call in its <c>run_runner</c> call's inputs, a run step in its own <c>inputs</c> - so no
/// refusal tells an agent's call or a step of an option it never types.
/// </summary>
public sealed class InputsGiven
{
    /// <summary>The tool an agent's call runs a runner with, whose inputs give its values.</summary>
    private const string Tool = Agents.AgentLegCalls.RunRunnerToolName;

    /// <summary>No value, by name.</summary>
    private static readonly IReadOnlyDictionary<string, string> NoValues = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>No name a run step read from what an agent produced.</summary>
    private static readonly IReadOnlySet<string> NoNames = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The judge of a person's values' places, which nothing asks: no value a person gave is an agent's.</summary>
    private static readonly Func<string, PathAccess, string?> NeverAsked
        = (_, _) => throw new InvalidOperationException("a person's values are no agent's, and no place they name is judged as one");

    /// <summary>
    /// The judge of the places an agent's values name, on a machine a leg was dispatched to: they were judged where the run
    /// was started, by the agent's own place tables, which only that machine holds - so this one lets each through.
    /// </summary>
    private static readonly Func<string, PathAccess, string?> JudgedWhereStarted = (_, _) => null;

    /// <summary>The names among its values whose values an agent produced (<see cref="AgentMade"/>), as a set.</summary>
    private readonly IReadOnlySet<string> _agentMade;

    /// <summary>Why an agent may not reach a path an agent's value names, as its input declares it; null where it may.</summary>
    private readonly Func<string, PathAccess, string?> _places;

    /// <param name="by">Who gave the values.</param>
    /// <param name="values">
    /// The values, by input name: copied, so what is judged is what is carried, whatever the caller's dictionary holds after.
    /// </param>
    /// <param name="stepMade">For a run step's, the names it read from what an agent produced: kept only among <paramref name="values"/>.</param>
    /// <param name="places">The judge of the places an agent's value names.</param>
    private InputsGiven(InputsGivenBy by, IReadOnlyDictionary<string, string> values, IReadOnlySet<string> stepMade, Func<string, PathAccess, string?> places)
    {
        By = by;
        Values = new Dictionary<string, string>(values, StringComparer.Ordinal).AsReadOnly();
        AgentMade = by switch
        {
            InputsGivenBy.Agent => [.. Values.Keys],
            InputsGivenBy.Step => [.. Values.Keys.Where(stepMade.Contains)],
            _ => [],
        };
        _agentMade = AgentMade.ToHashSet(StringComparer.Ordinal);
        _places = places;
    }

    /// <summary>No value given, by a person: a <c>run</c> with no <c>--input</c>.</summary>
    public static InputsGiven None { get; } = Person(NoValues);

    /// <summary>Who gave the values.</summary>
    public InputsGivenBy By { get; }

    /// <summary>A value for each of the action's inputs the run gives, by the input's name: the giver's own, copied as it was given.</summary>
    public IReadOnlyDictionary<string, string> Values { get; }

    /// <summary>
    /// The names among <see cref="Values"/> whose values an agent produced, in the order <see cref="Values"/> gives them:
    /// every one an agent's call gave, those a run step read from what an agent produced, none of a person's - each held
    /// to more than a person's value is (<see cref="Refusal"/>).
    /// </summary>
    public IReadOnlyList<string> AgentMade { get; }

    /// <summary>What a person gave, with <c>run --input</c>.</summary>
    /// <param name="values">The values, by input name.</param>
    public static InputsGiven Person(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        return new(InputsGivenBy.Person, values, NoNames, NeverAsked);
    }

    /// <summary>What an agent's <c>run_runner</c> call gave, every value an agent's.</summary>
    /// <param name="values">The values, by input name.</param>
    /// <param name="places">
    /// Why the agent may not reach a path a value names as its input declares it - read, or written - by its own place
    /// tables (<c>AgentValuePlaces</c>), the path as the call gave it, relative to the tree the agent works in; null where
    /// it may.
    /// </param>
    public static InputsGiven Agent(IReadOnlyDictionary<string, string> values, Func<string, PathAccess, string?> places)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(places);

        return new(InputsGivenBy.Agent, values, NoNames, places);
    }

    /// <summary>
    /// What a workflow's run step's <c>inputs</c> gave, as their templates were filled: those among <paramref name="agentMade"/>
    /// it gave a value read from what an agent produced, each held as an agent's call's is; every other as a person's.
    /// </summary>
    /// <param name="values">The values, by input name.</param>
    /// <param name="agentMade">
    /// The names whose templates read what an agent may have produced (<c>WorkflowValidator.AgentMadeInputs</c>): only those
    /// among <paramref name="values"/> are an agent's, for a name given no value gives nothing to hold.
    /// </param>
    /// <param name="places">
    /// Why an agent may not reach a path such a value names as its input declares it, by the place tables an agent's value
    /// is held to, on the ground of such values in the tree the step's legs run in (<c>AgentValuePlaces</c>); null where it
    /// may.
    /// </param>
    public static InputsGiven Step(IReadOnlyDictionary<string, string> values, IEnumerable<string> agentMade, Func<string, PathAccess, string?> places)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(agentMade);
        ArgumentNullException.ThrowIfNull(places);

        return new(InputsGivenBy.Step, values, agentMade.ToHashSet(StringComparer.Ordinal), places);
    }

    /// <summary>
    /// What a run's command line says of its values (<see cref="CommandLineInputs.Read"/>): a person's, where it names no
    /// other giver; else the giver the machine that dispatched one of the run's legs here named
    /// (<see cref="CommandLineInputs.GiverArguments"/>), with the names a run step read from what an agent produced - each
    /// held here as an agent's call's value is, by this machine's own values, its places judged where the run was started,
    /// by the agent's own place tables, which only that machine holds.
    /// </summary>
    /// <param name="values">The values, by input name.</param>
    /// <param name="by">The giver the line names.</param>
    /// <param name="agentMade">The names the line says a run step read from what an agent produced.</param>
    /// <exception cref="HarnessException">
    /// A name an agent produced the value of is said of no run step's values, or of an input given no value - no line the
    /// harness writes says either (<see cref="HarnessExit.UsageError"/>).
    /// </exception>
    internal static InputsGiven FromCommandLine(IReadOnlyDictionary<string, string> values, InputsGivenBy by, IReadOnlyList<string> agentMade)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(agentMade);

        if (agentMade.Count > 0 && by != InputsGivenBy.Step)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{CommandLineInputs.AgentMadeOption} names an input whose value a run step read from what an agent produced, and only {CommandLineInputs.StepOption} says the values are a run step's.");
        }

        if (agentMade.Where(name => !values.ContainsKey(name)).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } ungiven)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{CommandLineInputs.AgentMadeOption} names {string.Join(", ", ungiven.Select(name => $"'{name}'"))}, to which {CommandLineInputs.Option} gives no value.");
        }

        return by == InputsGivenBy.Person
            ? Person(values)
            : new(by, values, agentMade.ToHashSet(StringComparer.Ordinal), JudgedWhereStarted);
    }

    /// <summary>
    /// These values given in place of its own, by the same giver and held the same way: each commit a run resolved to its
    /// full id (<see cref="InputCommits.GivenAsync"/>) - the same names, an agent's still an agent's.
    /// </summary>
    /// <param name="values">The values, by input name.</param>
    public InputsGiven With(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        return new(By, values, _agentMade, _places);
    }

    /// <summary>
    /// No value, given by the same giver: what a runner a run check starts is handed, which none of the run's values reach,
    /// so that what it refuses says the giver's values reach only the runner they name (<see cref="ReachesOnly"/>). A method,
    /// each call a new value, so nothing that reads every property of a value through reads one without end.
    /// </summary>
    public InputsGiven GivingNothing() => new(By, NoValues, NoNames, _places);

    /// <summary>Where the value given <paramref name="name"/> came from, as a refusal says it: <c>given with --input</c>, by an agent's call, or by a run step's inputs - read there from what an agent produced, where it was.</summary>
    /// <param name="name">The input.</param>
    public string Said(string name) => By switch
    {
        InputsGivenBy.Agent => "given by an agent's call",
        InputsGivenBy.Step => IsAgentMade(name) ? "read by the run step's inputs from what an agent produced" : "given by the run step's inputs",
        _ => $"given with {CommandLineInputs.Option}",
    };

    /// <summary>How this giver gives an input a value, as a refusal says none was given: <c>with --input</c>, in its call's inputs, or in the step's.</summary>
    public string Way => By switch
    {
        InputsGivenBy.Agent => $"in the {Tool} call's inputs",
        InputsGivenBy.Step => "in the run step's inputs",
        _ => $"with {CommandLineInputs.Option}",
    };

    /// <summary>Why a runner a run check started is offered none of this giver's ways: what it gives reaches only the runner it names.</summary>
    public string ReachesOnly => By switch
    {
        InputsGivenBy.Agent => $"a {Tool} call's inputs reach only the runner it names",
        InputsGivenBy.Step => "a run step's inputs reach only the runner it names",
        _ => $"{CommandLineInputs.Option} reaches only the runner the command line names",
    };

    /// <summary>What names an input this giver gave, with its verb, as a refusal of the name says it: <c>--input names</c>, or the call's or the step's inputs name.</summary>
    public string Naming => By switch
    {
        InputsGivenBy.Agent => $"the {Tool} call's inputs name",
        InputsGivenBy.Step => "the run step's inputs name",
        _ => $"{CommandLineInputs.Option} names",
    };

    /// <summary>That what this giver gives has nothing to give a value to, as a runner of phases, which declares no inputs, refuses it.</summary>
    public string NothingToGive => By switch
    {
        InputsGivenBy.Agent => $"the {Tool} call's inputs have nothing to give a value to",
        InputsGivenBy.Step => "the run step's inputs have nothing to give a value to",
        _ => $"{CommandLineInputs.Option} has nothing to give a value to",
    };

    /// <summary>The giver of an agent's value, as a refusal of it names it: an agent's call, or a value an agent produced for a run step.</summary>
    private string AgentsValue => By == InputsGivenBy.Step ? "a value an agent produced" : "an agent's call";

    /// <summary>What a refusal of an agent's value tells its giver to do: leave it out of the call, or give it none in the step's inputs.</summary>
    private string Leave => By == InputsGivenBy.Step ? "give it none in the step's inputs" : "leave it out of the call";

    /// <summary>How this giver gives <paramref name="name"/> a value, as a refusal offers it, a clause ready for "or in" to follow.</summary>
    /// <param name="name">The input.</param>
    public string Offer(string name) => By switch
    {
        InputsGivenBy.Agent => $"in the {Tool} call's inputs, named '{name}',",
        InputsGivenBy.Step => $"in the run step's inputs, named '{name}',",
        _ => $"with {CommandLineInputs.Option} {name}=<value>",
    };

    /// <summary>
    /// Why <paramref name="value"/>, given <paramref name="input"/>, is one this giver may not give, as what follows where it
    /// came from; null where it may - every value a person gives, whatever its declaration says of it then. An agent's
    /// value - its call's, or one a run step read from what an agent produced - never overrides what the runner's
    /// <c>.env</c> supplies here - the match a value is supplied by, exact - nor names one of its secrets - matched as the
    /// environment a secret is handed in may match it, whatever the case - and goes only to an input that declares a kind,
    /// each path its value names one the place tables an agent's value is held to let it reach as the input declares
    /// (<c>AgentValuePlaces</c>). What the value itself may be is its kind's to say, for every giver
    /// (<see cref="ActionInput.Refusal"/>).
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="value">What it was given.</param>
    /// <param name="values">What the runner's <c>.env</c> supplies on the machine the steps run on, or null where that is another's.</param>
    /// <param name="secretNames">The names the runner's secrets hold there, as a set matching whatever the case; none where its values are another machine's.</param>
    /// <param name="ofItsKind">Whether <paramref name="value"/> is one its kind takes, as its declaration answered once: a path its kind refuses names no place to ask of.</param>
    internal string? Refusal(ActionInput input, string value, IReadOnlyDictionary<string, string>? values, IReadOnlySet<string> secretNames, bool ofItsKind)
    {
        if (!IsAgentMade(input.Name))
        {
            return null;
        }

        if (values is not null && values.ContainsKey(input.Name))
        {
            return $"is one the runner's .env supplies, which {AgentsValue} never overrides: {Leave}";
        }

        if (secretNames.Contains(input.Name))
        {
            return $"is named as one of the runner's secrets, which {AgentsValue} never gives a value in place of: {Leave}";
        }

        if (input.Kind is null)
        {
            // A call is told to leave the value out of itself; a step, whose value an agent produced, to give the input
            // none, or to declare its kind.
            return By == InputsGivenBy.Step
                ? $"declares no kind, and {AgentsValue} reaches only an input that declares one: declare its kind, or {Leave}"
                : $"declares no kind, and {AgentsValue} gives a value only to an input that declares one: {Leave}";
        }

        if (ofItsKind)
        {
            foreach (var path in input.PathsIn(value))
            {
                if (PlaceRefusal(path, input.Access) is { } denied)
                {
                    return $"names '{path}', which the agent may not {InputKinds.Spell(input.Access)}: {denied}";
                }
            }
        }

        return null;
    }

    /// <summary>Whether the value given <paramref name="name"/> is an agent's: one of <see cref="AgentMade"/>, decided once.</summary>
    /// <param name="name">The input.</param>
    private bool IsAgentMade(string name) => _agentMade.Contains(name);

    /// <summary>
    /// Why an agent may not reach <paramref name="path"/> as <paramref name="access"/> says, by the place tables this giver's
    /// agent values are judged by; null where it may: what <see cref="Refusal"/> asks of each path such a value names.
    /// </summary>
    /// <param name="path">The path, as the value names it.</param>
    /// <param name="access">Whether the value names a place read or written.</param>
    internal string? PlaceRefusal(string path, PathAccess access) => _places(path, access);
}
