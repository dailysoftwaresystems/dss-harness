using System.Collections.Concurrent;
using System.Collections.Immutable;
using DssHarness.Core.Agents;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a run holds of its own steps that a step's runner asks for, as the engine hands it to each
/// (<see cref="FlowStepRun.Held"/>), so no step reads the run's record of its steps: the run's work items and whose each
/// agent's work is (<see cref="Items"/>), the newest visit of a declared step in one scope of the run, the newest making of
/// its graph, what an agent's newest red build or test left red, each agent's whole work
/// (<see cref="WorkOf"/>) and what a person decided (<see cref="DecidedIn"/>). Each is told of every step as the run's records are
/// (<see cref="Say"/>), which a runner is asked after, and found by what it is asked for by: one look, however long the run.
/// The test units the run's steps kept (<see cref="Affected"/>) are told as the run's record of them is written, so a red
/// test's proof reads no record for them either.
/// </summary>
/// <remarks>
/// Only the engine tells it anything, on its own thread; a runner asks on another, of one reading of it (<see cref="Now"/>),
/// which nothing told after changes. A run made outside the engine - a command's, a test's - is given what the run's record
/// of its steps says (<see cref="Of"/>), the same told of each step recorded.
/// </remarks>
public sealed class FlowRunHeld
{
    /// <summary>The one record of each agent's work (<see cref="WorkOf"/>).</summary>
    private readonly ConcurrentDictionary<string, FlowAgentWork> _works = new(StringComparer.Ordinal);

    /// <summary>What each step was last told as, and where the run first said it among them all, from 0: what is taken back as it is told otherwise.</summary>
    private readonly Dictionary<string, (int Place, Said Said)> _told = new(StringComparer.Ordinal);

    /// <summary>The one this is a reading of; null for the one the run tells.</summary>
    private readonly FlowRunHeld? _of;

    private readonly FlowItems _items;

    private Reading _reading;

    private FlowAffectedKept _affected = FlowAffectedKept.None;

    /// <summary>What it held once the last telling was whole, which a runner's thread is handed; null for a reading, which is one.</summary>
    private volatile FlowRunHeld? _now;

    private int _places;

    /// <summary>What a run that has said none of its steps holds.</summary>
    /// <param name="items">The run's work items, told of each step with it.</param>
    internal FlowRunHeld(FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = items;
        _reading = Reading.Nothing;
        _now = new(this);
    }

    private FlowRunHeld(FlowRunHeld of)
    {
        _of = of;
        _items = of._items.Now();
        _reading = of._reading;
        _affected = of._affected;
    }

    /// <summary>The run's work items, and whose each agent's work is.</summary>
    public FlowItems Items => _items;

    /// <summary>The entries of the run's record of affected tests, as they stand.</summary>
    public FlowAffectedKept Affected => _affected;

    /// <summary>What a run whose records are <paramref name="flow"/> holds.</summary>
    /// <param name="flow">The run's record.</param>
    /// <param name="definition">The workflow the run runs.</param>
    /// <param name="affected">The entries of the run's record of affected tests; none where it keeps none.</param>
    /// <param name="questions">The run's questions, as their record holds them; none where it raised none.</param>
    public static FlowRunHeld Of(FlowFile flow, WorkflowDefinition definition, IReadOnlyList<FlowAffectedTests>? affected = null, IReadOnlyList<FlowQuestionEntry>? questions = null)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(definition);

        var held = new FlowRunHeld(FlowItems.Of(flow));
        var tree = FlowScope.Of(definition);

        foreach (var step in flow.Steps)
        {
            held.Tell(step.Instance, Said.Of(step, tree.PlaceOf(step), held._items.Ids));
        }

        held.Keeps(FlowAffectedKept.Of(affected ?? []));
        held.Decides([.. (questions ?? []).Select(FlowQuestion.FromEntry)]);
        return held;
    }

    /// <summary>What the run holds now, whole, as one reading nothing told later changes: asked for on any thread, in one look however long the run, and of such a reading too.</summary>
    public FlowRunHeld Now() => (_of ?? this)._now!;

    /// <summary>
    /// The newest visit that began of the declared step <paramref name="step"/> in the scope <paramref name="scope"/> of the
    /// run - never of another item's or iteration's - by its instance and the agent it worked in: the one that ended last,
    /// and one that has not ended only where none did - by the whole second the run's records keep, of those that ended in
    /// one second the one the run made last (<see cref="Turn"/>). Null where none began there.
    /// </summary>
    /// <param name="step">The declared step.</param>
    /// <param name="scope">The scope's instance (<see cref="FlowInstanceTree.MemberOf"/>); empty for the flow's own.</param>
    internal (string Instance, string? Agent)? NewestBegun(FlowScope.Placed step, string scope)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(scope);
        return _reading.Begun.TryGetValue((step.Same.Index, scope), out var begun) ? begun.Values.First() : null;
    }

    /// <summary>
    /// The declared step the run's instance <paramref name="instance"/> is of, by its number (<see cref="FlowScope.Placed.Same"/>'s
    /// <see cref="FlowScope.Placed.Index"/>), as its own record names it; null where the run holds no such instance, or one of
    /// no place in the definition.
    /// </summary>
    /// <param name="instance">The instance.</param>
    internal int? PlaceOf(string instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return _reading.Places.TryGetValue(instance, out var place) ? place : null;
    }

    /// <summary>The newest visit of a step that makes the run's graph, as its record says it, with where it is declared; null where the run made none.</summary>
    internal (FlowScope.Placed Place, FlowStepRecord Record)? NewestGraphing => _reading.Graphing.IsEmpty ? null : _reading.Graphing.Values.First();

    /// <summary>Whether a step that makes the run's graph has ended done.</summary>
    internal bool Graphed => _reading.Graphed > 0;

    /// <summary>
    /// The red legs of the newest build or test of <paramref name="agent"/>'s that was red, as its step's output says them
    /// (<see cref="LegRedEntry.In"/>): that of a step the engine wrote the output of, for the legs it ran, never of one a
    /// model answered. Empty where none was red.
    /// </summary>
    /// <param name="agent">The agent, whose steps ran them.</param>
    public IReadOnlyList<AgentRedLeg> NewestRedLegsOf(string agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return _reading.Red.TryGetValue(agent, out var red) ? red.Values.First() : [];
    }

    /// <summary>
    /// The whole work of <paramref name="agent"/>, in order of time: the session's one record of it, which every step that began
    /// in its tree is said to as it changes (<see cref="FlowAgentWork.Say"/>) and which reads on as it is asked. Null where none did.
    /// </summary>
    /// <param name="agent">The agent.</param>
    public FlowAgentWork? WorkOf(string agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return (_of ?? this)._works.GetValueOrDefault(agent);
    }

    /// <summary>
    /// What a person decided of the steps of the scopes <paramref name="scopes"/>, in the order asked: each question a person
    /// answered, by the answer that stands, while it is answered. One the configuration or the run's input answered is none of
    /// them, nor one an abort left open.
    /// </summary>
    /// <param name="scopes">The scopes' instances (<see cref="FlowInstanceTree.MemberOf"/>); empty for the flow's own.</param>
    public IReadOnlyList<FlowDecided> DecidedIn(IReadOnlySet<string> scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);

        // By the fewer of the two, so a loop of many rounds is asked in what was decided of it.
        var decided = scopes.Count <= _reading.Decided.Count
            ? scopes.Select(scope => _reading.Decided.GetValueOrDefault(scope)).OfType<ImmutableSortedDictionary<int, FlowDecided>>()
            : _reading.Decided.Where(held => scopes.Contains(held.Key)).Select(held => held.Value);

        return [.. decided.SelectMany(held => held).OrderBy(held => held.Key).Select(held => held.Value)];
    }

    /// <summary>Takes the answers of <paramref name="answered"/> as they stand, each in the place of the one its question had; one open again has none.</summary>
    /// <param name="answered">Questions given an answer.</param>
    internal void Decides(IReadOnlyList<FlowQuestion> answered)
    {
        ArgumentNullException.ThrowIfNull(answered);

        foreach (var question in Work.Each(answered))
        {
            if (question.RaisedBy.Who != "step")
            {
                continue;
            }

            var scope = _items.Ids.MemberOf(question.Instance).Scope;
            var held = _reading.Decided.GetValueOrDefault(scope) ?? ImmutableSortedDictionary<int, FlowDecided>.Empty;
            var place = FlowQuestionIds.PlaceOf(question.Id) ?? 0;

            // An abort leaves its question open: it settles nothing.
            held = question.State == "answered" && question.Given.LastOrDefault(given => given.ReplacedAt is null) is { By: "person" } given
                ? held.SetItem(place, new FlowDecided(question.Id, question.Instance, question.Problem, given.Answer, given.Text))
                : held.Remove(place);

            _reading = _reading with { Decided = held.IsEmpty ? _reading.Decided.Remove(scope) : _reading.Decided.SetItem(scope, held) };
        }

        if (answered.Count > 0)
        {
            _now = new(this);
        }
    }

    /// <summary>
    /// Takes what one change says of the run's steps: each of <paramref name="dropped"/>, which the run took back, let go of,
    /// then each of <paramref name="changed"/> in the place of what it was told as before. One step each, however many the
    /// run holds.
    /// </summary>
    /// <param name="dropped">The steps taken back, by their instances.</param>
    /// <param name="changed">The steps made or changed, in the order the run made them.</param>
    internal void Say(IEnumerable<string> dropped, IEnumerable<FlowSnapshotStep> changed)
    {
        ArgumentNullException.ThrowIfNull(dropped);
        ArgumentNullException.ThrowIfNull(changed);

        foreach (var instance in Work.Each(dropped))
        {
            _items.Forgets(instance);

            if (_told.Remove(instance, out var was))
            {
                _reading = _reading.With(was.Place, was.Said, holds: false);

                foreach (var worked in was.Said.Worked)
                {
                    _works[worked.Agent].Say(worked with { Ended = null, Dropped = true });
                }
            }
        }

        foreach (var step in Work.Each(changed))
        {
            _items.Names(step.Instance, step.Agent, step.Made, FlowItems.MakesOne(step.Type, step.State is FlowInstanceState.Done));
            Tell(step.Instance, Said.Of(step, _items.Ids));
        }

        _now = new(this);
    }

    /// <summary>Takes <paramref name="affected"/> as the entries the run's record of affected tests holds now.</summary>
    /// <param name="affected">The entries.</param>
    internal void Keeps(FlowAffectedKept affected)
    {
        ArgumentNullException.ThrowIfNull(affected);
        _affected = affected;
        _now = new(this);
    }

    /// <summary>Takes <paramref name="said"/> of one step in the place of what it was told as before.</summary>
    private void Tell(string instance, Said said)
    {
        var place = _told.TryGetValue(instance, out var was) ? was.Place : _places++;
        _told[instance] = (place, said);
        _reading = (was.Said is { } before ? _reading.With(place, before, holds: false) : _reading).With(place, said, holds: true);

        foreach (var worked in said.Worked)
        {
            _works.GetOrAdd(worked.Agent, agent => new FlowAgentWork(agent)).Say(worked);
        }
    }

    /// <summary>What one step is found by.</summary>
    /// <param name="Instance">Its instance.</param>
    /// <param name="Agent">The agent it works in; null where it names none.</param>
    /// <param name="Ended">When it ended, to the whole second the run's records keep (<see cref="FlowTimeConverter.Cut"/>); the least time where it has not, so it comes after each that has.</param>
    /// <param name="Place">The declared step it is of, by its number; null where it is of no place in the definition.</param>
    /// <param name="Begun">The declared step it is a visit of, by its number, with the scope it stands in; null where it has not begun.</param>
    /// <param name="Graphing">It, where it makes the run's graph; null for every other.</param>
    /// <param name="Graphed">Whether it made it.</param>
    /// <param name="Red">What it left red, where it ended with legs of its own red; null where it left none.</param>
    /// <param name="Worked">It, for each agent's tree it works in, once it began; none where it works in none.</param>
    private sealed record Said(
        string Instance,
        string? Agent,
        DateTimeOffset Ended,
        int? Place,
        (int Step, string Scope)? Begun,
        (FlowScope.Placed Place, FlowStepRecord Record)? Graphing,
        bool Graphed,
        IReadOnlyList<AgentRedLeg>? Red,
        IReadOnlyList<FlowAgentWorked> Worked)
    {
        /// <summary>The step <paramref name="step"/>, as the engine says it.</summary>
        public static Said Of(FlowSnapshotStep step, FlowInstanceTree ids)
            => Of(step.Instance, step.Agent, step.Type, step.State, step.StartedAt, step.FinishedAt, step.Output, step.Place, step.Targets, () => FlowRunRecords.StepRecordOf(step, ids), ids);

        /// <summary>The step <paramref name="step"/>, as the run's record says it.</summary>
        public static Said Of(FlowStepRecord step, FlowScope.Placed? place, FlowInstanceTree ids)
            => Of(step.Instance, step.Agent, step.Type, FlowRecordNames.Of<FlowInstanceState>(step.State), step.StartedAt, step.FinishedAt, step.Output, place, step.Targets, () => step, ids);

        private static Said Of(
            string instance,
            string? agent,
            string? type,
            FlowInstanceState? state,
            DateTimeOffset? startedAt,
            DateTimeOffset? finishedAt,
            System.Text.Json.Nodes.JsonNode? output,
            FlowScope.Placed? place,
            IReadOnlyList<FlowTargetRecord>? targets,
            Func<FlowStepRecord> record,
            FlowInstanceTree ids)
        {
            var graphs = place?.Step.Type == GraphType;
            var began = type is not null && state is not (null or FlowInstanceState.NotStarted or FlowInstanceState.Skipped or FlowInstanceState.NotRun) ? startedAt ?? finishedAt : null;

            return new(
                instance,
                agent,
                finishedAt is { } finished ? FlowTimeConverter.Cut(finished) : DateTimeOffset.MinValue,
                place?.Same.Index,
                place is not null && state is not FlowInstanceState.NotStarted ? (place.Same.Index, ids.MemberOf(instance).Scope) : null,
                graphs ? (place!, record()) : null,
                graphs && state is FlowInstanceState.Done,
                agent is not null && finishedAt is not null && type is not null && WorkflowStepTypes.LegSteps.Contains(type) && LegRedEntry.In(output, instance) is [_, ..] red ? red : null,
                began is not { } started ? [] : [.. (targets?.Select(target => target.Agent) ?? []).Append(agent).OfType<string>().Distinct(StringComparer.Ordinal)
                    .Select(tree => new FlowAgentWorked(instance, tree, type!, place, ids.MemberOf(instance).Scope, started, finishedAt))]);
        }

        private const string GraphType = "graphify-codebase";
    }

    /// <summary>All that is told, by value, so one reading of it stands while more is told: each newest first.</summary>
    /// <param name="Places">For each instance of a place in the definition: the declared step it is of, by its number.</param>
    /// <param name="Begun">For each declared step and scope: each visit of it that began there.</param>
    /// <param name="Graphing">Each visit of a step that makes the run's graph.</param>
    /// <param name="Graphed">How many of them ended done.</param>
    /// <param name="Red">For each agent: what each of its steps that left legs red left.</param>
    /// <param name="Decided">For each scope: what a person decided of its steps, by its question's place among the run's.</param>
    private sealed record Reading(
        ImmutableDictionary<string, int> Places,
        ImmutableDictionary<(int Step, string Scope), ImmutableSortedDictionary<Turn, (string Instance, string? Agent)>> Begun,
        ImmutableSortedDictionary<Turn, (FlowScope.Placed Place, FlowStepRecord Record)> Graphing,
        int Graphed,
        ImmutableDictionary<string, ImmutableSortedDictionary<Turn, IReadOnlyList<AgentRedLeg>>> Red,
        ImmutableDictionary<string, ImmutableSortedDictionary<int, FlowDecided>> Decided)
    {
        /// <summary>A run that said none of its steps.</summary>
        public static readonly Reading Nothing = new(
            ImmutableDictionary.Create<string, int>(StringComparer.Ordinal),
            ImmutableDictionary<(int, string), ImmutableSortedDictionary<Turn, (string, string?)>>.Empty,
            ImmutableSortedDictionary<Turn, (FlowScope.Placed, FlowStepRecord)>.Empty,
            0,
            ImmutableDictionary.Create<string, ImmutableSortedDictionary<Turn, IReadOnlyList<AgentRedLeg>>>(StringComparer.Ordinal),
            ImmutableDictionary.Create<string, ImmutableSortedDictionary<int, FlowDecided>>(StringComparer.Ordinal));

        /// <summary>This with <paramref name="said"/>, the step in place <paramref name="place"/>, among them - or no more.</summary>
        public Reading With(int place, Said said, bool holds)
        {
            var turn = new Turn(said.Ended, place);

            return this with
            {
                Places = said.Place is { } of ? holds ? Places.SetItem(said.Instance, of) : Places.Remove(said.Instance) : Places,
                Begun = said.Begun is { } begun ? Put(Begun, begun, (said.Instance, said.Agent)) : Begun,
                Graphing = said.Graphing is { } graphing ? Each(Graphing, graphing) : Graphing,
                Graphed = Graphed + (said.Graphed ? holds ? 1 : -1 : 0),
                Red = said is { Red: { } red, Agent: { } agent } ? Put(Red, agent, red) : Red,
            };

            ImmutableDictionary<TKey, ImmutableSortedDictionary<Turn, T>> Put<TKey, T>(ImmutableDictionary<TKey, ImmutableSortedDictionary<Turn, T>> among, TKey key, T one)
                where TKey : notnull
                => Each(among.GetValueOrDefault(key) ?? ImmutableSortedDictionary<Turn, T>.Empty, one) is { IsEmpty: false } held ? among.SetItem(key, held) : among.Remove(key);

            ImmutableSortedDictionary<Turn, T> Each<T>(ImmutableSortedDictionary<Turn, T> held, T one) => holds ? held.SetItem(turn, one) : held.Remove(turn);
        }
    }

    /// <summary>
    /// Where a step comes among those of one kind: the one that ended last first, and of those that ended at once, or have
    /// not, the one the run made last - the newer visit, which spoke last. When it ended is read to the whole second the run's
    /// records keep, as a run made outside the engine reads them (<see cref="Of"/>), so the engine and a reader of its records
    /// put its steps in one order: read finer than its records, of two that ended within one second the one made first and
    /// ended later would be the newer for the engine and the older for every reader.
    /// </summary>
    /// <param name="Ended">When it ended, to the whole second; the least time where it has not.</param>
    /// <param name="Place">Where the run first said it, from 0.</param>
    private readonly record struct Turn(DateTimeOffset Ended, int Place) : IComparable<Turn>
    {
        /// <inheritdoc/>
        public int CompareTo(Turn other) => other.Ended.CompareTo(Ended) is not 0 and var ended ? ended : other.Place.CompareTo(Place);
    }
}

/// <summary>One step that began in an agent's tree, as the engine says it.</summary>
/// <param name="Instance">Its instance.</param>
/// <param name="Agent">The agent whose tree it works in.</param>
/// <param name="Type">Its type.</param>
/// <param name="Place">The declared step it is of; null where it is of no place in the definition.</param>
/// <param name="Scope">The scope it stands in (<see cref="FlowInstanceTree.MemberOf"/>).</param>
/// <param name="Started">When it began.</param>
/// <param name="Ended">When it ended; null while it has not: it runs, or waits.</param>
public sealed record FlowAgentWorked(string Instance, string Agent, string Type, FlowScope.Placed? Place, string Scope, DateTimeOffset Started, DateTimeOffset? Ended)
    : FlowWorkedFrom(Instance, Agent)
{
    /// <summary>The agent whose tree it works in.</summary>
    public new string Agent { get; init; } = Agent;

    /// <summary>Whether the run took it back.</summary>
    public bool Dropped { get; init; }
}

/// <summary>What a person decided: one question of a step, by the answer that stands.</summary>
/// <param name="Question">The question's id.</param>
/// <param name="Instance">The step that asked it.</param>
/// <param name="Asked">What it asked.</param>
/// <param name="Answer">The answer, as the question's options spell it.</param>
/// <param name="Text">The text given with it; null where none was.</param>
public sealed record FlowDecided(string Question, string Instance, string Asked, string Answer, string? Text)
{
    /// <summary>What heads the decisions wherever an agent is told of them.</summary>
    public const string Heading = "What a person decided, which still holds:";

    /// <summary>It as an agent is told of it, on one line: who asked what, and the answer word for word.</summary>
    /// <param name="spelling">The asking step, by its whole spelling.</param>
    public string Said(string spelling)
        => $"- '{spelling}' asked: {string.Join(' ', Asked.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))} - answered {Answer}{(Text is { Length: > 0 } text ? $": {Output.ReportText.Printable(text)}" : string.Empty)}";
}
