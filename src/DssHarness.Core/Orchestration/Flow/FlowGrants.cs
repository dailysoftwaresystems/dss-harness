namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What one answer grants past a step's own bound.</summary>
public enum FlowGrant
{
    /// <summary>One more iteration of the repeat the question is about.</summary>
    Iteration,

    /// <summary>One more visit of the handler the question names, in the scope its source ended in.</summary>
    Visit,

    /// <summary>One more visit of the recovery, for the step the question is about: that answer's own, past the bound it is made on.</summary>
    Recovery,
}

/// <summary>What one answer granted past a bound, as the run's records hold it (<see cref="FlowGrants.In"/>).</summary>
/// <param name="Question">The question answered.</param>
/// <param name="About">The instance it is about.</param>
/// <param name="Grant">What the answer granted.</param>
/// <param name="Handler">The handler a visit is of; null for every other grant.</param>
/// <param name="Beforehand">Whether the workflow gave the answer beforehand, with no person asked (<see cref="FlowGrants.Beforehand"/>).</param>
public readonly record struct FlowGranted(string Question, string About, FlowGrant Grant, string? Handler, bool Beforehand);

/// <summary>
/// What a run's bounds were granted past their own, and where the records keep it: each answer that grants one more -
/// a repeat's <c>more</c> or <c>fix</c> one more iteration of that repeat, a <c>pause</c> step's option that gives
/// another round (<c>anotherRound</c>) one more of the repeat around it, a handler's one more visit of that handler in
/// the scope its source ended in, the recovery's one more visit of it - every one of them
/// in <c>questions.jsonl</c>, and each iteration a plan update added to a loop at its bound, in the update's entry. The
/// one owner the engine applies an answer by and counts the answers back by at a resume, and the facts count what is
/// left by, so the most they say is left is what the engine allows.
/// </summary>
public static class FlowGrants
{
    /// <summary>The kinds of question whose answers can grant past a bound.</summary>
    public static readonly IReadOnlyList<string> Granting = ["loopBound", "visitBound", "recoveryBound"];

    /// <summary>What <paramref name="answer"/> to a question of <paramref name="kind"/> grants past a bound; null where it grants nothing.</summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="answer">The answer, as the question's options spell it.</param>
    public static FlowGrant? Of(string kind, string answer)
        => (kind, answer) switch
        {
            ("loopBound", "more" or FlowQuestions.Fix) => FlowGrant.Iteration,
            ("visitBound", "more" or FlowQuestions.Fix) => FlowGrant.Visit,
            ("recoveryBound", "more" or FlowQuestions.Fix) => FlowGrant.Recovery,
            _ => null,
        };

    /// <summary>Whether an answer to <paramref name="question"/> can grant past a bound: one of a kind that asks at one (<see cref="Granting"/>), or of a <c>pause</c> step's an option of which gives the loop around it another round.</summary>
    /// <param name="question">The question.</param>
    public static bool CanGrant(FlowQuestionEntry question)
    {
        ArgumentNullException.ThrowIfNull(question);

        return question.Loop is not null || Granting.Contains(question.Kind, StringComparer.Ordinal);
    }

    /// <summary>Whether <paramref name="answer"/> is one of <paramref name="options"/> that has the loop around the step that asks go round once more.</summary>
    /// <param name="options">The answers the question takes, as its record holds them.</param>
    /// <param name="answer">The answer.</param>
    internal static bool GivesARound(IReadOnlyList<FlowQuestionOption> options, string answer)
        => options.Any(option => option.Round == true && string.Equals(option.Answer, answer, StringComparison.Ordinal));

    /// <summary>
    /// Whether one of the answers a question of <paramref name="kind"/> holds is the one that grants what it says: the one the
    /// run carried out. A bound is widened as its answer is taken, by the answer given first, and stays so whatever that is
    /// changed to - the iteration or the visit it gave was made on it -, so one given to change another grants nothing there.
    /// The recovery's visit is made as it is taken up, on the answer that stands then, so there the one no other replaced
    /// grants. The one rule the engine counts a run's grants back by at a resume, and the facts by.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="changed">Whether the answer was given to change one the question held.</param>
    /// <param name="replaced">Whether a later answer replaced it.</param>
    public static bool Grants(string kind, bool changed, bool replaced) => kind == "recoveryBound" ? !replaced : !changed;

    /// <summary>
    /// How many more an answer given beforehand, <paramref name="answer"/>, will still grant past a bound of
    /// <paramref name="kind"/> with no person asked, once <paramref name="given"/> of it were given where the bound is
    /// counted: its times less those (<see cref="FlowAnswer.Counted"/>); none where it grants nothing.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="answer">The answer, as the workflow gives it.</param>
    /// <param name="given">How many of it were given already.</param>
    public static int Beforehand(string kind, FlowAnswer answer, int given)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return Of(kind, answer.Answer) is null ? 0 : Math.Max(0, answer.Counted() - given);
    }

    /// <summary>
    /// Whether <paramref name="update"/> added an iteration to the repeat instance <paramref name="loop"/> that stands: its
    /// <c>addedIteration</c> is an iteration of that loop's own visit, as the run's instances hold it
    /// (<see cref="FlowInstanceTree.LoopOf"/>) - never a round added to a work-item group that stands in one of its
    /// iterations - and no later update took it back before it was made (<see cref="FlowUpdateEntry.StandingIteration"/>).
    /// </summary>
    /// <param name="update">The plan update's entry.</param>
    /// <param name="loop">The repeat's own instance id.</param>
    /// <param name="ids">The run's instances, which hold what the update added (<see cref="FlowInstanceTree.Of"/>).</param>
    public static bool AddedTo(FlowUpdateEntry update, string loop, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(ids);

        return update.StandingIteration is { } added
            && ids.Reads(added)
            && ids.IterationOf(added) is not null
            && string.Equals(ids.LoopOf(added), loop, StringComparison.Ordinal);
    }

    /// <summary>The repeat's own instance <paramref name="update"/> added an iteration to that stands (<see cref="AddedTo"/>): the loop of what it added, where that is one; null where it added none.</summary>
    internal static string? LoopAddedTo(FlowUpdateEntry update, FlowInstanceTree ids)
        => update.StandingIteration is { } added && ids.Reads(added) && ids.LoopOf(added) is { } loop && AddedTo(update, loop, ids) ? loop : null;

    /// <summary>
    /// Every grant the answers <paramref name="questions"/> holds gave (<see cref="Grants"/>), in the order given: the
    /// question, the instance it is about, what the answer grants, the handler a visit is of, and whether the workflow gave
    /// the answer beforehand.
    /// </summary>
    /// <param name="questions">The run's questions and answers; null where it holds none.</param>
    public static IEnumerable<FlowGranted> In(FlowQuestionsFile? questions)
    {
        foreach (var asked in questions?.Questions ?? [])
        {
            // One round of the loop for the question, whichever of its answers asked for it and whatever that was changed to.
            if (asked.Loop is { } loop && asked.Answers.FirstOrDefault(given => GivesARound(asked.Options, given.Answer)) is { } round)
            {
                yield return new(asked.Id, loop, FlowGrant.Iteration, Handler: null, round.By?.Who == "configuration");
            }

            if (asked.RaisedBy?.Step is not { } about)
            {
                continue;
            }

            foreach (var given in asked.Answers)
            {
                if (Of(asked.Kind, given.Answer) is { } grant && Grants(asked.Kind, changed: given.Update is not null, replaced: given.ReplacedAt is not null))
                {
                    yield return new(asked.Id, about, grant, asked.Handler, given.By?.Who == "configuration");
                }
            }
        }
    }

    /// <summary>
    /// The questions about a failure whose answer that stands is <c>fix</c>: a failed visit of the recovery that says its next is
    /// owed is given that next by it, past the bound where that is met.
    /// </summary>
    /// <param name="questions">The run's questions and answers; null where it holds none.</param>
    internal static HashSet<string> FailuresFixed(FlowQuestionsFile? questions)
        => Work.Each(questions?.Questions ?? [])
            .Where(asked => asked is { Kind: "failure", Answers: [.., { Answer: FlowQuestions.Fix }] })
            .Select(asked => asked.Id)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// How many iterations past its own bound each repeat instance was granted, by the repeat's own instance id: each
    /// <c>more</c> its bound was answered, each other round a <c>pause</c> step's answer gave it, and each iteration a plan update added to it. One look at each answer and each
    /// update, however many loops the run holds.
    /// </summary>
    /// <param name="questions">The run's questions and answers; null where it holds none.</param>
    /// <param name="updates">The run's plan updates; null where it holds none.</param>
    /// <param name="ids">The run's instances, which hold what each update added (<see cref="FlowInstanceTree.Of"/>).</param>
    public static IReadOnlyDictionary<string, int> Iterations(FlowQuestionsFile? questions, FlowUpdatesFile? updates, FlowInstanceTree ids)
        => Work.Each(In(questions)).Where(granted => granted.Grant == FlowGrant.Iteration).Select(granted => granted.About)
            .Concat(Work.Each(updates?.Updates ?? []).Select(update => LoopAddedTo(update, ids)).OfType<string>())
            .GroupBy(loop => loop, StringComparer.Ordinal)
            .ToDictionary(loop => loop.Key, loop => loop.Count(), StringComparer.Ordinal);
}
