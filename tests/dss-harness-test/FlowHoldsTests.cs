using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// What holds each step of a run that has not started, kept with who is told (<see cref="FlowHolds{TStep}"/>): a step is
/// asked again only as the cause it was filed under turns, or as it turns itself, and one nothing holds at each walk; so a
/// walk over many held steps costs what turned, never every step that waits.
/// </summary>
public sealed class FlowHoldsTests
{
    /// <summary>A step of a run, by its name.</summary>
    /// <param name="Name">Its name.</param>
    private sealed record Step(string Name);

    /// <summary>How a step that waits for another to end is held.</summary>
    private static readonly FlowHeldAs Behind = new(FlowWaitClass.Ordinary, BehindAStep: true);

    /// <summary>
    /// A step is asked as it is kept; one filed under a cause is asked again only once that cause turns, once every step is
    /// (what holds a class of them turned), or once something of its scope turns; one nothing holds is asked at each walk;
    /// and one let go is asked no more. What an asking freed and the words it turned are each taken once, and what is held
    /// says its words.
    /// </summary>
    [Fact]
    public void AHeldStep_IsAskedAgainOnlyAsWhatHoldsItTurns()
    {
        var (ready, onCause, onOther) = (new Step("ready"), new Step("on-cause"), new Step("on-other"));
        var (cause, other) = (new object(), new object());
        var holds = new FlowHolds<Step>();

        foreach (var step in new[] { ready, onCause, onOther })
        {
            holds.Track(step, kept: true);
        }

        Assert.Equal([ready, onCause, onOther], holds.ToAsk());
        holds.File(ready, [], null, "top");
        holds.File(onCause, ["waits"], cause, "top");
        holds.File(onOther, ["waits too"], other, "inner");

        Assert.Equal([onCause, onOther], holds.Filed);
        Assert.Equal([ready], holds.TakeFreed());
        Assert.Equal([ready, onCause, onOther], holds.TakeTurned());
        Assert.Empty(holds.TakeTurned());
        Assert.Equal(["on-cause: waits", "on-other: waits too"], holds.Held.Select(held => $"{held.Step.Name}: {string.Join(", ", held.Words)}"));

        Assert.Empty(holds.HeldBy(Behind));

        // Nothing turned: the step nothing holds alone is asked.
        Assert.Equal([ready], holds.ToAsk());
        Assert.Empty(holds.Filed);

        holds.Release(cause);
        Assert.True(holds.Asks(onCause));
        Assert.False(holds.Asks(onOther));
        Assert.Equal([onCause, ready], holds.ToAsk());

        // Asked again with the same words, it turned nothing; freed, it is said freed once.
        holds.File(onCause, ["waits"], cause, "top");
        Assert.Empty(holds.TakeTurned());
        holds.Release(cause);
        _ = holds.ToAsk();
        holds.File(onCause, [], null, "top");
        Assert.Equal([onCause], holds.TakeFreed());
        Assert.Equal([onCause], holds.TakeTurned());
        Assert.Equal(["on-cause", "ready"], holds.EachWalk.Select(step => step.Name).Order(StringComparer.Ordinal));

        holds.Again("top");
        Assert.Equal([onCause, ready], holds.ToAsk().OrderBy(step => step.Name, StringComparer.Ordinal));
        holds.Again("inner");
        Assert.Equal([onCause, onOther, ready], holds.ToAsk().OrderBy(step => step.Name, StringComparer.Ordinal));
        holds.File(onOther, ["waits too"], other, "inner");

        // Each kept is asked again as what holds its class turns (FlowCoordinator.GatesTurned asks so).
        foreach (var step in new[] { onCause, onOther, ready })
        {
            holds.Track(step, kept: true);
        }

        Assert.Equal(3, holds.ToAsk().Count);
        holds.File(onOther, ["waits too"], other, "inner");

        holds.Track(onOther, kept: false);
        holds.Release(other);
        holds.Again("inner");
        Assert.Equal(2, holds.Count);
        Assert.Null(holds.WordsOf(onOther));
        Assert.Equal([onCause, ready], holds.ToAsk().OrderBy(step => step.Name, StringComparer.Ordinal));
        Assert.Empty(holds.Held);
    }

    /// <summary>
    /// A step held one way - by another one that is to end before it, or of a class of its own - is told from those anything else holds, each asked for costing those alone: of a
    /// hundred that wait for a step and one that waits on something else, the one costs one step to ask for - as it is
    /// refiled, comes due or is let go. Red where every step kept is gone over (FlowHolds.HeldBy).
    /// </summary>
    [Fact]
    public void TheStepsThatWaitForAnother_AreAskedForApartFromTheRest()
    {
        var behind = Enumerable.Range(0, 100).Select(at => new Step($"behind-{at}")).ToList();
        var other = new Step("other");
        var (cause, moved) = (new object(), new object());
        var holds = new FlowHolds<Step>();

        foreach (var step in behind.Append(other))
        {
            holds.Track(step, kept: true);
            holds.File(step, ["waits"], cause, "top", heldAs: step != other ? Behind : default);
        }

        // Kept and filed, each is due until it is asked.
        Assert.Empty(holds.Held);
        _ = holds.ToAsk();
        var asked = new List<(Step Step, IReadOnlyList<string> Words)>();
        Assert.InRange(Core.Work.Counted(() => asked.AddRange(holds.HeldBy(default))), 1, 5);
        Assert.Equal([other], asked.Select(held => held.Step));
        Assert.Equal(behind, holds.HeldBy(Behind).Select(held => held.Step));

        holds.File(behind[0], ["waits"], moved, "top");
        holds.File(behind[1], [], cause, "top");
        holds.Track(other, kept: false);
        Assert.Equal([behind[0]], holds.HeldBy(default).Select(held => held.Step));
        Assert.Equal(behind[2..], holds.HeldBy(Behind).Select(held => held.Step));
        Assert.Empty(holds.HeldBy(Behind with { Kind = FlowWaitClass.Always }));
        holds.Release(moved);
        Assert.Empty(holds.HeldBy(default));
    }

    /// <summary>
    /// A step filed under a cause with the name its place holds it under is asked again by that name alone: what turns for
    /// some names of a place - a redirect owed that keeps them from starting - asks the steps of those names, never another
    /// step of the place, nor one of the same name in another place, nor one asked at each walk; refiled under another name
    /// or let go, it is asked by its old name no more. Red where a name asks every step of its place, or none.
    /// </summary>
    [Fact]
    public void AStepFiledUnderAName_IsAskedAgainByThatNameAlone()
    {
        var (lexer, parser, elsewhere, walked) = (new Step("lexer"), new Step("parser"), new Step("elsewhere"), new Step("walked"));
        var cause = new object();
        var holds = new FlowHolds<Step>();

        foreach (var step in new[] { lexer, parser, elsewhere, walked })
        {
            holds.Track(step, kept: true);
        }

        _ = holds.ToAsk();
        holds.File(lexer, ["waits"], cause, "top", name: "lexer");
        holds.File(parser, [], cause, "top", name: "parser");
        holds.File(elsewhere, ["waits"], cause, "inner", name: "lexer");
        holds.File(walked, [], null, "top", name: "walked");

        holds.Again("top", ["lexer"]);
        Assert.Equal([lexer], holds.ToAsk(walk: false));

        holds.Again("top", ["parser", "walked", "nobody"]);
        Assert.Equal([parser], holds.ToAsk(walk: false));

        // Refiled under another name, then let go: its old name, and then its new one, ask nothing.
        holds.File(lexer, ["waits"], cause, "top", name: "renamed");
        holds.Again("top", ["lexer"]);
        Assert.Empty(holds.ToAsk(walk: false));
        holds.Track(lexer, kept: false);
        holds.Again("top", ["renamed"]);
        Assert.Empty(holds.ToAsk(walk: false));

        // The whole place still asks every step filed in it.
        holds.Again("top");
        Assert.Equal([parser], holds.ToAsk(walk: false));
    }

    /// <summary>
    /// As many walks as there are steps held, each turning the cause of one of them: each walk asks the one step whose cause
    /// turned and those nothing holds, never every step held - a store that asked them all at each walk would take the square
    /// of the steps here. Counted at three sizes, never by a clock.
    /// </summary>
    [Fact]
    public void AsManyWalksAsStepsHeld_EachTurningOneCause_CostWhatTurned()
        => _ = LinearWork.Holds(
            size =>
            {
                var holds = new FlowHolds<Step>();
                var steps = Enumerable.Range(0, size).Select(at => new Step($"s{at.ToString("0000", System.Globalization.CultureInfo.InvariantCulture)}")).ToList();
                var causes = steps.Select(_ => new object()).ToList();

                foreach (var step in steps)
                {
                    holds.Track(step, kept: true);
                }

                _ = holds.ToAsk();

                for (var at = 0; at < size; at++)
                {
                    holds.File(steps[at], ["waits"], causes[at], "top");
                }

                return () =>
                {
                    for (var at = 0; at < size; at++)
                    {
                        holds.Release(causes[at]);
                        Assert.Equal([steps[at]], holds.ToAsk());
                        holds.File(steps[at], [], null, "top");
                        Assert.Equal([steps[at]], holds.TakeFreed());
                        holds.Track(steps[at], kept: false);
                    }
                };
            },
            100);

    /// <summary>
    /// A step nothing holds is ready, filed under what could hold it again - its own cause, a second one, its place - and is
    /// asked at no walk until one of those turns: never as a step held, never at each walk. Asked again, it may be held, and
    /// then it is no step ready; let go, it is asked no more.
    /// </summary>
    [Fact]
    public void AReadyStep_IsAskedAgainOnlyAsWhatCouldHoldItTurns()
    {
        var (ready, beside) = (new Step("ready"), new Step("beside"));
        var (own, member, other) = (new object(), new object(), new object());
        var holds = new FlowHolds<Step>();

        holds.Track(ready, kept: true);
        holds.Track(beside, kept: true);
        Assert.Equal(["beside", "ready"], holds.ToAsk().Select(step => step.Name).Order(StringComparer.Ordinal));
        holds.File(ready, [], own, "top", [member]);
        holds.File(beside, ["waits"], other, "top");

        Assert.Equal([ready], holds.Ready);
        Assert.Equal([beside], holds.Filed);
        Assert.Empty(holds.EachWalk);
        Assert.Equal(["beside: waits"], holds.Held.Select(held => $"{held.Step.Name}: {string.Join(", ", held.Words)}"));

        // Nothing turned: no step is asked, the ready one among them.
        Assert.Empty(holds.ToAsk());
        Assert.False(holds.Asks(ready));

        // The second cause turned: it is asked, and may be held by it now.
        holds.Release(member);
        Assert.True(holds.Asks(ready));
        Assert.Equal([ready], holds.ToAsk());
        holds.File(ready, ["waits on the member"], member, "top");
        Assert.Empty(holds.Ready);
        Assert.Equal(["beside: waits", "ready: waits on the member"], holds.Held.Select(held => $"{held.Step.Name}: {string.Join(", ", held.Words)}").Order(StringComparer.Ordinal));

        holds.Release(member);
        Assert.Equal([ready], holds.ToAsk());
        holds.File(ready, [], own, "top", [member]);
        Assert.Equal([ready], holds.TakeFreed());

        // Its own cause, and its place, have it asked again.
        holds.Release(own);
        Assert.Equal([ready], holds.ToAsk());
        holds.File(ready, [], own, "top", [member]);
        holds.Again("top");
        Assert.Equal(["beside", "ready"], holds.ToAsk().Select(step => step.Name).Order(StringComparer.Ordinal));
        holds.File(ready, [], own, "top", [member]);
        holds.File(beside, ["waits"], other, "top");

        holds.Track(ready, kept: false);
        Assert.Empty(holds.Ready);
        holds.Release(member);
        holds.Release(own);
        Assert.Empty(holds.ToAsk());
    }

    /// <summary>
    /// A marked step is counted while its last asking found nothing holds it - as it is marked, as it is asked, as it is let
    /// go - so how many of them wait on room alone is one look: never every marked step asked again.
    /// </summary>
    [Fact]
    public void AMarkedStep_IsCountedWhileNothingHoldsIt()
    {
        var (fix, other) = (new Step("fix"), new Step("other"));
        var holds = new FlowHolds<Step>();

        holds.Track(fix, kept: true);
        holds.Track(other, kept: true);
        holds.Mark(fix, marked: true);
        Assert.Equal(0, holds.MarkedReady);

        _ = holds.ToAsk();
        holds.File(fix, [], new object(), "top");
        holds.File(other, [], new object(), "top");
        Assert.Equal(1, holds.MarkedReady);

        holds.Mark(fix, marked: true);
        Assert.Equal(1, holds.MarkedReady);

        holds.Track(fix, kept: true);
        holds.Track(other, kept: true);
        _ = holds.ToAsk();
        holds.File(fix, ["waits"], new object(), "top");
        holds.File(other, [], new object(), "top");
        Assert.Equal(0, holds.MarkedReady);

        holds.Track(fix, kept: true);
        holds.Track(other, kept: true);
        _ = holds.ToAsk();
        holds.File(fix, [], new object(), "top");
        holds.File(other, [], new object(), "top");
        Assert.Equal(1, holds.MarkedReady);

        holds.Mark(fix, marked: false);
        Assert.Equal(0, holds.MarkedReady);
        holds.Mark(fix, marked: true);
        Assert.Equal(1, holds.MarkedReady);

        holds.Track(fix, kept: false);
        Assert.Equal(0, holds.MarkedReady);
        holds.Mark(fix, marked: true);
        Assert.Equal(0, holds.MarkedReady);
    }

    /// <summary>
    /// As many walks as there are steps ready, each turning what could hold one of them: each walk asks that one alone, never
    /// every step ready - a store that asked them at each walk would take the square of the steps here. Counted at three
    /// sizes, never by a clock.
    /// </summary>
    [Fact]
    public void AsManyWalksAsStepsReady_EachTurningWhatCouldHoldOne_CostWhatTurned()
        => _ = LinearWork.Holds(
            size =>
            {
                var holds = new FlowHolds<Step>();
                var steps = Enumerable.Range(0, size).Select(at => new Step($"s{at.ToString("0000", System.Globalization.CultureInfo.InvariantCulture)}")).ToList();
                var causes = steps.Select(_ => new object()).ToList();

                foreach (var step in steps)
                {
                    holds.Track(step, kept: true);
                }

                _ = holds.ToAsk();

                for (var at = 0; at < size; at++)
                {
                    holds.File(steps[at], [], causes[at], "top");
                }

                return () =>
                {
                    for (var at = 0; at < size; at++)
                    {
                        holds.Release(causes[at]);
                        Assert.Equal([steps[at]], holds.ToAsk());
                        holds.File(steps[at], [], causes[at], "top");
                    }
                };
            },
            100);
}
