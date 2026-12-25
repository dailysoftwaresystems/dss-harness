using System.Diagnostics.CodeAnalysis;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What the engine asks of the questions its run raised, of the issues it took, and of the instances that stand within one scope: each answered by
/// what it keeps of them, never by a look over every one of the run.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>Each question the run raised, by its id.</summary>
    private readonly Dictionary<string, (FlowQuestion Asked, int At)> _questionsById = new(StringComparer.Ordinal);

    /// <summary>Each question left open, in the order raised, as every change of the run says them (<see cref="Snapshot"/>).</summary>
    private FlowOpenQuestions _openQuestions = FlowOpenQuestions.None;

    /// <summary>
    /// The run's question of its budget, where one is open - asked once, and open until a person answers it - kept as it is
    /// opened and closed: each pass of a run with a budget asks for it, at no cost of how many questions stand open.
    /// </summary>
    private FlowQuestion? _openBudget;

    /// <summary>For each instance, by its id: the questions raised for it, in the order raised.</summary>
    private readonly Dictionary<string, List<FlowQuestion>> _questionsOf = new(StringComparer.Ordinal);

    /// <summary>
    /// For each instance that asks, by its id: the questions of it left open, each by when it was raised - kept as each is
    /// opened and closed, so what asks of an instance's open ones never goes through every question it was asked before.
    /// </summary>
    private readonly Dictionary<string, SortedList<int, FlowQuestion>> _openOf = new(StringComparer.Ordinal);

    /// <summary>
    /// For each instance, by its id: how many of the questions raised for it stand answered - kept as each is held and as
    /// its state turns (<see cref="SetState"/>), so what a question says was tried before it (<c>TriedOf</c>) reads one
    /// count, never every question its step was asked before.
    /// </summary>
    private readonly Dictionary<string, int> _answeredOf = new(StringComparer.Ordinal);

    /// <summary>How many answers the run's questions hold, every one ever given (<see cref="NextAnswerOrder"/>).</summary>
    private int _answers;

    /// <summary>For each declared step whose work another goes on with: the steps that do, at any remove (<see cref="ResumersOf"/>).</summary>
    private readonly Dictionary<FlowScope.Placed, IReadOnlyList<FlowScope.Placed>> _resumers = [];

    /// <summary>For each list of declarations a scope has, the steps of it that resume one beside them, by the name each resumes (<see cref="ResumersBeside"/>).</summary>
    private readonly Dictionary<IReadOnlyList<WorkflowStep>, ILookup<string, string>> _resumersBeside = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The issues the run took, in the order it did, each found by the id it is told by and by the triage that took it.
    /// </summary>
    private sealed class Tallies : System.Collections.ObjectModel.Collection<PreExistingTally>
    {
        private readonly Dictionary<string, int> _byId = new(StringComparer.Ordinal);
        private readonly Dictionary<FlowInstance, int> _byTriage = [];

        /// <summary>The first issue told by <paramref name="id"/>; null where none is.</summary>
        /// <param name="id">The issue's id.</param>
        public PreExistingTally? Of(string id)
        {
            Core.Work.Step();
            return _byId.TryGetValue(id, out var at) ? this[at] : null;
        }

        /// <summary>The place of the first issue <paramref name="triage"/> took; null where it took none.</summary>
        /// <param name="triage">A triage.</param>
        public int? PlaceOf(FlowInstance triage)
        {
            Core.Work.Step();
            return _byTriage.TryGetValue(triage, out var at) ? at : null;
        }

        /// <summary>Has the issue <paramref name="triage"/> took found by <paramref name="id"/> too, an id it was told by before.</summary>
        /// <param name="triage">A triage that took one.</param>
        /// <param name="id">The id.</param>
        public void FoundBy(FlowInstance triage, string id) => _ = _byId.TryAdd(id, _byTriage[triage]);

        /// <summary>Takes <paramref name="issue"/>, which the run's list keeps again since the fix <paramref name="triage"/> sent was given up: no triage tells it, and it is found by that one still, by which each repeat of it is told.</summary>
        /// <param name="issue">The issue, as the list keeps it.</param>
        /// <param name="triage">The triage.</param>
        public void AddGivenUp(PreExistingTally issue, FlowInstance triage)
        {
            Add(issue);
            _ = _byTriage.TryAdd(triage, Count - 1);
        }

        /// <summary>Takes each of <paramref name="issues"/> after those held.</summary>
        /// <param name="issues">The issues.</param>
        public void AddRange(IEnumerable<PreExistingTally> issues)
        {
            foreach (var issue in issues)
            {
                Add(issue);
            }
        }

        /// <summary>Told of the place of each issue taken, and of each one changed: what it gives the holds is made again (<see cref="FixPartOf"/>).</summary>
        public Action<int>? Turned { get; set; }

        /// <inheritdoc/>
        protected override void InsertItem(int index, PreExistingTally item)
        {
            base.InsertItem(index, item);
            _ = _byId.TryAdd(item.Id, index);

            if (item.Triage is { } triage)
            {
                _ = _byTriage.TryAdd(triage, index);
            }

            Turned?.Invoke(index);
        }

        /// <inheritdoc/>
        protected override void SetItem(int index, PreExistingTally item)
        {
            base.SetItem(index, item);

            // Told by another id from here - listed once it is planned, for one - it is found by each it was told by.
            _ = _byId.TryAdd(item.Id, index);
            Turned?.Invoke(index);
        }
    }

    /// <summary>
    /// The steps whose agent is open - each create-agent step's newest visit whose agent no deletion closed - by the step's
    /// id, and each agent so held by its name: whether an agent is open is one look, however many the run made.
    /// </summary>
    private sealed class OpenAgents
    {
        private readonly Dictionary<string, FlowInstance> _byId = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<FlowInstance>> _byName = new(StringComparer.Ordinal);

        /// <summary>The steps whose agent is open.</summary>
        public IReadOnlyCollection<FlowInstance> Values => _byId.Values;

        /// <summary>Told of each step that comes to hold its agent open (one) and of each that no longer does (minus one), and as it is paused and takes a seat again (<see cref="FlowInstance.PausedFor"/>): the run's kept room, which counts each against its pool's open agents. Set once, as the engine is made.</summary>
        public Action<FlowInstance, int>? Counted { get; set; }

        /// <summary>
        /// Told of each agent that comes to be open (true) - its first holder put - and of each that no longer is (false) - its
        /// last holder let go, or a deletion closed it: the steps of targets whose target is read of that agent are asked
        /// again (<see cref="FlowCoordinator"/>'s <c>AgentOpenTurned</c>). Set once, as the engine is made.
        /// </summary>
        public Action<string, bool>? Turned { get; set; }

        /// <summary>Told of each step that comes to hold its agent open (true) and of each that no longer does (false), after it is counted. Set once, as the engine is made.</summary>
        public Action<FlowInstance, bool>? Opened { get; set; }

        /// <summary>The step that holds <paramref name="agent"/> open; null where none does.</summary>
        /// <param name="agent">The agent's name.</param>
        public FlowInstance? HolderOf(string agent)
        {
            Core.Work.Step();
            return _byName.TryGetValue(agent, out var holders) ? holders.First() : null;
        }

        /// <summary>The name of each open agent, once.</summary>
        public IEnumerable<string> Names => Core.Work.Each(_byName.Keys);

        /// <summary>Whether <paramref name="holder"/> holds its agent open.</summary>
        /// <param name="holder">A create-agent step's visit.</param>
        public bool Holds(FlowInstance holder)
        {
            Core.Work.Step();
            return _byId.ContainsKey(holder.Id);
        }

        /// <summary>Whether a step holds <paramref name="agent"/> open.</summary>
        /// <param name="agent">The agent's name.</param>
        public bool IsOpen(string agent)
        {
            Core.Work.Step();
            return _byName.ContainsKey(agent);
        }

        /// <summary>Takes <paramref name="holder"/>, a create-agent step that ended done, as holding its agent open: in the place of one held under its id.</summary>
        /// <param name="holder">The step.</param>
        public void Put(FlowInstance holder)
        {
            if (_byId.TryGetValue(holder.Id, out var was))
            {
                TakeOut(was);
            }

            _byId[holder.Id] = holder;
            Counted?.Invoke(holder, 1);

            if (holder.Made is { } agent)
            {
                if (!_byName.TryGetValue(agent, out var holders))
                {
                    _byName[agent] = holders = new(ReferenceEqualityComparer.Instance);
                    Turned?.Invoke(agent, true);
                }

                _ = holders.Add(holder);
            }

            Opened?.Invoke(holder, true);
        }

        /// <summary>Lets go of <paramref name="holder"/>: its slot passes to another visit, or its agent was closed.</summary>
        /// <param name="holder">The step.</param>
        public void TakeOut(FlowInstance holder)
        {
            if (!_byId.Remove(holder.Id, out var held))
            {
                return;
            }

            if (held.PausedFor is null)
            {
                Counted?.Invoke(held, -1);
            }

            Opened?.Invoke(held, false);

            if (held.Made is { } agent && _byName.TryGetValue(agent, out var holders) && holders.Remove(held) && holders.Count == 0)
            {
                _ = _byName.Remove(agent);
                Turned?.Invoke(agent, false);
            }
        }

        /// <summary>Lets go of every step that holds <paramref name="agent"/> open: a deletion closed it.</summary>
        /// <param name="agent">The agent's name.</param>
        public void Close(string agent)
        {
            if (_byName.Remove(agent, out var holders))
            {
                foreach (var holder in holders)
                {
                    if (_byId.Remove(holder.Id, out var held))
                    {
                        if (held.PausedFor is null)
                        {
                            Counted?.Invoke(held, -1);
                        }

                        Opened?.Invoke(held, false);
                    }
                }

                Turned?.Invoke(agent, false);
            }
        }
    }

    /// <summary>What a fix waits for (<see cref="FixWaitsFor"/>).</summary>
    /// <param name="Visit">The visit of the recovery at work it waits for.</param>
    /// <param name="Shared">The issue both that visit and the fix's own would fix, by its title at its place; null where the fix waits because a step of that visit reported it.</param>
    /// <param name="Through">The triage whose naming another's issue tells that the visit fixes that issue; null where the visit's own source holds it.</param>
    /// <param name="Named">The triage whose naming another's issue tells that the fix's own visit would fix that issue; null where it is the fix's own issue.</param>
    private readonly record struct FixWait(FlowInstance Visit, (string Title, string Where)? Shared, FlowInstance? Through = null, FlowInstance? Named = null)
    {
        /// <summary>Whether a step of the visit reported the issue; false where the visit fixes already what the fix's own would.</summary>
        public bool OfItsReporter => Shared is null;
    }

    /// <summary>
    /// The answers the questions file holds whose change the run's records do not, in the order a resume found them, each
    /// carried out once by the session's start. Whether a question is one of them, and which of them the record of a step
    /// names, are one look each, however many there are.
    /// </summary>
    private sealed class AnswersToCarry
    {
        private readonly Queue<(FlowInstance Waiting, FlowQuestion Asked, bool Named)> _answers = new();
        private readonly HashSet<string> _questions = new(StringComparer.Ordinal);
        private readonly Dictionary<FlowInstance, FlowQuestion> _named = new(ReferenceEqualityComparer.Instance);

        /// <summary>Keeps the answer to <paramref name="asked"/> to be carried out for <paramref name="waiting"/>.</summary>
        /// <param name="waiting">The step the question is about.</param>
        /// <param name="asked">The question, answered.</param>
        /// <param name="named">Whether the step's own record names the question; false where a redirect's record does.</param>
        public void Add(FlowInstance waiting, FlowQuestion asked, bool named)
        {
            _answers.Enqueue((waiting, asked, named));
            _ = _questions.Add(asked.Id);

            if (named)
            {
                // Every write of the step until its answer is carried out names the question: a crash before that leaves it
                // to the session after.
                _named[waiting] = asked;
                waiting.Tell();
            }
        }

        /// <summary>Takes the next of them, to be carried out now.</summary>
        /// <param name="waiting">The step the question is about.</param>
        /// <param name="asked">The question.</param>
        /// <returns>Whether there was one.</returns>
        public bool TryTake([NotNullWhen(true)] out FlowInstance? waiting, [NotNullWhen(true)] out FlowQuestion? asked)
        {
            if (!_answers.TryDequeue(out var next))
            {
                (waiting, asked) = (null, null);
                return false;
            }

            (waiting, asked, var named) = next;
            _ = _questions.Remove(asked.Id);

            if (named)
            {
                _ = _named.Remove(waiting);
                waiting.Tell();
            }

            return true;
        }

        /// <summary>Whether any answer is still to be carried out.</summary>
        public bool Any => _questions.Count > 0;

        /// <summary>Whether the answer to <paramref name="question"/> is still to be carried out.</summary>
        /// <param name="question">The question's id.</param>
        public bool Holds(string question) => _questions.Contains(question);

        /// <summary>The question the record of <paramref name="waiting"/> names whose answer is still to be carried out; null where there is none.</summary>
        /// <param name="waiting">A step.</param>
        public FlowQuestion? NamedBy(FlowInstance waiting) => _named.GetValueOrDefault(waiting);
    }

    /// <summary>Fixes that wait for one thing: all those a step of one visit reported, or all those of one issue. In the order their triages ended.</summary>
    /// <param name="visit">The visit whose step reported them; null for those of an issue.</param>
    /// <param name="issue">The issue they fix, by its title at its place; null for those a visit reported.</param>
    private sealed class FixQueue(FlowInstance? visit, (string Title, string Where)? issue)
    {
        private readonly SortedDictionary<long, FlowInstance> _fixes = [];

        /// <summary>The visit whose step reported them; null for those of an issue.</summary>
        public FlowInstance? Visit => visit;

        /// <summary>The issue they fix; null for those a visit reported.</summary>
        public (string Title, string Where)? Issue => issue;

        /// <summary>The turns it waits at, and its place among them (<see cref="FixTurns"/>); null while it waits at none.</summary>
        public (FixTurns Turns, long At)? Turn { get; set; }

        /// <summary>Whether none waits there.</summary>
        public bool IsEmpty => _fixes.Count == 0;

        /// <summary>The first of them, and its place among all that wait.</summary>
        public (long At, FlowInstance Triage) First
        {
            get
            {
                var (at, triage) = _fixes.First();
                return (at, triage);
            }
        }

        /// <summary>Puts <paramref name="triage"/> at its place among them.</summary>
        /// <param name="at">Its place among all that wait.</param>
        /// <param name="triage">The triage.</param>
        public void Put(long at, FlowInstance triage) => _fixes.Add(at, triage);

        /// <summary>Takes out the one at <paramref name="at"/>.</summary>
        /// <param name="at">Its place.</param>
        public void TakeOut(long at) => _ = _fixes.Remove(at);
    }

    /// <summary>
    /// The queues whose first would fix one issue, its own or one named after its own, while a visit at work fixes that issue
    /// already: one fix of an issue is at work at a time, so they take turns at it, in the order the triages of their firsts
    /// ended.
    /// </summary>
    /// <param name="issue">The issue, by its title at its place.</param>
    private sealed class FixTurns((string Title, string Where) issue)
    {
        private readonly SortedDictionary<long, FixQueue> _queues = [];

        /// <summary>The issue they take turns at.</summary>
        public (string Title, string Where) Issue => issue;

        /// <summary>The queue whose turn is next; null where none waits here.</summary>
        public FixQueue? First => _queues.Count == 0 ? null : _queues.First().Value;

        /// <summary>Puts <paramref name="queue"/> at the place of its first.</summary>
        /// <param name="queue">A queue that waits at no turns.</param>
        public void Put(FixQueue queue)
        {
            var at = queue.First.At;
            _queues.Add(at, queue);
            queue.Turn = (this, at);
        }

        /// <summary>Takes <paramref name="queue"/> out.</summary>
        /// <param name="queue">A queue that waits its turn here.</param>
        public void TakeOut(FixQueue queue)
        {
            _ = _queues.Remove(queue.Turn!.Value.At);
            queue.Turn = null;
        }
    }

    /// <summary>
    /// Each triage that answered fix whose issue waits for a visit of the recovery at work (<see cref="FixWaitsFor"/>), found
    /// by the triage: whether one waits is one look. They wait in queues (<see cref="FixQueue"/>) - those a step of one visit
    /// reported, and those of one issue, taken in the order their triages ended: the first of a queue is asked for all. A
    /// queue a visit's step reported is asked again as that visit turns. One whose first would fix what a visit at work fixes
    /// waits its turn at that issue (<see cref="FixTurns"/>): of those, the first alone is asked as that visit turns, or the
    /// triage that tells it fixes the issue, and the next once the one before it is taken or waits elsewhere - for what the
    /// first of them waits for, every other does - and one is asked by itself as the triage turns that tells its own visit
    /// would fix the issue (<see cref="FlowWokenWaits{T}"/>). Each is asked once as a session takes the run up, and none at
    /// each round of the schedule's decisions: what waits costs what it waits on turning, however many fixes wait.
    /// </summary>
    private sealed class PendingFixes
    {
        private readonly Dictionary<FlowInstance, (FixQueue Queue, long At)> _held = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// For each of them whose visit an answer to its bound gave: the question, whose answer as it stands when the visit is
        /// made is the one it is made on.
        /// </summary>
        private readonly Dictionary<FlowInstance, FlowQuestion> _answered = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<FlowInstance, FixQueue> _ofVisit = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<(string Title, string Where), FixQueue> _ofIssue = [];
        private readonly FlowWokenWaits<FixQueue> _waits = new(ReferenceEqualityComparer.Instance);

        /// <summary>The turns taken at each issue a visit at work fixes, by its title at its place (<see cref="FixTurns"/>).</summary>
        private readonly Dictionary<(string Title, string Where), FixTurns> _turnsAt = [];

        /// <summary>What the turns taken at an issue wait on: the visit at work on it, and the triage that tells it fixes the issue.</summary>
        private readonly FlowWokenWaits<FixTurns> _turnWaits = new(ReferenceEqualityComparer.Instance);

        /// <summary>The queues to be asked though nothing they wait on turned: those given a fix not asked yet, as a session takes the run up, or one that waits for its turn alone.</summary>
        private readonly HashSet<FixQueue> _notAsked = new(ReferenceEqualityComparer.Instance);

        /// <summary>Told of each triage as it comes to wait, or waits no more: what its issue gives the holds is made again (<see cref="FixPartOf"/>).</summary>
        public Action<FlowInstance>? Turned { get; set; }

        /// <summary>Whether a fix waits.</summary>
        public bool Any => _held.Count > 0;

        /// <summary>Every triage whose fix waits.</summary>
        public IReadOnlyCollection<FlowInstance> All => _held.Keys;

        /// <summary>Whether any queue is to be asked: one look, whatever waits.</summary>
        public bool ToAsk => _waits.Woke || _turnWaits.Woke || _notAsked.Count > 0;

        /// <summary>Whether <paramref name="triage"/> waits among them.</summary>
        /// <param name="triage">A triage.</param>
        public bool Holds(FlowInstance triage)
        {
            Core.Work.Step();
            return _held.ContainsKey(triage);
        }

        /// <summary>Whether a fix waits whose visit would fix <paramref name="issue"/>: one of the issue itself, or one that waits its turn at it.</summary>
        /// <param name="issue">An issue, by its title at its place.</param>
        public bool AnyOf((string Title, string Where) issue)
        {
            Core.Work.Step();
            return _ofIssue.ContainsKey(issue) || _turnsAt.ContainsKey(issue);
        }

        /// <summary>The first of the queue <paramref name="triage"/>, one that waits, waits in: the one asked for all of it.</summary>
        /// <param name="triage">The triage.</param>
        public FlowInstance AskedFor(FlowInstance triage) => _held[triage].Queue.First.Triage;

        /// <summary>Whether the queue <paramref name="triage"/>, one that waits, waits in is to be asked by the next drain, or the turns it waits at are.</summary>
        /// <param name="triage">The triage.</param>
        public bool IsToBeAsked(FlowInstance triage)
            => _held[triage].Queue is var queue
                && (_notAsked.Contains(queue) || _waits.IsWoken(queue) || queue.Turn is { } turn && _turnWaits.IsWoken(turn.Turns));

        /// <summary>What the queue <paramref name="triage"/>, one that waits, waits in waits on: each visit, and each triage, whose turn has it asked again (<see cref="Keep"/>).</summary>
        /// <param name="triage">The triage.</param>
        public IReadOnlyList<object> WaitedOnBy(FlowInstance triage)
            => _held[triage].Queue is var queue && queue.Turn is { } turn
                ? [.. _waits.WaitedOnBy(queue), .. _turnWaits.WaitedOnBy(turn.Turns)]
                : _waits.WaitedOnBy(queue);

        /// <summary>
        /// Keeps <paramref name="triage"/> waiting, at its place among all that wait: where its triage ended in the run's own
        /// order (<see cref="FlowInstance.EndedIn"/>), which its record keeps - whenever its fix came to wait, as a join's does
        /// only once the fix it joined is done, and in whatever order a session that takes the run up finds them: no two
        /// endings share a place in that order. One that waits already stays as it is.
        /// </summary>
        /// <param name="triage">The triage.</param>
        /// <param name="wait">What its fix waits for, as it was just asked; null where it was not asked yet, or waits for its turn alone.</param>
        /// <param name="answered">The question of its bound whose answer gave it the visit that waits; null where none did.</param>
        public void Add(FlowInstance triage, FixWait? wait, FlowQuestion? answered = null)
        {
            if (!_held.ContainsKey(triage))
            {
                Put(triage, triage.EndedIn, wait);

                if (answered is not null)
                {
                    // Its record names the question still, so a session that takes the run up carries the answer out again.
                    _answered[triage] = answered;
                    triage.Tell();
                }

                Turned?.Invoke(triage);
            }
        }

        /// <summary>Lets go of <paramref name="triage"/>, which waits no more.</summary>
        /// <param name="triage">The triage.</param>
        /// <returns>The question of its bound whose answer gave it the visit that waited; null where none did.</returns>
        public FlowQuestion? Remove(FlowInstance triage)
        {
            TakeOut(triage);
            _ = _held.Remove(triage);
            var answered = AnsweredOf(triage);

            if (_answered.Remove(triage))
            {
                triage.Tell();
            }

            Turned?.Invoke(triage);
            return answered;
        }

        /// <summary>The question of its bound whose answer gave <paramref name="triage"/> a visit that waits; null where none did, or it does not wait.</summary>
        /// <param name="triage">A triage.</param>
        public FlowQuestion? AnsweredOf(FlowInstance triage) => _answered.GetValueOrDefault(triage);

        /// <summary>
        /// Told that <paramref name="instance"/> turned: what waits on it is to be asked again, and where it is a triage that
        /// waits and is no longer done, its answer no longer stands and its fix waits no more.
        /// </summary>
        /// <param name="instance">What turned.</param>
        public void TurnedBy(FlowInstance instance)
        {
            _waits.Turned(instance);
            _turnWaits.Turned(instance);

            if (instance.State != FlowInstanceState.Done && _held.ContainsKey(instance))
            {
                _ = Remove(instance);
            }
        }

        /// <summary>
        /// The queues to be asked, taken: none is to be asked any more, and none waits until kept waiting again
        /// (<see cref="Wait"/>). Of those that take turns at an issue whose visit turned, the one whose turn is next alone: the
        /// one after it is asked once it was (<see cref="NextTurn"/>).
        /// </summary>
        public IReadOnlyList<FixQueue> TakeToAsk()
        {
            var turns = _turnWaits.TakeWoken().Where(woken => !_turnWaits.Waits(woken)).Select(woken => woken.First).OfType<FixQueue>();
            List<FixQueue> taken = [.. _waits.TakeWoken().Concat(_notAsked).Concat(turns).Distinct<FixQueue>(ReferenceEqualityComparer.Instance).Where(queue => !queue.IsEmpty)];
            _notAsked.Clear();
            return taken;
        }

        /// <summary>Takes <paramref name="asked"/> as being asked now.</summary>
        /// <param name="asked">The queue.</param>
        /// <returns>The turns it is the next at; null where it waits at none, or another's turn comes before its own.</returns>
        public FixTurns? Ask(FixQueue asked)
        {
            _ = _notAsked.Remove(asked);
            return asked.Turn is { } turn && turn.Turns.First == asked ? turn.Turns : null;
        }

        /// <summary>
        /// The queue whose turn is next at <paramref name="turns"/>, once the one asked there before it was taken or waits
        /// elsewhere; null where they wait again for a visit at work, or none is left there.
        /// </summary>
        /// <param name="turns">The turns whose next was asked (<see cref="Ask"/>).</param>
        public FixQueue? NextTurn(FixTurns turns) => _turnWaits.Waits(turns) ? null : turns.First;

        /// <summary>
        /// Keeps the first of <paramref name="asked"/> waiting for <paramref name="wait"/>, as it was just asked, and every
        /// other of the queue with it; where it waits for another kind of thing now - the visit whose step reported it ended,
        /// and another fixes its issue - it goes to the queue of that, at its place, and the rest of this one is still to be asked.
        /// </summary>
        /// <param name="asked">The queue.</param>
        /// <param name="wait">What its first waits for.</param>
        /// <returns>Whether the queue waits whole.</returns>
        public bool Wait(FixQueue asked, FixWait wait)
        {
            var (at, triage) = asked.First;

            if (QueueOf(triage, wait) == asked)
            {
                Keep(asked, wait);
                return true;
            }

            TakeOut(triage);
            Put(triage, at, wait);
            return false;
        }

        /// <summary>
        /// Takes <paramref name="triage"/> out of the queue of the visit whose step reported it, where it waits in one, to be asked by
        /// itself at the next drain, at its place still: a stopped step of a visit waits for its fix, which so waits for that visit
        /// no more, whatever the others of the queue do.
        /// </summary>
        /// <param name="triage">A triage.</param>
        public void AskByItself(FlowInstance triage)
        {
            if (_held.TryGetValue(triage, out var held) && held.Queue.Visit is not null)
            {
                TakeOut(triage);
                Put(triage, held.At, null);
            }
        }

        /// <summary>Puts <paramref name="triage"/> in the queue of what it waits for, which waits for that too.</summary>
        private void Put(FlowInstance triage, long at, FixWait? wait)
        {
            var queue = QueueOf(triage, wait);
            queue.Put(at, triage);
            _held[triage] = (queue, at);

            if (wait is not { } on)
            {
                _ = _notAsked.Add(queue);
            }
            else if (queue.First.Triage == triage)
            {
                // It is the one asked for all of the queue now: the queue waits for what it waits for.
                Keep(queue, on);
                return;
            }

            if (queue.Turn is { } turn && turn.At != queue.First.At)
            {
                // Its place among those that take turns is its first's.
                turn.Turns.TakeOut(queue);
                turn.Turns.Put(queue);
            }
        }

        /// <summary>
        /// Keeps <paramref name="queue"/> waiting for <paramref name="wait"/>, what its first waits for, in the place of what it
        /// waited for. A visit whose step reported it, the queue waits on itself; for one that fixes what its own would, it
        /// takes its turn at that issue, and the turns there wait on the visit, and on the triage that tells it fixes the issue
        /// - the queue itself on the triage that tells its own visit would.
        /// </summary>
        private void Keep(FixQueue queue, FixWait wait)
        {
            _waits.Forget(queue);
            LeaveItsTurn(queue);

            if (wait.Shared is not { } issue)
            {
                _waits.Wait(queue, [wait.Visit]);
                return;
            }

            if (!_turnsAt.TryGetValue(issue, out var turns))
            {
                _turnsAt[issue] = turns = new(issue);
            }

            turns.Put(queue);
            _turnWaits.Forget(turns);
            _turnWaits.Wait(turns, wait.Through is { } through ? [wait.Visit, through] : [wait.Visit]);

            if (wait.Named is { } named)
            {
                _waits.Wait(queue, [named]);
            }
        }

        /// <summary>Takes <paramref name="queue"/> out of the turns it waits at, where it waits at any, and lets go of those turns where none is left there.</summary>
        private void LeaveItsTurn(FixQueue queue)
        {
            if (queue.Turn is not { Turns: var turns })
            {
                return;
            }

            turns.TakeOut(queue);

            if (turns.First is null)
            {
                _turnWaits.Forget(turns);
                _ = _turnsAt.Remove(turns.Issue);
            }
        }

        /// <summary>Takes <paramref name="triage"/> out of its queue, and lets go of the queue where none is left in it.</summary>
        private void TakeOut(FlowInstance triage)
        {
            var (queue, at) = _held[triage];
            var asked = queue.First.Triage == triage;
            queue.TakeOut(at);

            if (!queue.IsEmpty)
            {
                if (asked && queue.Visit is null)
                {
                    // What the one asked for all of them waited for may be its own alone - an issue named after its, which a
                    // visit at work fixes: the next of them is asked for itself.
                    _waits.Forget(queue);
                    LeaveItsTurn(queue);
                    _ = _notAsked.Add(queue);
                }

                return;
            }

            _waits.Forget(queue);
            LeaveItsTurn(queue);
            _ = _notAsked.Remove(queue);
            _ = queue.Visit is { } visit ? _ofVisit.Remove(visit) : _ofIssue.Remove(queue.Issue!.Value);
        }

        /// <summary>The queue of what <paramref name="triage"/> waits for: its reporter's visit, or else its issue.</summary>
        private FixQueue QueueOf(FlowInstance triage, FixWait? wait)
        {
            if (wait is { OfItsReporter: true, Visit: var visit })
            {
                return _ofVisit.TryGetValue(visit, out var reported) ? reported : _ofVisit[visit] = new(visit, null);
            }

            var issue = triage.Issue!.Key();
            return _ofIssue.TryGetValue(issue, out var same) ? same : _ofIssue[issue] = new(null, issue);
        }
    }

    /// <summary>Takes <paramref name="asked"/> among what the run's questions are found by, as it is raised or read back.</summary>
    private void Hold(FlowQuestion asked)
    {
        var at = _questions.Count - 1;
        _answers += asked.Given.Count;
        _ = _questionsById.TryAdd(asked.Id, (asked, at));

        if (!_questionsOf.TryGetValue(asked.Instance, out var held))
        {
            _questionsOf[asked.Instance] = held = [];
        }

        held.Add(asked);
        Answered(asked, asked.State == "answered" ? 1 : 0);

        if (_open.Contains(asked.Id))
        {
            HoldOpen(asked, at, open: true);
        }
    }

    /// <summary>
    /// Turns <paramref name="asked"/> to <paramref name="state"/> - <c>open</c>, <c>answered</c> or <c>withdrawn</c> - and
    /// keeps how many of its instance's questions stand answered by it: the one writer of a question's state on the loop.
    /// </summary>
    private void SetState(FlowQuestion asked, string state)
    {
        var was = asked.State == "answered" ? 1 : 0;
        asked.State = state;

        if (_questionsById.TryGetValue(asked.Id, out var held) && ReferenceEquals(held.Asked, asked))
        {
            Answered(asked, (state == "answered" ? 1 : 0) - was);
        }
    }

    /// <summary>Counts <paramref name="by"/> more answered questions of <paramref name="asked"/>'s instance.</summary>
    private void Answered(FlowQuestion asked, int by)
    {
        Core.Work.Step();

        if (by != 0)
        {
            _answeredOf[asked.Instance] = _answeredOf.GetValueOrDefault(asked.Instance) + by;
        }
    }

    /// <summary>Keeps whether the question <paramref name="id"/> is open among what the open ones are read from.</summary>
    private void HoldOpen(string id, bool open)
    {
        Core.Work.Step();

        if (!_questionsById.TryGetValue(id, out var held))
        {
            // One opened before it is raised is kept as it is.
            return;
        }

        HoldOpen(held.Asked, held.At, open);
    }

    /// <summary>Keeps whether <paramref name="asked"/>, raised <paramref name="at"/>, is open: among the open ones, among those of its instance, and - the run's question of its budget - by itself.</summary>
    private void HoldOpen(FlowQuestion asked, int at, bool open)
    {
        _openQuestions = open ? _openQuestions.With(at, asked) : _openQuestions.Without(at, asked);

        if (open)
        {
            if (!_openOf.TryGetValue(asked.Instance, out var held))
            {
                _openOf[asked.Instance] = held = [];
            }

            held[at] = asked;
        }
        else if (_openOf.TryGetValue(asked.Instance, out var held) && held.Remove(at) && held.Count == 0)
        {
            _ = _openOf.Remove(asked.Instance);
        }

        if (asked.Kind == "runBudget")
        {
            _openBudget = open ? asked : null;
        }
        else if (asked.Kind == FlowQuestions.Disagreement)
        {
            _disagreementsTurned = true;

            if (open)
            {
                _openDisagreements[at] = asked.Id;
            }
            else
            {
                _ = _openDisagreements.Remove(at);
            }
        }
    }

    /// <summary>The question <paramref name="id"/>; null where the run raised none of it.</summary>
    /// <param name="id">The question's id; null for none.</param>
    private FlowQuestion? QuestionOf(string? id)
    {
        Core.Work.Step();
        return id is not null && _questionsById.TryGetValue(id, out var held) ? held.Asked : null;
    }

    /// <summary>The questions raised for <paramref name="instance"/>, in the order raised.</summary>
    /// <param name="instance">An instance of the run.</param>
    private IEnumerable<FlowQuestion> QuestionsOf(FlowInstance instance)
        => Core.Work.Each(_questionsOf.GetValueOrDefault(instance.Id) ?? []);

    /// <summary>The questions raised for <paramref name="instance"/> that are open, in the order raised.</summary>
    /// <param name="instance">An instance of the run.</param>
    private IEnumerable<FlowQuestion> OpenQuestionsOf(FlowInstance instance)
        => Core.Work.Each(_openOf.GetValueOrDefault(instance.Id)?.Values ?? (IEnumerable<FlowQuestion>)[]);

    /// <summary>Each declared reason step that goes on with the work of <paramref name="maker"/>, at any remove (<see cref="ResumeChain.GoingOnWith"/>): read of the definition once.</summary>
    /// <param name="maker">A declared step.</param>
    private IReadOnlyList<FlowScope.Placed> ResumersOf(FlowScope.Placed maker)
    {
        if (!_resumers.TryGetValue(maker, out var resumers))
        {
            _resumers[maker] = resumers = ResumeChain.GoingOnWith(_tree, maker);
        }

        return resumers;
    }

    /// <summary>
    /// The instance of <paramref name="group"/> or of a group around it the run made last - an item or an iteration of a loop
    /// among them, which a loop's visit makes after itself (<see cref="FlowRunKept.GroupsAt"/>); null where it made none.
    /// </summary>
    /// <param name="group">A declared group.</param>
    private FlowInstance? NewestAround(FlowScope.Placed group)
    {
        FlowInstance? newest = null;

        for (var at = group; at is not null; at = at.Parent)
        {
            if (_kept.GroupsAt(at).Newest.FirstOrDefault() is { } visit && (newest is null || visit.MadeAt > newest.MadeAt))
            {
                newest = visit;
            }
        }

        return newest;
    }

    /// <summary>
    /// Every visit of the step declared at <paramref name="place"/> that stands in <paramref name="scope"/> or in a scope
    /// within it, at any depth: looked for down the groups between the two alone, each visit of them and each of its items
    /// and iterations, by the visits each scope holds of that step alone (<see cref="FlowRunKept.PlacedIn"/>) - so no other
    /// item's visits, nor any other step's, are looked at, however many the run made.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="place">The declared step.</param>
    private IEnumerable<FlowInstance> VisitsWithin(Scope scope, FlowScope.Placed place)
    {
        var down = new Stack<FlowScope.Placed>();

        for (var at = place; at is not null && !ReferenceEquals(at, scope.Place); at = at.Parent)
        {
            down.Push(at);
        }

        IReadOnlyList<Scope> within = [scope];

        while (down.TryPop(out var next))
        {
            var visits = within.SelectMany(around => _kept.PlacedIn(around, next));

            if (down.Count == 0)
            {
                return visits;
            }

            within = [.. visits.SelectMany(ScopesOf)];
        }

        return [];
    }

    /// <summary>
    /// Every visit upstream of <paramref name="of"/> (<see cref="Upstream"/>), in the order the run made them: looked for
    /// beside it and beside each group around it, and in the iterations before its own - never in another item of a
    /// <c>forEach</c> around it, which is none of them however many there are.
    /// </summary>
    /// <param name="of">An instance of the run.</param>
    private List<FlowInstance> UpstreamOf(FlowInstance of)
    {
        var upstream = new List<FlowInstance>();

        for (var at = of; at?.DeclaredScope is { } scope; at = scope.LoopOf ?? scope.OwnGroupInstance)
        {
            foreach (var beside in scope.Visits.Keys.SelectMany(name => _kept.VisitsIn(scope, name)).Where(beside => !ReferenceEquals(beside, at)))
            {
                upstream.Add(beside);
                upstream.AddRange(ScopesOf(beside).SelectMany(VisitsWithin));
            }

            if (scope is { LoopOf: { } loop, Iteration: { } iteration })
            {
                upstream.AddRange(Core.Work.Each(loop.Children).Where(before => before.Iteration < iteration).SelectMany(VisitsWithin));
            }
        }

        return [.. upstream.Where(other => Upstream(other, of)).OrderBy(other => other.MadeAt)];
    }

    /// <summary>Every visit that stands in <paramref name="scope"/> or in a scope within it, at any depth.</summary>
    /// <param name="scope">The scope.</param>
    private IEnumerable<FlowInstance> VisitsWithin(Scope scope)
    {
        var pending = new Stack<Scope>([scope]);

        while (pending.TryPop(out var at))
        {
            foreach (var visit in at.Visits.Keys.SelectMany(name => _kept.VisitsIn(at, name)))
            {
                yield return visit;

                foreach (var within in ScopesOf(visit))
                {
                    pending.Push(within);
                }
            }
        }
    }
}
