namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// Which steps stand still for a person's answer about an older issue, as the run holds them: what the question says of it
/// (<see cref="FlowQuestion.WhatWaits"/>), read from what each step waits for and never from the triage's answer.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The triages whose step may wait for another answer than it was last said to, or for one no more (<see cref="SayWhatWaitsForAnswers"/>).</summary>
    private readonly HashSet<FlowInstance> _answersTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether the session's start had an open question say anew which steps stand still for its answer: the process before ended after
    /// that turned and before the question said so. The session goes on for it, else its write would never be made, and the question
    /// would name a step that waits no more for as long as it is open.
    /// </summary>
    private bool _askSaidAnewAtStart;

    /// <summary>For each triage whose step waits for a person's answer about an issue, the triage that asks it.</summary>
    private readonly Dictionary<FlowInstance, FlowInstance> _answerWaitedFor = new(ReferenceEqualityComparer.Instance);

    /// <summary>For each triage that asks a person, the steps that wait for the answer, each with how many of its issues do.</summary>
    private readonly Dictionary<FlowInstance, (FlowMadeOrder.Stored Steps, Dictionary<FlowInstance, int> Issues)> _waitForAnswer = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The triage that asks a person the answer <paramref name="triage"/>'s step waits for: its own, or the one whose decision settles its issue
    /// (<see cref="FixSourceOf"/>). Null where its issue does not keep that step (<see cref="FlowInstance.WaitsForIssues"/>), or nobody is asked.
    /// </summary>
    /// <param name="triage">A triage.</param>
    private FlowInstance? AnswerWaitedFor(FlowInstance triage)
        => triage.RaisedBy is { WaitsForIssues: not null } step
            && _unsettled.TryGetValue(step, out var left)
            && left.Holds(triage)
            && FixSourceOf(triage).Source is { } asks
            && OpenAskOf(asks) is not null
                ? asks
                : null;

    /// <summary>
    /// Has every open question about an older issue weighed once as the run is taken up: the process before may have ended after a step waited no more
    /// and before the question said so, and nothing of the issue turns again in this session to have it said.
    /// </summary>
    private void WeighEveryOpenAsk() => _answersTurned.UnionWith(Work.Each(_kept.Triages).Where(triage => OpenAskOf(triage) is not null));

    /// <summary>
    /// Has each open question about an older issue say which steps stand still for its answer, where that turned since it was last said: a step stops on a
    /// repeat of the issue, one goes on, or a plan update's hold has it wait for none. Each triage that turned is read once, and each question said by the first
    /// step and how many more, so it costs what turned, never every step that waits. A triage that turned and asks itself has its question said whatever
    /// this session counted for it: what the question says may be an earlier session's word (<see cref="WeighEveryOpenAsk"/>).
    /// </summary>
    private void SayWhatWaitsForAnswers()
    {
        if (_answersTurned.Count == 0 || EndsHere)
        {
            return;
        }

        var asking = new HashSet<FlowInstance>(ReferenceEqualityComparer.Instance);

        foreach (var triage in Work.Each(_answersTurned))
        {
            var now = AnswerWaitedFor(triage);

            if (OpenAskOf(triage) is not null)
            {
                _ = asking.Add(triage);
            }

            if (_answerWaitedFor.Remove(triage, out var was))
            {
                Count(was, triage.RaisedBy!, -1);
                _ = asking.Add(was);
            }

            if (now is not null)
            {
                _answerWaitedFor[triage] = now;
                Count(now, triage.RaisedBy!, 1);
                _ = asking.Add(now);
            }
        }

        _answersTurned.Clear();
        var said = false;

        foreach (var asks in asking.OrderBy(triage => triage.MadeAt))
        {
            if (OpenAskOf(asks) is { } question)
            {
                var waiting = _waitForAnswer.GetValueOrDefault(asks).Steps;
                said |= QuestionOf(question)!.SayWhatWaits(waiting?.Oldest?.Spelling, Math.Max(0, (waiting?.Count ?? 0) - 1));
            }
        }

        if (said)
        {
            _askSaidAnewAtStart |= _starting;
            WriteQuestions();
        }

        void Count(FlowInstance asks, FlowInstance step, int by)
        {
            if (!_waitForAnswer.TryGetValue(asks, out var held))
            {
                _waitForAnswer[asks] = held = (new(), new(ReferenceEqualityComparer.Instance));
            }

            var issues = held.Issues.GetValueOrDefault(step) + by;

            if (issues > 0)
            {
                held.Issues[step] = issues;
                held.Steps.Put(step);
                return;
            }

            _ = held.Issues.Remove(step);
            held.Steps.TakeOut(step);

            if (held.Issues.Count == 0)
            {
                _ = _waitForAnswer.Remove(asks);
            }
        }
    }
}
