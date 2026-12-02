using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The records of a plan update: what an update is in <c>updates.json</c> - its id, cause and state, held to
/// their own rules - the request as its amendments are read with it, the gates every change passes as both the
/// command and the engine read them, and the store's one writer of an entry under the run's own lock.
/// </summary>
public sealed class FlowUpdatesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int minute) => new(2026, 10, 29, 14, minute, 0, TimeSpan.Zero);

    /// <summary>An update's entry: its id by the order taken, its cause among the two that raise one, and its state one of the five an update stands in; a refused one says why, and no two share an id or an inbox entry.</summary>
    [Fact]
    public void AnEntry_IsHeldToItsOwnShape()
    {
        Assert.Null(new FlowUpdateEntry("u1", "amendment", "done", At(0), Amendment: "narrow it").Problem());
        Assert.Null(new FlowUpdateEntry("u2", "changedAnswer", "queued", At(0), Question: "q4", FromAnswer: "go", ToAnswer: "stay").Problem());
        Assert.Null(new FlowUpdateEntry("u3", "changedAnswer", "refused", At(0), Question: "q4", FromAnswer: "go", ToAnswer: "stay", Why: "past its window").Problem());

        Assert.Equal("'x1' is not an update's id", new FlowUpdateEntry("x1", "amendment", "done", At(0), Amendment: "narrow it").Problem());
        Assert.Equal("'later' is not what raises a plan update", new FlowUpdateEntry("u1", "later", "done", At(0), Amendment: "narrow it").Problem());
        Assert.Equal("'open' is not a state an update stands in", new FlowUpdateEntry("u1", "amendment", "open", At(0), Amendment: "narrow it").Problem());
        Assert.Equal("an amendment is recorded with its text, and its text is empty", new FlowUpdateEntry("u1", "amendment", "done", At(0)).Problem());
        Assert.Equal("'x4' is not a question's id", new FlowUpdateEntry("u1", "changedAnswer", "done", At(0), Question: "x4", FromAnswer: "go", ToAnswer: "stay").Problem());
        Assert.Equal("a changed answer is recorded with the answer before and the answer now", new FlowUpdateEntry("u1", "changedAnswer", "done", At(0), Question: "q1", FromAnswer: "go").Problem());
        Assert.Equal("it says not why it was refused", new FlowUpdateEntry("u1", "amendment", "refused", At(0), Amendment: "narrow it").Problem());

        var twice = new FlowUpdatesFile(1, "r1", At(0),
        [
            new FlowUpdateEntry("u1", "amendment", "done", At(0), Amendment: "one"),
            new FlowUpdateEntry("u1", "amendment", "done", At(1), Amendment: "two"),
        ]);
        Assert.Equal("one id holds two updates", twice.Problem());

        var twoInbox = new FlowUpdatesFile(1, "r1", At(0),
        [
            new FlowUpdateEntry("u1", "amendment", "done", At(0), Amendment: "one", Inbox: "a"),
            new FlowUpdateEntry("u2", "amendment", "done", At(1), Amendment: "two", Inbox: "a"),
        ]);
        Assert.Equal("one inbox entry holds two updates", twoInbox.Problem());

        Assert.Equal("u2", new FlowUpdatesFile(1, "r1", At(0), [new FlowUpdateEntry("u1", "amendment", "done", At(0), Amendment: "one")]).NextId());
    }

    /// <summary>
    /// A piece is held to its own shape by one rule - the engine reading a planning step's conclusion, the check of a
    /// plan's scope and <c>updates.json</c> alike - and an entry to its pieces, the steps it told, the ones it did not
    /// concern, what it could not deliver and the iteration it added: each breach said of what breaks it.
    /// </summary>
    [Fact]
    public void APiece_IsHeldToItsOwnShape_AndAnEntryToItsPiecesAndWhatItTold()
    {
        static JsonObject Item(string name) => new() { ["name"] = name };
        var added = new FlowUpdatePiece("added", Item("one"), Changed: "one more item");

        Assert.Null(added.Problem());
        Assert.Null(new FlowUpdatePiece("told", For: "rounds.items[0].build", Changed: "the parser moved").Problem());
        Assert.Null((added with { Placed = "rounds.items[1]", CarriedBy = "rounds.items[1].build", Again = "rounds.items[2]" }).Problem());

        Assert.Equal("is of the kind 'moved', and a piece is one of 'added', 'changed', 'removed' or 'told'", (added with { Kind = "moved" }).Problem());
        Assert.Equal("says not what the update changes for its work, and a piece always does", (added with { Changed = " " }).Problem());
        Assert.Equal("is told, and names no work under way: a told piece tells work that is going on", new FlowUpdatePiece("told", Changed: "the parser moved").Problem());
        Assert.Equal("is told and holds a work item: it names work under way instead", new FlowUpdatePiece("told", Item("one"), For: "rounds.items[0].build", Changed: "the parser moved").Problem());
        Assert.Equal("is 'added', and holds no work item: a piece that carries a work item out holds one", (added with { Item = JsonValue.Create("one") }).Problem());
        Assert.Equal("holds a work item with no name, and a work item is known by its name", (added with { Item = new JsonObject { ["name"] = 5 } }).Problem());
        Assert.Equal("is placed in 'nowhere!', which is not an instance's id", (added with { Placed = "nowhere!" }).Problem());
        Assert.Equal("is owed to a round, and says not which", (added with { OwedTo = " " }).Problem());
        Assert.Equal("is carried by 'nobody!', which is not an instance's id", (added with { CarriedBy = "nobody!" }).Problem());
        Assert.Equal("is visited again in 'elsewhere!', which is not an instance's id", (added with { Again = "elsewhere!" }).Problem());

        // A planning step's conclusion is read by the same rule, and a name of another type is a piece the engine gives
        // the update up over, never a failure of whoever reads it.
        var read = FlowUpdatePiece.Read(new JsonObject { ["kind"] = "added", ["item"] = Item("one"), ["changed"] = "one more item", ["keep"] = "the lexer" }, out var none);
        Assert.Null(none);
        Assert.Equal(("added", "one", "one more item", "the lexer", null, null), (read!.Kind, read.ItemName(), read.Changed, read.Keep, read.Undo, read.For));
        Assert.Null(FlowUpdatePiece.Read(new JsonObject { ["kind"] = "added", ["item"] = new JsonObject { ["name"] = 5 }, ["changed"] = "one more item" }, out var unnamed));
        Assert.Equal("holds a work item with no name, and a work item is known by its name", unnamed);
        Assert.Null(FlowUpdatePiece.Read(new JsonObject { ["kind"] = 7 }, out var shapeless));
        Assert.Equal("is of the wrong shape: it is no object with a kind, and a piece is one of 'added', 'changed', 'removed' or 'told'", shapeless);
        Assert.Null(FlowWorkItems.NameOf(new JsonObject { ["name"] = 5 }));
        Assert.Equal("one", FlowWorkItems.NameOf(Item("one")));

        // A work item is named in its own group: one of another group is no namesake, and one with no name has none.
        Assert.Equal(FlowWorkItems.KeyOf("rounds.items", "one"), FlowWorkItems.KeyOf("rounds.items", FlowWorkItems.NameOf(Item("one"))));
        Assert.NotEqual(FlowWorkItems.KeyOf("rounds.items", "one"), FlowWorkItems.KeyOf("rounds.items", "two"));
        Assert.NotEqual(FlowWorkItems.KeyOf("rounds.items", "one"), FlowWorkItems.KeyOf("remedies", "one"));
        Assert.Null(FlowWorkItems.KeyOf("rounds.items", null));

        Assert.Null(FlowUpdatePiece.NamedTwice([added, added with { Kind = "changed" } with { Item = Item("two") }]));
        Assert.Equal("name the work item 'one' twice, and a work item is named by one piece of an update", FlowUpdatePiece.NamedTwice([added, added with { Kind = "changed" }]));

        var entry = new FlowUpdateEntry("u1", "amendment", "done", At(0), Amendment: "narrow it", Pieces: [added]);
        Assert.Null(entry.Problem());
        Assert.Null((entry with
        {
            Told = [new FlowUpdateTold("rounds.items[0].build", "the parser moved", "by a message into its conversation")],
            NotConcerned = ["rounds.items[1].build"],
            NotDelivered = [new FlowNotDelivered("rounds.items[2].build", "the work it named had ended")],
            AddedIteration = "rounds#2",
        }).Problem());

        Assert.Equal(
            "its piece 2 is of the kind 'moved', and a piece is one of 'added', 'changed', 'removed' or 'told'",
            (entry with { Pieces = [added with { Item = Item("two") }, added with { Kind = "moved" }] }).Problem());
        Assert.Equal(
            "its pieces name the work item 'one' twice, and a work item is named by one piece of an update",
            (entry with { Pieces = [added, added with { Kind = "changed" }] }).Problem());
        Assert.Equal(
            "one it told holds no step, nothing told or no way it reached it",
            (entry with { Told = [new FlowUpdateTold("rounds.items[0].build", " ", "with the answer")] }).Problem());
        Assert.Equal(
            "one step was told twice by one update",
            (entry with { Told = [new FlowUpdateTold("rounds.items[0].build", "one", "with the answer"), new FlowUpdateTold("rounds.items[0].build", "two", "in its prompt")] }).Problem());
        Assert.Equal("one it names as not concerned is not an instance's id", (entry with { NotConcerned = ["nobody!"] }).Problem());
        Assert.Equal("one not delivered names neither the work nor why", (entry with { NotDelivered = [new FlowNotDelivered("rounds.items[2].build", " ")] }).Problem());
        Assert.Equal("'later!' is not an instance's id", (entry with { AddedIteration = "later!" }).Problem());
        Assert.Equal("'bound!' is not an instance's id", (entry with { AskedAtBound = "bound!" }).Problem());
    }

    /// <summary>
    /// What an answer may be is one rule, held by the command and the engine alike: one of the question's own - abort
    /// among them for a first answer and never for a change - with a text where its option takes one and none where it
    /// takes none, whatever the question's kind, and a change that changes something; the answers a question takes are
    /// said as their names. The last set a person answered is the one with the newest answer a person gave.
    /// </summary>
    [Fact]
    public void TheAnswerRules_AreOneRuleForTheCommandAndTheEngine()
    {
        IReadOnlyList<FlowQuestionOption> pause = [new("go", "goes on"), new("stay", "stays"), new("abort", "ends the run")];
        IReadOnlyList<FlowQuestionOption> ask = [new("answer", "the text is read", Text: true), new("decide", "the agent decides"), new("abort", "ends the run")];

        Assert.Null(FlowAnswerRules.Problem("q1", pause, "go", text: null));
        Assert.Null(FlowAnswerRules.Problem("q1", pause, "abort", text: null));
        Assert.Null(FlowAnswerRules.Problem("q2", ask, "answer", "only the parser"));
        Assert.Null(FlowAnswerRules.Problem("q1", pause, "stay", text: null, standing: ("go", null)));

        Assert.Equal("'later' is not one of the answers 'q1' takes: go, stay, abort", FlowAnswerRules.Problem("q1", pause, "later", text: null));
        Assert.Equal("'later' is not one of the answers 'q1' takes: go, stay", FlowAnswerRules.Problem("q1", pause, "later", text: null, standing: ("go", null)));
        Assert.Equal(
            "'abort' does not change an answer: a run is ended by stop-orchestrator, and one an abort ended is gone on with by resume-orchestrator",
            FlowAnswerRules.Problem("q1", pause, "abort", text: null, standing: ("go", null)));
        Assert.Equal("'answer' is an answer 'q2' takes with a text; give one", FlowAnswerRules.Problem("q2", ask, "answer", "  "));
        Assert.Equal("'decide' is an answer 'q2' takes with no text; give none", FlowAnswerRules.Problem("q2", ask, "decide", "only the parser"));
        Assert.Equal("'go' is an answer 'q1' takes with no text; give none", FlowAnswerRules.Problem("q1", pause, "go", "a note"));
        Assert.Equal("'go' is the answer 'q1' already has; a changed answer changes it", FlowAnswerRules.Problem("q1", pause, "go", text: null, standing: ("go", null)));
        Assert.Null(FlowAnswerRules.Problem("q2", ask, "answer", "the registry too", standing: ("answer", "only the parser")));

        Assert.Null(FlowAnswerRules.TextOf("  "));
        Assert.Equal("a note", FlowAnswerRules.TextOf("a note"));

        static FlowQuestionEntry Answered(string id, string by, int minute)
            => new(id, "answered", "pause", At(0), [], [new("go", "goes on"), new("stay", "stays")], [new FlowAnswerRecord("go", At(minute), By: new FlowAnswerBy(by))]);

        Assert.Equal("q2", FlowAnswerRules.LastSetAnswered([Answered("q1", "person", 1), Answered("q2", "person", 3), Answered("q3", "configuration", 5)])!.Id);
        Assert.Null(FlowAnswerRules.LastSetAnswered([Answered("q1", "input", 1)]));
        Assert.Equal("no answer of run 'r1' was given by a person, so there is no set to change", FlowAnswerRules.NoSetToChange("r1"));
    }

    /// <summary>How the run took an update is said by the state its entry stands in: queued, being planned, or done at once.</summary>
    [Fact]
    public void HowAnUpdateWasTaken_IsSaidByItsState()
    {
        var entry = new FlowUpdateEntry("u2", FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, At(0), Amendment: "more");

        Assert.Equal("it is recorded as update u2, queued behind the update under way, and planned when that one is done", entry.HowTaken());
        Assert.Equal("it is update u2, being planned: the run is held while 'planning.planupdate' plans it", (entry with { State = FlowUpdateStates.UnderWay, Step = "planning.planupdate" }).HowTaken());
        Assert.Equal("it is update u2, done at once, for no plan held it yet: every step that starts reads the request with its amendments", (entry with { State = FlowUpdateStates.Done }).HowTaken());
    }

    /// <summary>
    /// A set is changed one time, the run's updates the authority: an update that changes the set's answer - any but a
    /// refused one - holds its one change though the set's own record does not hold it yet, one being taken up again is
    /// not counted against itself, and a set whose record holds a replaced answer says when it was changed.
    /// </summary>
    [Fact]
    public void ASetIsChangedOneTime_ByTheRunsUpdates()
    {
        static FlowUpdateEntry Change(string id, string state, string question = "q1")
            => new(id, FlowUpdateCauses.ChangedAnswer, state, At(2), Question: question, FromAnswer: "go", ToAnswer: "stay");

        Assert.Null(FlowAnswerRules.ChangedAlready("r1", "q1", replacedAt: null, []));
        Assert.Null(FlowAnswerRules.ChangedAlready("r1", "q1", replacedAt: null, [Change("u1", FlowUpdateStates.Refused), Change("u2", FlowUpdateStates.Done, question: "q2")]));
        Assert.Null(FlowAnswerRules.ChangedAlready("r1", "q1", replacedAt: null, [Change("u1", FlowUpdateStates.Queued)], taking: "u1"));

        foreach (var state in new[] { FlowUpdateStates.Queued, FlowUpdateStates.UnderWay, FlowUpdateStates.Done, FlowUpdateStates.Failed })
        {
            Assert.Equal(
                "question 'q1' of run 'r1' has its answer changed already - update u1 holds the change, taken at 2026-10-29 14:02:00; a set is changed one time",
                FlowAnswerRules.ChangedAlready("r1", "q1", replacedAt: null, [Change("u1", state)]));
        }

        Assert.Equal(
            "question 'q1' of run 'r1' had its answer changed already, at 2026-10-29 14:03:00; a set is changed one time",
            FlowAnswerRules.ChangedAlready("r1", "q1", replacedAt: At(3), [Change("u1", FlowUpdateStates.Done)]));
    }

    /// <summary>The number of iterations updates may add to a loop at its bound is one property of the amend block: what it names, else one.</summary>
    [Fact]
    public void TheIterationsUpdatesMayAdd_AreWhatTheAmendBlockNames_ElseOne()
    {
        var amend = new FlowAmend(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "planner.replan", Then: null, Scope: "x", WhenAddScope: "a", WhenChangeScope: "a", WhenRemoveScope: "a", MaxAddedIterations: null);

        Assert.Equal(1, FlowAmend.DefaultMaxAddedIterations);
        Assert.Equal(FlowAmend.DefaultMaxAddedIterations, amend.AddedIterationsAllowed);
        Assert.Equal(3, (amend with { MaxAddedIterations = 3 }).AddedIterationsAllowed);
        Assert.Equal(0, (amend with { MaxAddedIterations = 0 }).AddedIterationsAllowed);
    }

    /// <summary>
    /// The input as every prompt and expression reads it once amendments have been taken: the value as given, then
    /// each amendment under a line that says when it was made - of one whose update failed, that no plan holds it -
    /// and an amendment the run refused is never read, for nothing of it was changed.
    /// </summary>
    [Fact]
    public void TheInputReadsTheValueAsGiven_WithEachAmendmentUnderALineThatSaysWhenItWasMade()
    {
        Assert.Equal("build it", FlowUpdatesFile.InputOf("build it", []));

        Assert.Equal(
            "build it\n\namended at 2026-10-29 14:00:00:\nin fact, only the parser",
            FlowUpdatesFile.InputOf("build it", [new FlowUpdateEntry("u1", "amendment", "done", At(0), Amendment: "in fact, only the parser", Through: "amend-orchestrator-request")]));

        Assert.Equal(
            "build it\n\namended at 2026-10-29 14:00:00:\nfirst\n\namended at 2026-10-29 14:01:00, and no plan holds it:\nsecond",
            FlowUpdatesFile.InputOf("build it",
            [
                new FlowUpdateEntry("u1", "amendment", "done", At(0), Amendment: "first"),
                new FlowUpdateEntry("u2", "amendment", "failed", At(1), Amendment: "second"),
            ]));

        Assert.Equal(
            "build it",
            FlowUpdatesFile.InputOf("build it", [new FlowUpdateEntry("u1", "amendment", "refused", At(0), Amendment: "narrowed away", Why: "past its work items")]));
    }

    /// <summary>
    /// The gates every change passes, read of a run's state in one file: a run that is done has nothing to go back
    /// to; one past the step its <c>amend.before</c> names has a plan that is no longer changed; one past the work
    /// items of its last round - the loop around the work-item group at its own bound, with everything updates may
    /// add - has nothing that would carry the change out; and a loop the definition leaves open is never past its
    /// work items, for what it carries is decided where an update is taken.
    /// </summary>
    [Fact]
    public void TheGatesReadTheRunsOwnState()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: notes
                type: orient
              - name: rounds
                repeat:
                  until: 'false'
                  maxIterations: 2
                steps:
                  - name: items
                    forEach: 'check.items'
                    steps:
                      - name: build
                        type: orient
              - name: last
                type: pause
                question: done?
                options: [yes]
            """);

        var gates = new FlowAmend(Input: "request", ChangedAnswerMinutes: 5, Before: "notes", Step: "planner.replan", Then: null, Scope: "x", WhenAddScope: "rounds.items.build", WhenChangeScope: "rounds.items.build", WhenRemoveScope: "rounds.items.build", MaxAddedIterations: 0);
        var open = new FlowAmend(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "planner.replan", Then: null, Scope: "x", WhenAddScope: "rounds.items.build", WhenChangeScope: "rounds.items.build", WhenRemoveScope: "rounds.items.build", MaxAddedIterations: null);
        var addsNothing = new FlowAmend(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "planner.replan", Then: null, Scope: "x", WhenAddScope: "rounds.items.build", WhenChangeScope: "rounds.items.build", WhenRemoveScope: "rounds.items.build", MaxAddedIterations: 0);

        // Done: nothing to go back to.
        Assert.Equal(
            "run 'r1' is done; there is nothing left to go back to",
            FlowUpdateGates.Refused(definition with { Amend = open }, Flow("Done", round: 2), null, FlowUpdateCauses.Amendment));

        // Past the step before names.
        Assert.Equal(
            "run 'r1' has started 'notes': what it built is being written down, and its plan is no longer changed. Start a run for the answer once this one has ended",
            FlowUpdateGates.Refused(definition with { Amend = gates }, Flow("Paused", round: 1), null, FlowUpdateCauses.ChangedAnswer));

        // Past the work items of the last round: 2 by its own bound, 0 that updates may add.
        Assert.Equal(
            "run 'r1' is past the work items of round 2 of 'rounds', the last it can run (2 by its own bound, and the 0 that amend.maxAddedIterations lets updates add): nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(definition with { Amend = addsNothing }, Flow("Paused", round: 2), null, FlowUpdateCauses.Amendment));

        // The round before the last still carries work, and one still open carries its own.
        Assert.Null(FlowUpdateGates.Refused(definition with { Amend = addsNothing }, Flow("Paused", round: 1), null, FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(definition with { Amend = addsNothing }, Flow("Paused", round: 2, groupRunning: true), null, FlowUpdateCauses.Amendment));

        // A loop the definition leaves open - no maxIterations - is never past its work items by these gates.
        var unbounded = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'false'
                steps:
                  - name: items
                    forEach: 'check.items'
                    steps:
                      - name: build
                        type: orient
            """);

        Assert.Null(FlowUpdateGates.Refused(unbounded with { Amend = open }, Flow("Paused", round: 9), null, FlowUpdateCauses.Amendment));

        // Where the amend block names no before, and the run is not done and not past its work items, it takes one.
        Assert.Null(FlowUpdateGates.Refused(definition with { Amend = open }, Flow("Paused", round: 0), null, FlowUpdateCauses.Amendment));
    }

    /// <summary>
    /// A work-item group with no loop around it runs its own round and each round <c>amend.maxAddedIterations</c> lets
    /// updates add - a visit of the group run again: the gates take a change while a round may still be added or the
    /// newest is under way, and refuse it, saying why, once the newest has ended and no round more is run - the rounds
    /// counted by the updates' entries, never by the group's visits, a redirect's among them, nor by the instances of
    /// its work items - or once a group around it ended otherwise than done, for nothing draws a round of it again.
    /// </summary>
    [Fact]
    public void AGroupWithNoLoopAroundIt_IsPastItsWorkItems_OnceTheLastRoundItMayRunHasEnded()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: rounds
                steps:
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                  - name: items
                    dependsOn: [check]
                    forEach: 'check.items'
                    steps:
                      - name: build
                        type: orient
              - name: last
                type: pause
                question: done?
                options: [yes]
            """);

        var one = definition with { Amend = new FlowAmend(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "planner.replan", Then: null, Scope: "x", WhenAddScope: "rounds.items.build", WhenChangeScope: "rounds.items.build", WhenRemoveScope: "rounds.items.build", MaxAddedIterations: null) };
        var none = one with { Amend = one.Amend! with { MaxAddedIterations = 0 } };

        // Its own round ended, with one round still to be added; the added round under way; its own under way; and a
        // second visit a redirect drew, which no update added.
        Assert.Null(FlowUpdateGates.Refused(one, Rounds("Running", "Done"), Added(0), FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(one, Rounds("Running", "Done", "Running"), Added(1), FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(none, Rounds("Running", "Running"), Added(0), FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(one, Rounds("Running", "Done", "Done"), Added(0), FlowUpdateCauses.Amendment));

        // The round an update added that has not opened yet - its entry names a visit the run does not hold - takes the
        // change, which joins it, though it is the one round the allowance lets updates add: until the check that opens
        // it - the check's visit drawn after the group's newest - has started, for that check is handed the work.
        Assert.Null(FlowUpdateGates.Refused(one, Rounds("Running", "Done"), Added(1), FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(one, Checked(Rounds("Running", "Done"), "NotStarted"), Added(1), FlowUpdateCauses.Amendment));
        Assert.Equal("rounds.items+2", FlowUpdateGates.PendingRound(one, "rounds.items", Steps(Rounds("Running", "Done")), Added(1).Updates));
        Assert.Equal("rounds.items+2", FlowUpdateGates.PendingRound(one, "rounds.items", Steps(Checked(Rounds("Running", "Done"), "NotStarted")), Added(1).Updates));
        Assert.Null(FlowUpdateGates.PendingRound(one, "rounds.items", Steps(Checked(Rounds("Running", "Done"), "Done")), Added(1).Updates));
        Assert.Null(FlowUpdateGates.PendingRound(one, "rounds.items", Steps(Rounds("Running", "Done", "Running")), Added(1).Updates));
        Assert.Null(FlowUpdateGates.PendingRound(one, "rounds.items", Steps(Rounds("Failed", "Done")), Added(1).Updates));

        // Once that check has started, the round opens with the work it was handed alone: a change is refused until the
        // round has opened, whatever the allowance leaves.
        Assert.Equal("rounds.items+2", FlowUpdateGates.RoundNotOpened("rounds.items", Steps(Checked(Rounds("Running", "Done"), "Done")), Added(1).Updates));
        Assert.Equal(
            "run 'r1' has checked the work of round 2 of 'rounds.items', which update u1 added, and that round opens with that work alone: nothing would carry the change out before it has opened. Give the request again once it has opened, and it joins it",
            FlowUpdateGates.Refused(one with { Amend = one.Amend! with { MaxAddedIterations = 2 } }, Checked(Rounds("Running", "Done"), "Running"), Added(1), FlowUpdateCauses.Amendment));
        Assert.Equal(
            "round 2 of 'rounds.items', which an update added, has been checked with the work it carries, and opens with that alone",
            FlowUpdateGates.NoRoundMore(one, "rounds.items", Steps(Checked(Rounds("Running", "Done"), "Done")), Added(1).Updates));

        // The newest round has ended and no round more is run - the one added, or its own where none may be added.
        Assert.Equal(
            "run 'r1' is past the work items of 'rounds.items', with no loop around it: its last round has ended, and updates have added the 1 round(s) amend.maxAddedIterations allows - nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(one, Rounds("Running", "Done", "Failed"), Added(1), FlowUpdateCauses.Amendment));
        Assert.Equal(
            "run 'r1' is past the work items of 'rounds.items', with no loop around it: its last round has ended, and updates have added the 0 round(s) amend.maxAddedIterations allows - nothing would carry the change out. Start a run for the answer once this one has ended",
            FlowUpdateGates.Refused(none, Rounds("Running", "Done"), Added(0), FlowUpdateCauses.ChangedAnswer));

        // A group around it that ended failed draws no round of it again, whatever may still be added.
        Assert.Equal(
            "run 'r1' is past the work items of 'rounds.items', with no loop around it: its last round has ended, and 'rounds', the group around it, ended failed and draws nothing more - nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(one, Rounds("Failed", "Failed"), Added(0), FlowUpdateCauses.Amendment));
    }

    /// <summary>The run's state of <paramref name="flow"/> with the check that opens a round drawn once more after its rounds, standing as <paramref name="state"/> says.</summary>
    private static FlowFile Checked(FlowFile flow, string state)
        => flow with { Steps = [.. flow.Steps, new FlowStepRecord("rounds.check+2", "rounds.check", false, state, 1, 2, [], [])] };

    /// <summary>The steps of <paramref name="flow"/> as the gates read them, each by its instance's id.</summary>
    private static IReadOnlyList<FlowStepAt> Steps(FlowFile flow)
        => [.. flow.Steps.Select(step => new FlowStepAt(step.Step, step.State, step.Group, step.Iteration, step.Index, step.Visit, step.Instance))];

    /// <summary>The run's plan updates: <paramref name="rounds"/> of them done, each having added a round of the work-item group.</summary>
    private static FlowUpdatesFile Added(int rounds)
        => new(1, "r1", At(0), [.. Enumerable.Range(1, rounds).Select(at => new FlowUpdateEntry(FlowUpdateIds.Of(at), FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(at), Amendment: "more", AddedIteration: $"rounds.items+{(at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}"))]);

    /// <summary>
    /// The run's state in one file: paused, the group around the work-item group as <paramref name="around"/> says, and
    /// the work-item group, with no loop around it, visited once for each of <paramref name="rounds"/> - each visit as
    /// it stands - every visit with a work item of its own, ended.
    /// </summary>
    private static FlowFile Rounds(string around, params string[] rounds)
    {
        List<FlowStepRecord> steps = [new FlowStepRecord("rounds", "rounds", true, around, 1, 1, [], [])];

        for (var at = 0; at < rounds.Length; at++)
        {
            var visit = at == 0 ? "rounds.items" : $"rounds.items+{(at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            steps.Add(new FlowStepRecord(visit, "rounds.items", true, rounds[at], 1, at + 1, [], []));
            steps.Add(new FlowStepRecord($"{visit}[0]", "rounds.items.items", true, "Done", 1, 1, [], [], Index: 0));
            steps.Add(new FlowStepRecord($"{visit}[0].build", "rounds.items.build", false, "Done", 1, 1, [], [], Index: 0));
        }

        return new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, steps, [], At(0));
    }

    /// <summary>The store takes one update into the run's record under its own lock: the id over every update the file holds, so two taken at once never share one.</summary>
    [Fact]
    public async Task TheStoreGivesEachUpdateItsOwnId_UnderTheRunsOwnLock()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig { Workflows = ["flow"] });

        var store = harness.OrchestrationStore;
        var run = new OrchestratorLayout("r1", Path.Combine(temp.Path, ".orchestrators", "r1"));

        var first = store.AddUpdate(run, "r1", At(0), id => new FlowUpdateEntry(id, "amendment", "queued", At(0), Amendment: "one", Through: "amend-orchestrator-request"));
        var second = store.AddUpdate(run, "r1", At(1), id => new FlowUpdateEntry(id, "amendment", "queued", At(1), Amendment: "two", Through: "amend-orchestrator-request"));

        Assert.Equal(("u1", "one"), (first.Id, first.Amendment));
        Assert.Equal(("u2", "two"), (second.Id, second.Amendment));
        Assert.Equal(["u1", "u2"], store.ReadFlowUpdates(run)!.Updates.Select(update => update.Id));
        Assert.Equal("the run's plan updates", OrchestrationStore.UpdatesKind);
    }

    /// <summary>
    /// One owner says which check opens a round: the validate-plan a forEach declared beside it expands from, where that
    /// group runs in rounds - declared in an iteration of a repeat, or the group plan updates owe their work to, to which
    /// an update adds a round with no loop around it, in a group or at the flow's top alike - and never the plan's check,
    /// a recovery's, a check beside a forEach that runs once, or a check no forEach expands from. The shipped flow's
    /// rounds' check is the one check of it that opens a round.
    /// </summary>
    [Fact]
    public void TheCheckThatOpensARound_IsTheOpeningCheckOfAGroupThatRunsInRounds_WhicheverOpensTheRound()
    {
        var shipped = WorkflowTemplates.ShippedDefinition();
        var rounds = shipped.Steps.Single(step => step.Name == "rounds");
        var planning = shipped.Steps.Single(step => step.Name == "planning");
        var recovery = shipped.Recover!.Declaration;

        Assert.Equal("rounds.items", FlowUpdateGates.RoundOpenedBy(shipped, "rounds", rounds, rounds.Steps.Single(step => step.Name == "item-check")));
        Assert.Null(FlowUpdateGates.RoundOpenedBy(shipped, "planning", planning, planning.Steps.Single(step => step.Name == "check")));
        Assert.Null(FlowUpdateGates.RoundOpenedBy(shipped, FlowScope.Recovery, recovery, recovery.Steps.Single(step => step.Name == "remedy-check")));
        Assert.Equal(["rounds.item-check"], Checks(shipped).Where(check => FlowUpdateGates.RoundOpenedBy(shipped, check.Scope, check.Group, check.Step) is not null).Select(check => check.Path));

        var once = Definition("""
            name: flow
            steps:
              - name: work
                steps:
                  - name: check
                    type: validate-plan
                    items: 'input.items'
                  - name: items
                    forEach: 'check.items'
                    dependsOn: [check]
                    steps:
                      - name: build
                        type: orient
              - name: check
                type: validate-plan
                items: 'input.items'
              - name: side
                type: validate-plan
                items: 'input.items'
              - name: items
                forEach: 'check.items'
                dependsOn: [check]
                steps:
                  - name: build
                    type: orient
            """);
        var work = once.Steps.Single(step => step.Name == "work");
        var inWork = work.Steps.Single(step => step.Name == "check");
        var atTop = once.Steps.Single(step => step.Name == "check");
        var side = once.Steps.Single(step => step.Name == "side");
        static FlowAmend AddingTo(string scope)
            => new(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "planner.replan", Then: null, Scope: "x", WhenAddScope: scope, WhenChangeScope: scope, WhenRemoveScope: scope, MaxAddedIterations: null);

        // With no plan updates and no loop, a group runs once: its check opens no round.
        Assert.Null(FlowUpdateGates.RoundOpenedBy(once, "work", work, inWork));
        Assert.Null(FlowUpdateGates.RoundOpenedBy(once, null, null, atTop));

        // The group plan updates owe their work to runs in rounds an update adds, in a group or at the flow's top; the
        // check of any other group, and a check no forEach expands from, opens none.
        Assert.Equal("work.items", FlowUpdateGates.RoundOpenedBy(once with { Amend = AddingTo("work.items.build") }, "work", work, inWork));
        Assert.Null(FlowUpdateGates.RoundOpenedBy(once with { Amend = AddingTo("work.items.build") }, null, null, atTop));
        Assert.Equal("items", FlowUpdateGates.RoundOpenedBy(once with { Amend = AddingTo("items.build") }, null, null, atTop));
        Assert.Null(FlowUpdateGates.RoundOpenedBy(once with { Amend = AddingTo("items.build") }, "work", work, inWork));
        Assert.Null(FlowUpdateGates.RoundOpenedBy(once with { Amend = AddingTo("items.build") }, null, null, side));

        // A repeat runs the group declared in its iterations in rounds, whatever the run takes plan updates by.
        var looped = Definition("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'false'
                  maxIterations: 2
                steps:
                  - name: check
                    type: validate-plan
                    items: 'input.items'
                  - name: items
                    forEach: 'check.items'
                    dependsOn: [check]
                    steps:
                      - name: build
                        type: orient
            """);
        var loop = looped.Steps.Single();

        Assert.Equal("rounds.items", FlowUpdateGates.RoundOpenedBy(looped, "rounds", loop, loop.Steps.Single(step => step.Name == "check")));
        Assert.Null(FlowUpdateGates.RoundOpenedBy(looped, "rounds", loop, loop.Steps.Single(step => step.Name == "items")));
    }

    /// <summary>
    /// One owner says which checks take an item that settles an issue the run owes: every check whose items a round
    /// opens with - the check that opens it, and each whose items read a step the items of such a check read, the
    /// iteration before's among them - and never a check of another list, or a recovery's, whatever it reads. The
    /// shipped flow's plan check - the one a plan update sends the run back to - takes one as the rounds' check does, and
    /// the recovery's two checks take none; the architecture names the owner.
    /// </summary>
    [Fact]
    public void TheChecksThatTakeAnItemSettlingAnOwedIssue_AreThoseWhoseItemsARoundOpensWith()
    {
        var shipped = WorkflowTemplates.ShippedDefinition();
        var rounds = shipped.Steps.Single(step => step.Name == "rounds");
        var planning = shipped.Steps.Single(step => step.Name == "planning");
        var recovery = shipped.Recover!.Declaration;

        Assert.Equal("check", shipped.Amend!.Then);
        Assert.True(FlowUpdateGates.ChecksTheItemsARoundOpensWith(shipped, "rounds", rounds, rounds.Steps.Single(step => step.Name == "item-check")));
        Assert.True(FlowUpdateGates.ChecksTheItemsARoundOpensWith(shipped, "planning", planning, planning.Steps.Single(step => step.Name == "check")));
        Assert.False(FlowUpdateGates.ChecksTheItemsARoundOpensWith(shipped, FlowScope.Recovery, recovery, recovery.Steps.Single(step => step.Name == "remedy-check")));

        // Nor does the check of a way to split tests, which is no round's, though a loop asks for one again.
        var ways = Assert.Single(Checks(shipped), check => check.Path == "shard-ways.ways.check");
        Assert.False(FlowUpdateGates.ChecksTheItemsARoundOpensWith(shipped, ways.Scope, ways.Group, ways.Step));

        var flow = Definition("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: remedy-check
                  type: validate-plan
                  items: 'think.items'
            steps:
              - name: think
                type: reason
                prompt: plan.md
                outputs: plan.json
              - name: plan-check
                type: validate-plan
                items: 'think.items'
                dependsOn: [think]
              - name: other
                type: reason
                prompt: other.md
                outputs: plan.json
              - name: side
                type: validate-plan
                items: 'other.items'
                dependsOn: [other]
              - name: rounds
                dependsOn: [plan-check]
                repeat:
                  until: 'false'
                  maxIterations: 2
                steps:
                  - name: item-check
                    type: validate-plan
                    items: 'previous.audit.items ?? think.items'
                  - name: items
                    forEach: 'item-check.items'
                    dependsOn: [item-check]
                    steps:
                      - name: build
                        type: orient
                  - name: audit
                    type: reason
                    prompt: audit.md
                    outputs: plan.json
                    dependsOn: [items]
                  - name: audit-check
                    type: validate-plan
                    items: 'audit.items'
                    dependsOn: [audit]
            """);
        var top = flow.Steps;
        var loop = top.Single(step => step.Name == "rounds");
        var remedy = flow.Recover!.Declaration;

        // The rounds' check opens a round; the plan's check and the audit's read what it reads - the plan, and the audit
        // of the iteration before - so the items each checks are those a round opens with.
        Assert.True(FlowUpdateGates.ChecksTheItemsARoundOpensWith(flow, "rounds", loop, loop.Steps.Single(step => step.Name == "item-check")));
        Assert.True(FlowUpdateGates.ChecksTheItemsARoundOpensWith(flow, null, null, top.Single(step => step.Name == "plan-check")));
        Assert.True(FlowUpdateGates.ChecksTheItemsARoundOpensWith(flow, "rounds", loop, loop.Steps.Single(step => step.Name == "audit-check")));

        // Each names the group whose rounds open with what it checks, which the engine asks to say whether the round its
        // items open is the next: the one the run holds its items to the owed issues for.
        Assert.Equal(["rounds.items"], FlowUpdateGates.RoundsOpenedWith(flow, "rounds", loop, loop.Steps.Single(step => step.Name == "item-check")));
        Assert.Equal(["rounds.items"], FlowUpdateGates.RoundsOpenedWith(flow, null, null, top.Single(step => step.Name == "plan-check")));
        Assert.Equal(["rounds.items"], FlowUpdateGates.RoundsOpenedWith(flow, "rounds", loop, loop.Steps.Single(step => step.Name == "audit-check")));
        Assert.Empty(FlowUpdateGates.RoundsOpenedWith(flow, null, null, top.Single(step => step.Name == "side")));
        Assert.Empty(FlowUpdateGates.RoundsOpenedWith(flow, FlowScope.Recovery, remedy, remedy.Steps.Single(step => step.Name == "remedy-check")));

        // A check of a list no round opens with takes none, and neither does a recovery's, though it reads the plan.
        Assert.False(FlowUpdateGates.ChecksTheItemsARoundOpensWith(flow, null, null, top.Single(step => step.Name == "side")));
        Assert.False(FlowUpdateGates.ChecksTheItemsARoundOpensWith(flow, FlowScope.Recovery, remedy, remedy.Steps.Single(step => step.Name == "remedy-check")));

        // With no round in the flow - no loop and no plan updates - no check takes one.
        var once = Definition("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: plan.md
                outputs: plan.json
              - name: check
                type: validate-plan
                items: 'think.items'
                dependsOn: [think]
              - name: items
                forEach: 'check.items'
                dependsOn: [check]
                steps:
                  - name: build
                    type: orient
            """);

        Assert.False(FlowUpdateGates.ChecksTheItemsARoundOpensWith(once, null, null, once.Steps.Single(step => step.Name == "check")));
        Assert.Contains(
            $"(`{nameof(FlowUpdateGates)}.{nameof(FlowUpdateGates.ChecksTheItemsARoundOpensWith)}`, over `{nameof(FlowUpdateGates)}.{nameof(FlowUpdateGates.RoundsOpenedWith)}`,",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        // Which of them hold their list to the owed issues is the engine's one gate, as the run stands.
        Assert.Contains("is one gate (`FlowCoordinator.HoldsTheOwedIssues`): every check whose list the next round opens with", Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
    }

    /// <summary>Each plan check <paramref name="definition"/> declares, with the group it is declared in.</summary>
    private static IEnumerable<(string Path, string? Scope, WorkflowStep? Group, WorkflowStep Step)> Checks(WorkflowDefinition definition)
        => FlowScope.Declared(definition)
            .Where(declared => declared.Step.Type == "validate-plan")
            .Select(declared => (declared.Path, Scope: FlowScope.ScopeOf(declared.Path), declared.Step))
            .Select(check => (check.Path, check.Scope, Group: check.Scope is null ? null : FlowScope.At(check.Scope, definition)?.Step, check.Step));

    /// <summary>The definition of the gates' tests, parsed from <paramref name="text"/>.</summary>
    private static WorkflowDefinition Definition(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The run's state in one file: paused, with the work-item group of round <paramref name="round"/> done - or still running, where <paramref name="groupRunning"/> says so.</summary>
    private static FlowFile Flow(string status, int round, bool groupRunning = false)
    {
        List<FlowStepRecord> steps =
        [
            new FlowStepRecord("i1", "notes", false, "Done", 1, 1, [], []),
            new FlowStepRecord("i2", "rounds", true, groupRunning ? "Running" : round == 0 ? "NotStarted" : "Done", 1, 1, [], [], Iteration: round),
        ];

        if (round > 0)
        {
            steps.Add(new FlowStepRecord("i3", "rounds.items", true, groupRunning ? "Running" : "Done", 1, 1, [], [], Iteration: round));
        }

        return new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), status, new FlowBudgetRecord(0, 0, 0), 0, steps, [], At(0));
    }
}
