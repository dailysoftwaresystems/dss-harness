namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The run's questions as its records were last told them, with every answer handed over that the run refused: the one owner
/// of what a write of them says. A question tells of itself as it changes (<see cref="Told"/>), so saying them costs the
/// questions changed since they were last said, never the run's, and they are handed on whole by value.
/// </summary>
internal sealed class FlowQuestionsSaid
{
    /// <summary>The questions that changed since they were last said, each once, in the order each first did.</summary>
    private readonly List<FlowQuestion> _changed = [];

    /// <summary>The same questions, to tell one of them.</summary>
    private readonly HashSet<FlowQuestion> _waiting = [];

    /// <summary>The answers refused since they were last said, in the order refused.</summary>
    private readonly List<FlowRefusedAnswer> _refused = [];

    /// <summary>The questions given an answer since they were last taken (<see cref="TakeAnswered"/>), one a session took up answered among them.</summary>
    private List<FlowQuestion> _answered = [];

    private FlowQuestionsFile _said = FlowQuestionsFile.Begun(string.Empty);

    /// <summary>
    /// Takes up the questions a session goes on with as their record holds them, before any is held (<see cref="Hold"/>):
    /// each is said again only once it changes.
    /// </summary>
    /// <param name="questions">Every question the run raised, in the order raised.</param>
    /// <param name="refused">Every answer handed over that the run refused; null where none was.</param>
    public void GoOnWith(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
    {
        ArgumentNullException.ThrowIfNull(questions);
        _said = _said with { Questions = RecordEntries<FlowQuestionEntry>.Over(questions), Refused = refused is null ? null : RecordEntries<FlowRefusedAnswer>.Over(refused) };
    }

    /// <summary>Holds <paramref name="question"/>, which tells of itself from here on: one just raised is told at once, and one a record holds only once it changes.</summary>
    /// <param name="question">The question.</param>
    public void Hold(FlowQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        question.Said = this;

        if (_said.Of(question.Id) is null)
        {
            Told(question);
        }
        else if (question.Given.Count > 0)
        {
            _answered.Add(question);
        }
    }

    /// <summary>Takes it that <paramref name="question"/> changed: the next time the questions are said, it is said as it stands then.</summary>
    /// <param name="question">The question.</param>
    public void Told(FlowQuestion question)
    {
        if (_waiting.Add(question))
        {
            _changed.Add(question);
        }

        if (question.Given.Count > 0)
        {
            _answered.Add(question);
        }
    }

    /// <summary>Each question given an answer since this was last asked, one whose answer was changed among them, in the order it was.</summary>
    public IReadOnlyList<FlowQuestion> TakeAnswered()
    {
        if (_answered.Count == 0)
        {
            return [];
        }

        var answered = _answered;
        _answered = [];
        return answered;
    }

    /// <summary>Adds <paramref name="answer"/>, one the run did not take, to those it refused.</summary>
    /// <param name="answer">The answer, with why.</param>
    public void Refuse(FlowRefusedAnswer answer) => _refused.Add(answer);

    /// <summary>What the run did with the inbox entry <paramref name="inbox"/>, as it was last said (<see cref="FlowQuestionsFile.Weighed"/>).</summary>
    /// <param name="inbox">The entry's id.</param>
    public (FlowQuestionEntry? Took, FlowRefusedAnswer? Refused) Weighed(string inbox) => _said.Weighed(inbox);

    /// <summary>Says each question that changed as it stands, in its place or after every other, and each answer refused: the questions whole, every other as it was said before.</summary>
    public FlowQuestionsFile Say()
    {
        if (_changed.Count + _refused.Count > 0)
        {
            _said = _said.With(new FlowQuestionsChange(default, [.. _changed.Select(question => question.ToEntry())], [.. _refused]));
            _changed.Clear();
            _waiting.Clear();
            _refused.Clear();
        }

        return _said;
    }
}
