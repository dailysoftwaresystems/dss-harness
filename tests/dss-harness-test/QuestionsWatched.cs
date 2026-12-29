using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A run's records, each write passed on, and a wait for what a question of the run holds once written: how a row that ends a
/// session at a moment of its own - a crash as a step runs, an answer beside the session - has the run's questions hold what it
/// goes on from first. A question is on the disk as its step raises it, and what the advisor says of it is written later, on
/// the loop's turn after the advisor answers on a thread of its own: another step's start says nothing of either, so a row
/// that waited for the start alone met the one or the other by the machine's load.
/// </summary>
/// <param name="starts">The starts of the run's runner, which hold each wait (<see cref="StepStarts"/>).</param>
/// <param name="inner">The records written through.</param>
internal sealed class QuestionsWatched(StepStarts starts, IFlowRecords inner) : RecordsOver(inner)
{
    private readonly List<(string Question, Func<FlowQuestionEntry, bool> Holds, TaskCompletionSource<FlowQuestionEntry> Seen)> _waits = [];

    /// <summary>The run's questions as they were written last.</summary>
    private IReadOnlyList<FlowQuestionEntry> _written = [];

    /// <summary>
    /// Completes once <paramref name="question"/> stands written open, owing no recommendation - given one, or said not to
    /// obtain any - so a person's answer to it is taken between two sessions too (<see cref="FlowAnswerRules.OwesRecommendation"/>).
    /// </summary>
    /// <param name="question">The question's id.</param>
    public RunWait<FlowQuestionEntry> AnswerableAsync(string question)
        => WrittenAsync(
            question,
            entry => entry.State == "open" && !FlowAnswerRules.OwesRecommendation(entry.Kind, entry.Recommendation, entry.Questions.Count),
            "written open with its recommendation settled");

    /// <summary>Completes once <paramref name="question"/> is written - or stands written - as <paramref name="holds"/> says.</summary>
    /// <param name="question">The question's id.</param>
    /// <param name="holds">What its entry holds.</param>
    /// <param name="said">What it holds, as a failure says it.</param>
    public RunWait<FlowQuestionEntry> WrittenAsync(string question, Func<FlowQuestionEntry, bool> holds, string said)
    {
        var seen = new TaskCompletionSource<FlowQuestionEntry>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_waits)
        {
            _waits.Add((question, holds, seen));
            Tell();
        }

        return starts.Until(seen.Task, $"the question '{question}' was never {said}");
    }

    /// <inheritdoc/>
    public override void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
    {
        base.Question(questions, refused);

        lock (_waits)
        {
            _written = questions;
            Tell();
        }
    }

    /// <summary>Ends each wait the questions written last hold; called under the guard.</summary>
    private void Tell()
    {
        foreach (var (question, holds, seen) in _waits)
        {
            if (_written.FirstOrDefault(entry => entry.Id == question) is { } entry && holds(entry))
            {
                _ = seen.TrySetResult(entry);
            }
        }
    }
}

/// <summary>A person's answer between two sessions, as a row gives it that goes on from its being taken.</summary>
internal static class PersonsAnswer
{
    /// <summary>
    /// Has <paramref name="engine"/> take <paramref name="answer"/> to <paramref name="question"/>, where no session of it is
    /// driven: the row fails with the reason the engine refuses it for, so a red names its cause.
    /// </summary>
    /// <param name="engine">The engine.</param>
    /// <param name="question">The question's id.</param>
    /// <param name="answer">The answer.</param>
    /// <param name="text">The text given with it, where it takes one.</param>
    /// <param name="through">How the person gave it; null where not said.</param>
    public static void Takes(this FlowCoordinator engine, string question, string answer, string? text = null, string? through = null)
    {
        var taken = engine.TryAnswer(question, answer, text, out var problem, through);

        Assert.True(taken, problem);
    }
}
