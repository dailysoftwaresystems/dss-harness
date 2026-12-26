using DssHarness.Core.Agents;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// The notes sent to the agents of the run's work items (<see cref="FlowNote"/>), and the one way each is given: a message into
/// the conversation of a step that writes its work item's code (<see cref="WritesItsItem"/>) - as the note arrives where one
/// is at work, else as the next such step starts. That a step was given one, as it is written to its agent (<see cref="NoteWritten"/>), is a line of that step's own log of its tellings
/// (<see cref="FlowStepTold.ByMessage"/>) and nowhere else; a note no agent took is taken out of it (<see cref="UntakenBy"/>)
/// and waits again.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The run's notes as they were last read; null where none was.</summary>
    private FlowNotesFile? _notes;

    /// <summary>What became of each of <see cref="_notes"/>, made as the loop first asks; null until then.</summary>
    private NotesGiven? _notesGiven;

    /// <summary>
    /// Takes the run's notes as they stand: before a session is driven as they are, and while one is through its loop, which
    /// gives each new one to the step at work on its work item, or keeps it for the next that is.
    /// </summary>
    /// <param name="notes">Every note of the run.</param>
    public void TakeNotes(FlowNotesFile notes)
    {
        ArgumentNullException.ThrowIfNull(notes);

        if (_driven)
        {
            _ = PostToTheLoop(new Message(null!, null, null, Notes: notes));
        }
        else
        {
            _notes = notes;
        }
    }

    /// <summary>Takes the notes a message brought: each new one given at once where a step at work on its work item can take it.</summary>
    private void NotesArrived(FlowNotesFile notes)
    {
        if (notes.Notes.Count <= (_notes?.Notes.Count ?? 0))
        {
            return;
        }

        _notes = notes;

        // One look at each step at work, however many notes came: each takes what waits for its own work item.
        foreach (var step in _kept.Running.OrderBy(instance => instance.MadeAt).ToList())
        {
            GiveTheNotes(step);
        }
    }

    /// <summary>
    /// Whether <paramref name="instance"/> writes the code of the work item it is a step of, in the one conversation or another
    /// of the item's own agent: the steps notes are given to. A reviewer, and every other step that only reads, is none, so
    /// what it finds is its own.
    /// </summary>
    /// <param name="instance">The step.</param>
    private bool WritesItsItem(FlowInstance instance)
        => instance.Step.Type == "reason" && WorkingOf(instance).Step.Access == "write" && RunItems.ItemOf(instance.Id) is not null;

    /// <summary>
    /// Gives <paramref name="instance"/>, where its attempt is at work on its work item's code, every note that waits for that
    /// item, in the order sent: each posted into its conversation, which no other step takes it from meanwhile. It is recorded as
    /// given once it is written to the agent (<see cref="NoteWritten"/>), for a launch that starts is written nothing yet: till
    /// then the run's records say it waits, so a crash or a stop leaves it waiting. One its conversation does not take, for it
    /// ended, waits on.
    /// </summary>
    /// <param name="instance">The step.</param>
    private void GiveTheNotes(FlowInstance instance)
    {
        if (_notes is null || instance is not { State: FlowInstanceState.Running, Draining: false, Telling: { } telling } || !WritesItsItem(instance))
        {
            return;
        }

        foreach (var note in Given().WaitingFor(RunItems.CarriersOf(instance.Id)))
        {
            if (!telling.Post(instance.Attempt, note.Id, note.Message(), AgentMessageKind.Note))
            {
                break;
            }

            Given().Give(note, instance.Id, instance.Attempt);
        }
    }

    /// <summary>
    /// Records on <paramref name="instance"/> that the note <paramref name="id"/> names was written to the agent of its attempt
    /// <paramref name="attempt"/>: once, however many launches of the attempt wrote it, and not where it was handed back since
    /// and waits again.
    /// </summary>
    /// <param name="instance">The step, as the visit that holds its attempts now (<see cref="AttemptsHolderOf"/>).</param>
    /// <param name="attempt">The attempt it was posted to.</param>
    /// <param name="id">The note's id.</param>
    private void NoteWritten(FlowInstance instance, int attempt, string id)
    {
        if (_notesGiven?.NoteGivenTo(id, instance.Id, attempt) is not { } note || instance.Tellings.Stands(id, FlowStepTold.ByMessage))
        {
            return;
        }

        instance.ToldAlso(new FlowStepTold(id, _clock.GetUtcNow(), FlowStepTold.ByMessage) { Attempt = attempt });
        Record(
            FlowChangeKind.Step,
            instance,
            from: instance.State,
            to: instance.State,
            attempt: attempt,
            detail: $"given note {id} from {note.Sender}");
    }

    /// <summary>Lets each of <paramref name="ids"/> that is a note's, and was taken out of <paramref name="instance"/>'s tellings, wait again.</summary>
    /// <param name="instance">The step whose agent never took it.</param>
    /// <param name="ids">What was handed back.</param>
    private void NotesTakenBack(FlowInstance instance, IEnumerable<string> ids)
    {
        foreach (var id in ids.Where(id => FlowNote.IsId(id) && !instance.Tellings.Stands(id, FlowStepTold.ByMessage)))
        {
            _notesGiven?.TakeBack(id);
        }
    }

    /// <summary>
    /// Takes out of <paramref name="instance"/>'s tellings each note the attempt a crash cut off was posted and its stream does
    /// not show its agent read (<see cref="FlowCutAttempt.MessagesRead"/>), so it is given again; where the stream does not say,
    /// each of the attempt's, for one given twice is told by its id and one given never is lost. One the stream shows read and no
    /// telling says, for the crash came before the loop recorded it, is recorded as given to that attempt.
    /// </summary>
    /// <param name="instance">The step.</param>
    /// <param name="attempt">The attempt cut off.</param>
    /// <param name="cut">What its records say of it.</param>
    private void NotesTheCutAttemptNeverRead(FlowInstance instance, int attempt, FlowCutAttempt? cut)
    {
        foreach (var told in instance.ToldEntries.Where(told => FlowNote.IsId(told.Update) && told.Attempt == attempt && cut?.MessagesRead.Contains(told.Update) != true).ToList())
        {
            _ = instance.TellingTakenOut(told.Update, FlowStepTold.ByMessage, _clock.GetUtcNow());
            NotesTakenBack(instance, [told.Update]);
        }

        foreach (var id in cut?.MessagesRead.Where(id => FlowNote.IsId(id) && !instance.Tellings.Stands(id, FlowStepTold.ByMessage)).OrderBy(id => id.Length).ThenBy(id => id, StringComparer.Ordinal).ToList() ?? [])
        {
            instance.ToldAlso(new FlowStepTold(id, _clock.GetUtcNow(), FlowStepTold.ByMessage) { Attempt = attempt });
            _notesGiven?.Give(id, instance.Id, attempt);
        }
    }

    /// <summary>
    /// What <paramref name="instance"/>'s agent is told, where its conversation begins anew, of the notes its work item's code was
    /// written with before; null where there is none, and for a step no note is given to.
    /// </summary>
    /// <param name="instance">The step.</param>
    private string? NotesBefore(FlowInstance instance)
        => _notes is null || !WritesItsItem(instance)
            ? null
            : FlowNote.Before(Given().GivenBefore(RunItems.CarriersOf(instance.Id), instance.Id, instance.Attempt));

    /// <summary>What became of each note, read once of every step's tellings and kept from then on; those that came since are added as they are asked for.</summary>
    private NotesGiven Given()
    {
        if (_notesGiven is null)
        {
            _notesGiven = new NotesGiven();

            foreach (var step in Core.Work.Each(_created))
            {
                foreach (var told in step.ToldEntries.Where(told => FlowNote.IsId(told.Update)))
                {
                    _notesGiven.Given[told.Update] = (step.Id, told.Attempt ?? 0);
                }
            }
        }

        _notesGiven.Take(_notes!.Notes);
        return _notesGiven;
    }

    /// <summary>The notes by the work item each is for: those that wait, and to which attempt of which step each other was given.</summary>
    private sealed class NotesGiven
    {
        private readonly Dictionary<string, SortedDictionary<int, FlowNote>> _all = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SortedDictionary<int, FlowNote>> _waiting = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (int Place, FlowNote Note)> _byId = new(StringComparer.Ordinal);

        /// <summary>The step, and the attempt of it, each note given was given to.</summary>
        public Dictionary<string, (string Step, int Attempt)> Given { get; } = new(StringComparer.Ordinal);

        /// <summary>Takes in what <paramref name="notes"/> hold past what it holds already.</summary>
        public void Take(IReadOnlyList<FlowNote> notes)
        {
            for (var place = _byId.Count; place < notes.Count; place++)
            {
                Core.Work.Step();
                var note = notes[place];
                _byId[note.Id] = (place, note);
                Of(_all, note)[place] = note;

                if (!Given.ContainsKey(note.Id))
                {
                    Of(_waiting, note)[place] = note;
                }
            }
        }

        /// <summary>The notes that wait for the work item <paramref name="carriers"/> carry, in the order sent.</summary>
        public IReadOnlyList<FlowNote> WaitingFor(IReadOnlyList<string> carriers) => InOrder(_waiting, carriers);

        /// <summary>The notes given before to a step of the work item <paramref name="carriers"/> carry, but for those given to the attempt that asks.</summary>
        public IReadOnlyList<FlowNote> GivenBefore(IReadOnlyList<string> carriers, string step, int attempt)
            => [.. InOrder(_all, carriers).Where(note => Given.TryGetValue(note.Id, out var to) && to != (step, attempt))];

        /// <summary>Keeps that <paramref name="note"/> was given.</summary>
        public void Give(FlowNote note, string step, int attempt)
        {
            Given[note.Id] = (step, attempt);
            _ = Of(_waiting, note).Remove(_byId[note.Id].Place);
        }

        /// <summary>The note <paramref name="id"/> names, where it was given to that attempt of that step; null where it waits, or was given elsewhere since.</summary>
        public FlowNote? NoteGivenTo(string id, string step, int attempt)
            => Given.TryGetValue(id, out var to) && to == (step, attempt) && _byId.TryGetValue(id, out var held) ? held.Note : null;

        /// <summary>Keeps that the note <paramref name="id"/> names was given, where it is one of those held.</summary>
        public void Give(string id, string step, int attempt)
        {
            if (_byId.TryGetValue(id, out var held))
            {
                Give(held.Note, step, attempt);
            }
        }

        /// <summary>Lets the note <paramref name="id"/> names wait again.</summary>
        public void TakeBack(string id)
        {
            if (Given.Remove(id) && _byId.TryGetValue(id, out var held))
            {
                Of(_waiting, held.Note)[held.Place] = held.Note;
            }
        }

        private static SortedDictionary<int, FlowNote> Of(Dictionary<string, SortedDictionary<int, FlowNote>> by, FlowNote note)
            => by.TryGetValue(note.To.Item, out var held) ? held : by[note.To.Item] = [];

        private static IReadOnlyList<FlowNote> InOrder(Dictionary<string, SortedDictionary<int, FlowNote>> by, IReadOnlyList<string> carriers)
            => [.. carriers.Select(carrier => by.GetValueOrDefault(carrier)).OfType<SortedDictionary<int, FlowNote>>().SelectMany(held => held).OrderBy(held => held.Key).Select(held => held.Value)];
    }
}
