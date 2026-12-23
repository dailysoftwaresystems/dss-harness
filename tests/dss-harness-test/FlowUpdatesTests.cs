using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The records of a plan update: what an update is in <c>updates.jsonl</c> - its id, cause and state, held to
/// their own rules - the request as its amendments are read with it, the gates every change passes as both the
/// command and the engine read them, and the store's one writer of an entry under the run's own lock.
/// </summary>
public sealed class FlowUpdatesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int minute) => new DateTimeOffset(2026, 10, 29, 14, 0, 0, TimeSpan.Zero).AddMinutes(minute);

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
    /// plan's scope and <c>updates.jsonl</c> alike - and an entry to its pieces, the steps it told, the ones it did not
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
        Assert.Null(FlowAnswerRules.Problem("q1", pause, "stay", text: null, change: true));

        Assert.Equal("'later' is not one of the answers 'q1' takes: go, stay, abort", FlowAnswerRules.Problem("q1", pause, "later", text: null));
        Assert.Equal("'later' is not one of the answers 'q1' takes: go, stay", FlowAnswerRules.Problem("q1", pause, "later", text: null, change: true));
        Assert.Equal(
            "'abort' does not change an answer: a run is ended by stop-orchestrator, and one an abort ended is gone on with by resume-orchestrator",
            FlowAnswerRules.Problem("q1", pause, "abort", text: null, change: true));
        Assert.Equal("'answer' is an answer 'q2' takes with a text; give one", FlowAnswerRules.Problem("q2", ask, "answer", "  "));
        Assert.Equal("'decide' is an answer 'q2' takes with no text; give none", FlowAnswerRules.Problem("q2", ask, "decide", "only the parser"));
        Assert.Equal("'go' is an answer 'q1' takes with no text; give none", FlowAnswerRules.Problem("q1", pause, "go", "a note"));

        FlowQuestion Standing(string kind, IReadOnlyList<FlowQuestionOption> held, string answer, string? text)
        {
            var set = new FlowQuestion("q1", kind, "gate", "how?", [.. held.Select(option => option.Answer)]) { Held = held };
            set.Give(new FlowAnswerEntry(answer, text, "person", Where: null));
            return set;
        }

        Assert.Equal("'go' is the answer 'q1' already has; a changed answer changes it", FlowAnswerRules.ProblemOfAChange(Standing("pause", pause, "go", null), "go", text: null));
        Assert.Null(FlowAnswerRules.ProblemOfAChange(Standing("ask", ask, "answer", "only the parser"), "answer", "the registry too"));

        Assert.Null(FlowAnswerRules.TextOf("  "));
        Assert.Equal("a note", FlowAnswerRules.TextOf("a note"));

        static FlowQuestionEntry Answered(string id, string by, int minute)
            => new(id, "answered", "pause", At(0), [], [new("go", "goes on"), new("stay", "stays")], [new FlowAnswerRecord("go", At(minute), By: new FlowAnswerBy(by))]);

        Assert.Equal("q2", FlowAnswerRules.LastSetAnswered([Answered("q1", "person", 1), Answered("q2", "person", 3), Answered("q3", "configuration", 5)])!.Id);
        Assert.Null(FlowAnswerRules.LastSetAnswered([Answered("q1", "input", 1)]));
        Assert.Equal("no answer of run 'r1' was given by a person, so there is no set to change", FlowAnswerRules.NoSetToChange("r1"));
    }

    /// <summary>
    /// How the run took an update is said by the state its entry stands in: queued, being planned, under way with the step
    /// that plans it still to be raised, or done at once - that step named by its spelling, in a run whose instances are
    /// keys as in one an earlier release began.
    /// </summary>
    [Fact]
    public void HowAnUpdateWasTaken_IsSaidByItsState()
    {
        var entry = new FlowUpdateEntry("u2", FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, At(0), Amendment: "more");
        var spelt = new FlowInstanceTree(keyed: false);
        var keyed = new FlowInstanceTree(keyed: true);
        var planner = keyed.Member(keyed.Member(null, "planning", 1), "planupdate", 1);

        Assert.Equal("it is recorded as update u2, queued behind the update under way, and planned when that one is done", entry.HowTaken(spelt));
        Assert.Equal("it is update u2, being planned: the run is held while 'planning.planupdate' plans it", (entry with { State = FlowUpdateStates.UnderWay, Step = "planning.planupdate" }).HowTaken(spelt));
        Assert.Equal("it is update u2, being planned: the run is held while 'planning.planupdate' plans it", (entry with { State = FlowUpdateStates.UnderWay, Step = planner }).HowTaken(keyed));
        Assert.Equal("it is update u2, under way: its planning step is still to be raised", (entry with { State = FlowUpdateStates.UnderWay }).HowTaken(spelt));
        Assert.Equal("it is update u2, done at once, for no plan held it yet: every step that starts reads the request with its amendments", (entry with { State = FlowUpdateStates.Done }).HowTaken(spelt));
    }

    /// <summary>
    /// In a run this build began, whose instances are keys, <c>updates.jsonl</c> links every instance its entries name and
    /// every one those stand in, each once, as the run's step records link theirs: an iteration an update added before it
    /// opened - which no step record holds - is read and spelt from those links alone, beside a state of the run read
    /// before what it stands in was recorded, or none; and the report, the listing and the status say it as an earlier
    /// release's did. A record that names a key no link of its own holds is refused, as is one whose link holds nothing: it is
    /// no link, it stands in what no link of the record holds or in no loop's visit, or it makes another key than its own.
    /// </summary>
    [Fact]
    public void AKeyedRunsUpdates_LinkEveryInstanceTheyName_SoAnIterationNotRunYetIsSpeltFromThemAlone()
    {
        var ids = new FlowInstanceTree(keyed: true);
        var rounds = ids.Member(null, "rounds", 1);
        var first = ids.IterationAt(rounds, 1);
        var planner = ids.Member(first, "plan", 1);
        var added = ids.IterationAt(rounds, 3);
        FlowStepRecord Linked(string id, string step, bool group) => new(id, step, group, "Done", 1, ids.VisitOf(id), [], []) { Parent = ids.LinkOf(id).Parent, Mark = ids.LinkOf(id).Mark };
        var flow = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [Linked(rounds, "rounds", true), Linked(first, "rounds", true), Linked(planner, "rounds.plan", false)], [], At(0));
        var update = new FlowUpdateEntry("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: "more", Step: planner, AddedIteration: added);
        var file = FlowUpdatesFile.Begun("r1").Put([update, update with { Id = "u2", AddedIteration = null }], ids);

        FlowInstanceLink plan = new(planner, first, "plan"), one = new(first, rounds, "#1"), loop = new(rounds, null, "rounds"), third = new(added, rounds, "#3");
        Assert.Equal<FlowInstanceLink>([plan, one, loop, third], file.Links!);
        Assert.Null(file.Problem());

        // Read back from its line as it was written: the loop stands at the run's top, in no instance.
        var line = System.Text.Json.JsonSerializer.Serialize(new FlowUpdatesChange(At(1), file.Updates, file.Links), DssHarness.Core.FileSystem.JsonStateFile.LineOptions);
        Assert.Equal<FlowInstanceLink>([plan, one, loop, third], System.Text.Json.JsonSerializer.Deserialize<FlowUpdatesChange>(line, DssHarness.Core.FileSystem.JsonStateFile.LineOptions)!.Links!);
        Assert.False(FlowInstanceTree.Of(flow).Reads(added));

        // Spelt by the file alone: whatever the state read before it was short of, and with none.
        Assert.All(
            [null, flow with { Steps = [flow.Steps[0]] }, flow with { Steps = [] }],
            earlier =>
            {
                var alone = FlowInstanceTree.Of(earlier, file);
                Assert.Equal(["rounds#1.plan", "rounds#3"], [alone.Spelt(planner), alone.Spelt(added)]);
            });

        var read = FlowInstanceTree.Of(flow, file);

        Assert.Equal("rounds#3", read.Spelt(added));
        Assert.Equal("round 3 of 'rounds'", FlowReports.IterationSaidOf(read, added));
        Assert.True(FlowGrants.AddedTo(update, rounds, read));
        Assert.Equal("rounds#1.plan", FlowReports.UpdateOf(update, read)["step"]!.GetValue<string>());
        Assert.Equal("rounds#3", FlowReports.UpdateOf(update, read)["addedIteration"]!.GetValue<string>());

        Assert.Equal(
            $"its update 'u1' names '{added}', which none of its links holds",
            (file with { Links = [plan, one, loop] }).Problem());
        Assert.Equal($"it links '{planner}' twice", (file with { Links = [plan, one, loop, plan, third] }).Problem());
        Assert.Equal(
            [
                $"its link of '{added}': it stands in 'rounds', which is not an instance's key",
                $"its link of '{first}': it stands in '{rounds}', which no link holds",
                $"its link of '{added}': its parent and its mark make another key",
                $"its link of '{added}': '#3' is an iteration's or an item's, and it stands in no loop's visit",
            ],
            new IReadOnlyList<FlowInstanceLink>[]
            {
                [plan, one, loop, third with { Parent = "rounds" }],
                [plan, one, third],
                [plan, one, loop, third with { Mark = "#4" }],
                [plan, one, loop, third with { Parent = first }],
            }.Select(links => (file with { Links = links }).Problem()));
    }

    /// <summary>
    /// What was put since an earlier record of a run's updates is each update changed or added since, in the order taken - told
    /// by the changes made since where the record was made of that one by its puts, and read entry by entry of one made anew:
    /// what holds the updates the engine may take back at each turn reads that alone (<see cref="KeptLooks.Turned"/>). Red where
    /// it says none of them, or every update.
    /// </summary>
    [Fact]
    public void TheUpdatesPutSinceAnEarlierRecord_AreThoseChangedOrAdded_InTheOrderTaken()
    {
        var ids = new FlowInstanceTree(keyed: false);
        FlowUpdateEntry Update(string id, string amendment) => new(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: amendment);
        var before = FlowUpdatesFile.Begun("r1").Put([Update("u1", "more"), Update("u2", "more")], ids);
        var after = before.Put([Update("u2", "less")], ids).Put([Update("u3", "more")], ids);

        Assert.Equal<(string, string?)>([("u2", "less"), ("u3", "more")], after.PutSince(before).Select(update => (update.Id, update.Amendment)));
        Assert.Empty(after.PutSince(after));
        Assert.Equal(["u1", "u2", "u3"], after.PutSince(FlowUpdatesFile.Begun("r1")).Select(update => update.Id));
    }

    /// <summary>
    /// A change of the updates may follow what they hold where each update is right by itself and the only one of its inbox
    /// entry, each new one the next by its id, each instance is linked once and by a link that holds it - under an instance the change links, whichever comes
    /// first, or one they link already - and every key an update names is linked by the one or the other; an update put
    /// again with the inbox entry it was handed over under is no second one of it.
    /// </summary>
    [Fact]
    public void AChangeOfTheUpdates_IsRefusedWhereItMayNotFollowWhatTheyHold()
    {
        var ids = new FlowInstanceTree(keyed: true);
        var rounds = ids.Member(null, "rounds", 1);
        var first = ids.IterationAt(rounds, 1);
        var planner = ids.Member(first, "plan", 1);
        var third = ids.IterationAt(rounds, 3);
        var later = ids.Member(null, "later", 1);
        var within = ids.Member(later, "a", 1);
        FlowUpdateEntry Update(string id, string? inbox = null, string? step = null) => new(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: "more", Inbox: inbox, Step: step);
        FlowInstanceLink Link(string id) => new(id, ids.LinkOf(id).Parent, ids.LinkOf(id).Mark);
        var held = FlowUpdatesFile.Begun("r1").Put([Update("u1", "e1", planner)], ids);

        Assert.Equal<FlowInstanceLink>([Link(planner), Link(first), Link(rounds)], held.Links!);

        foreach (var (change, problem) in new (FlowUpdatesChange Change, string? Problem)[]
        {
            (new(At(2)), "it makes and changes nothing"),
            (new(At(2), [], []), "it makes and changes nothing"),
            (new(At(2), [Update("later")]), "its update 'later': 'later' is not an update's id"),
            (new(At(2), [Update("u2"), Update("u2")]), "one id holds two updates"),
            (new(At(2), [Update("u3")]), "its update 'u3' is out of order: ids are u<n>, in the order taken"),
            (new(At(2), [Update("u3"), Update("u2")]), "its update 'u3' is out of order: ids are u<n>, in the order taken"),
            (new(At(2), [Update("u2", "e2"), Update("u3", "e2")]), "one inbox entry holds two updates"),
            (new(At(2), [Update("u2", "e1")]), "one inbox entry holds two updates"),
            (new(At(2), [Update("u2")], [Link(planner)]), $"it links '{planner}' twice"),
            (new(At(2), [Update("u2")], [Link(later), Link(later)]), $"it links '{later}' twice"),
            (new(At(2), [Update("u2")], [Link(third) with { Mark = "a.b" }]), $"its link of '{third}': 'a.b' is not an instance's own mark"),
            (new(At(2), [Update("u2")], [Link(third) with { Mark = "#4" }]), $"its link of '{third}': its parent and its mark make another key"),
            (new(At(2), [Update("u2")], [Link(third) with { Parent = first }]), $"its link of '{third}': '#3' is an iteration's or an item's, and it stands in no loop's visit"),
            (new(At(2), [Update("u2")], [Link(within)]), $"its link of '{within}': it stands in '{later}', which no link holds"),
            (new(At(2), [Update("u2")], [Link(within), Link(later) with { Mark = "last" }]), $"its link of '{later}': its parent and its mark make another key"),
            (new(At(2), [Update("u2", step: third)]), $"its update 'u2' names '{third}', which none of its links holds"),
            (new(At(2), [Update("u2", step: third)], [Link(third)]), null),
            (new(At(2), [Update("u2", step: within)], [Link(within), Link(later)]), null),
            (new(At(2), [Update("u1", "e1", planner), Update("u2", "e2", planner)]), null),
            (new(At(2), [Update("u2") with { Pieces = [OwedPiece("one")] }]), "its update 'u2' holds its pieces, and a change says them beside it"),
            (new(At(2), Pieces: [new("u9", 1, [new(1, OwedPiece("one"))])]), "it changes the pieces of 'u9', an update the run took none of"),
            (new(At(2), Pieces: [new("u1", 0), new("u1", 1, [new(1, OwedPiece("one"))])]), "it changes the pieces of 'u1' twice"),
            (new(At(2), Pieces: [new("u1", Count: null, [new(1, OwedPiece("one"))])]), "its update 'u1': it has none of its pieces decided, and puts some"),
            (new(At(2), Pieces: [new("u1", -1)]), "its update 'u1': its pieces do not stand each in a place of its own, in order, from 1 to -1"),
            (new(At(2), Pieces: [new("u1", 2, [new(1, OwedPiece("one"))])]), "its update 'u1': its pieces do not stand each in a place of its own, in order, from 1 to 2"),
            (new(At(2), Pieces: [new("u1", 2, [new(1, OwedPiece("one")), new(3, OwedPiece("two"))])]), "its update 'u1': its pieces do not stand each in a place of its own, in order, from 1 to 2"),
            (new(At(2), Pieces: [new("u1", 2, [new(2, OwedPiece("one")), new(1, OwedPiece("two"))])]), "its update 'u1': its pieces do not stand each in a place of its own, in order, from 1 to 2"),
            (new(At(2), Pieces: [new("u1", 1, [new(1, OwedPiece("one") with { Kind = "moved" })])]), "its update 'u1': its piece 1 is of the kind 'moved', and a piece is one of 'added', 'changed', 'removed' or 'told'"),
            (new(At(2), Pieces: [new("u1", 2, [new(1, OwedPiece("one")), new(2, OwedPiece("one"))])]), "its update 'u1': its pieces name the work item 'one' twice, and a work item is named by one piece of an update"),
            (new(At(2), Pieces: [new("u1", 1, [new(1, OwedPiece("one") with { Placed = third })])]), $"its update 'u1' names '{third}', which none of its links holds"),
            (new(At(2), [Update("u2")], [Link(third)], [new("u2", 1, [new(1, OwedPiece("one") with { Placed = third })])]), null),
            (new(At(2), Pieces: [new("u1", 0)]), null),
        })
        {
            Assert.Equal(problem, change.Problem(held));
        }

        // A record whose updates do not stand in the places their ids say is damaged: the id the next one is given would be one it holds.
        Assert.Equal("its update 'u3' is out of order: ids are u<n>, in the order taken", new FlowUpdatesFile(1, "r1", At(0), [Update("u1"), Update("u3")]).Problem());

        // What may follow is read against the pieces the update holds: one put names no other's work item, and where fewer stay none is past them.
        var piecewise = held.With(new FlowUpdatesChange(At(2), Pieces: [new("u1", 2, [new(1, OwedPiece("one")), new(2, OwedPiece("two"))])]));

        foreach (var (pieces, problem) in new (FlowPiecesChange Pieces, string? Problem)[]
        {
            (new("u1", 2, [new(2, OwedPiece("one"))]), "its update 'u1': its pieces name the work item 'one' twice, and a work item is named by one piece of an update"),
            (new("u1", 1, [new(2, OwedPiece("three"))]), "its update 'u1': its pieces do not stand each in a place of its own, in order, from 1 to 1"),
            (new("u1", 2, [new(1, OwedPiece("two")), new(2, OwedPiece("one"))]), null),
            (new("u1", 1, [new(1, OwedPiece("two"))]), null),
            (new("u1", 3, [new(3, OwedPiece("three"))]), null),
            (new("u1", Count: null), null),
        })
        {
            Assert.Equal(problem, new FlowUpdatesChange(At(3), Pieces: [pieces]).Problem(piecewise));
        }
    }

    /// <summary>
    /// A piece of an update that changes is written alone, however many its update holds: what one of ten, of a hundred and of
    /// a thousand writes is the same to the byte - its place, and nothing the update says of itself - so the pieces of one
    /// update, each ended in turn, write what grows with how many there are. What changes nothing writes nothing, and what
    /// the update says of itself is written without its pieces.
    /// </summary>
    [Fact]
    public void APieceThatChanges_IsWrittenAlone_HoweverManyItsUpdateHolds()
    {
        var costs = new List<long>();

        foreach (var held in new[] { 10, 100, 1_000 })
        {
            using var temp = new TempDirectory();
            var run = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            Directory.CreateDirectory(run.Directory);

            var files = new CountedFiles(new HarnessFactory().FileSystem);
            var store = new OrchestrationStore(files, new HarnessFactory().Output);
            var file = Owing(("u1", null, [.. Enumerable.Range(1, held).Select(n => OwedPiece($"item-{n}"))]));

            void Writes(FlowUpdatesFile next) => store.WriteFlowUpdates(run, file = next);
            JsonObject Last() => JsonNode.Parse(File.ReadLines(run.UpdatesFile).Last())!.AsObject();

            Writes(file);
            files.Forget();

            foreach (var n in new[] { 3, 7 })
            {
                Writes(file.Put([file.Of("u1")!.WithPiece($"item-{n}", piece => piece with { Ended = "it ended" })], OrchestrationKit.Spelt));
                costs.Add(files.WrittenTo(OrchestratorLayout.UpdatesFileName));
                files.Forget();

                var line = Last();
                var pieces = Assert.Single(line["pieces"]!.AsArray())!;

                Assert.Null(line["put"]);
                Assert.Equal(("u1", held, n), (pieces["update"]!.GetValue<string>(), pieces["count"]!.GetValue<int>(), Assert.Single(pieces["put"]!.AsArray())!["at"]!.GetValue<int>()));
            }

            Writes(file.Put([file.Of("u1")!.WithPiece("item-3", piece => piece with { Ended = "it ended" }).WithPiece("none of them", piece => piece with { Ended = "it ended" })], OrchestrationKit.Spelt));
            Assert.Equal(0, files.WrittenTo(OrchestratorLayout.UpdatesFileName));

            Writes(file.Put([file.Of("u1")! with { State = FlowUpdateStates.Failed, Why = "no plan holds" }], OrchestrationKit.Spelt));
            Assert.Null(Last()["pieces"]);
            Assert.Null(Assert.Single(Last()["put"]!.AsArray())!["pieces"]);

            // Another process reads what the changes left: every piece in its place, those changed as they are now.
            var read = new OrchestrationStore(new HarnessFactory().FileSystem, new HarnessFactory().Output).ReadFlowUpdates(run)!.Of("u1")!;

            Assert.Equal(FlowUpdateStates.Failed, read.State);
            Assert.Equal(Enumerable.Range(1, held).Select(n => ($"item-{n}", n is 3 or 7 ? "it ended" : null)), read.ThePieces.Select(piece => (piece.ItemName()!, piece.Ended)));
            Assert.Equal("it ended", read.PieceOf("item-7")!.Ended);
        }

        // "held" is said in as many digits as it has: nothing else of a line grows with it.
        Assert.Equal([costs[0], costs[0], costs[0] + 1, costs[0] + 1, costs[0] + 2, costs[0] + 2], costs);
    }

    /// <summary>The pieces of one update, each ended in turn and each end written as a change of its own, take work linear in how many there are - to change, to say what changed, to hold the change to what stands and to read it back.</summary>
    [Fact]
    public void ThePiecesOfAnUpdate_EndedOneByOne_TakeWorkLinearInThem()
        => LinearWork.Holds(
            held =>
            {
                var file = Owing(("u1", null, [.. Enumerable.Range(1, held).Select(n => OwedPiece($"item-{n}"))]));

                return () =>
                {
                    var read = FlowUpdatesFile.Begun("r1").With(file.Whole()!);

                    for (var n = 1; n <= held; n++)
                    {
                        var next = file.Put([file.Of("u1")!.WithPiece($"item-{n}", piece => piece with { Ended = "it ended" })], OrchestrationKit.Spelt);
                        var change = next.Since(file)!;

                        Assert.Null(change.Problem(read));
                        (file, read) = (next, read.With(change));
                    }

                    Assert.All(read.Of("u1")!.ThePieces, piece => Assert.Equal("it ended", piece.Ended));
                };
            },
            1_000,
            "the pieces of one plan update, each ended in turn");

    /// <summary>
    /// The pieces of one update, each ended in turn, cost nothing of what the update says of itself, however much that is:
    /// the update here says as many problems as it holds pieces, read through a view that counts each look, and the
    /// amendment as many characters, each text made of it counted - so an end that writes out what the update says, or makes
    /// the amendment's part of the request again, to tell that neither changed costs pieces times text. Red where a piece's
    /// put compares what the update says by writing it (FlowUpdatesFile.Change), or the request's kept text by making the
    /// amendment's part (FlowAmendedInput.Take).
    /// </summary>
    [Fact]
    public void ThePiecesOfAnUpdate_EndedOneByOne_CostNothingOfWhatTheUpdateSays()
    {
        _ = LinearWork.Holds(
            held =>
            {
                var problems = DssHarness.Core.Work.Looked<string>([.. Enumerable.Range(1, held).Select(n => $"problem {n}")]);
                var file = FlowUpdatesFile.Begun("r1").Put([Owed("u1", "check", Pieces(held)) with { Problems = problems }], OrchestrationKit.Spelt);

                return () => EndedEach(held, () => file, next => file = next);
            },
            1_000,
            "the pieces of one plan update that says as many problems, each ended in turn");

        _ = LinearWork.Holds(
            held =>
            {
                var file = FlowUpdatesFile.Begun("r1").Put([Owed("u1", null, Pieces(held)) with { Amendment = new string('x', held) }], OrchestrationKit.Spelt);
                var input = FlowAmendedInput.Of("build it", file.Amendments());

                return () =>
                {
                    var read = input.Whole();
                    EndedEach(held, () => file, next => input.Take((file = next).Of("u1")!));
                    Assert.Equal(read, input.Whole());
                };
            },
            1_000,
            "the pieces of one amendment of as many characters, each ended in turn");

        static FlowUpdatePiece[] Pieces(int held) => [.. Enumerable.Range(1, held).Select(n => OwedPiece($"item-{n}"))];

        static void EndedEach(int held, Func<FlowUpdatesFile> file, Action<FlowUpdatesFile> put)
        {
            for (var n = 1; n <= held; n++)
            {
                put(file().Put([file().Of("u1")!.WithPiece($"item-{n}", piece => piece with { Ended = "it ended" })], OrchestrationKit.Spelt));
            }

            Assert.All(file().Of("u1")!.ThePieces, piece => Assert.Equal("it ended", piece.Ended));
        }
    }

    /// <summary>
    /// What the run owes, withdraws and tells, and which update names a work item, asked after each end of a piece of one
    /// update - half of them owed, half telling work each names - takes work linear in the pieces, and is answered as the
    /// pieces stand: owed until the last one ended, the told work and the named item found whatever ended. Red where a
    /// question of an update whole goes through every piece of it at each change of one (FlowUpdatesFile.AskedBy, ToldTo,
    /// Naming), or where the keys an update is found by are read again though the
    /// update carried them on (EntryIndex.With).
    /// </summary>
    [Fact]
    public void WhatAnUpdateOwesAndTells_AskedAfterEachEndOfItsPieces_TakesWorkLinearInThem()
        => LinearWork.Holds(
            held =>
            {
                var ids = OrchestrationKit.Spelt;
                FlowUpdatePiece[] pieces =
                [
                    .. Enumerable.Range(1, held).Select(n => OwedPiece($"item-{n}")),
                    Withdrawing("gone"),
                    .. Enumerable.Range(1, held).Select(n => new FlowUpdatePiece(FlowUpdatePieceKinds.Told, For: $"work-{n}", Changed: "it is built otherwise")),
                ];
                var file = FlowUpdatesFile.Begun("r1").Put([Owed("u1", null, pieces)], ids);

                return () =>
                {
                    for (var n = 1; n <= held; n++)
                    {
                        file = file.Put([file.Of("u1")!.WithPiece($"item-{n}", piece => piece with { Ended = "it ended" })], ids);

                        Assert.Equal(n < held ? 1 : 0, file.Owing().Count);
                        Assert.Single(file.Withdrawing());
                        Assert.Same(file.Of("u1"), Assert.Single(file.Naming($"item-{n}")));
                        var told = Assert.Single(file.ToldTo([ids.IdFor($"work-{n}")!], ids));
                        Assert.Equal($"work-{n}", Assert.Single(told.ToldTo([ids.IdFor($"work-{n}")!], ids)).For);
                        Assert.Equal(0, file.StandingCount());
                    }

                    file = file.Put([file.Of("u1")!.WithPiece("gone", piece => piece with { Ended = "it ended" })], ids);
                    Assert.Empty(file.OwingOrWithdrawing());
                    Assert.Empty(file.ToldTo([ids.IdFor("work")!], ids));
                };
            },
            1_000,
            "what one plan update owes and tells, asked as its pieces end in turn");

    /// <summary>
    /// An update whose piece names another work item than the one in its place did - planned again - is found by the name it
    /// gives now, and no more by the one it gave. Red where the names an update's pieces were read to give are kept whatever
    /// a piece put names (FlowUpdatePieces.NamedItems).
    /// </summary>
    [Fact]
    public void AnUpdateWhosePieceNamesAnotherWorkItem_IsFoundByTheNameItGivesNow()
    {
        var ids = OrchestrationKit.Spelt;
        var file = FlowUpdatesFile.Begun("r1").Put([Owed("u1", null, [OwedPiece("the parser"), OwedPiece("the lexer")])], ids);

        Assert.Equal(["u1"], file.Naming("the parser").Select(update => update.Id));

        var pieces = FlowUpdatePieces.With(file.Of("u1")!.Pieces, new FlowPiecesChange("u1", 2, [new FlowPlacedPiece(1, OwedPiece("the printer"))]));
        var now = file.Put([file.Of("u1")! with { Pieces = pieces }], ids);

        Assert.Empty(now.Naming("the parser"));
        Assert.Equal(["u1"], now.Naming("the printer").Select(update => update.Id));
        Assert.Equal(["u1"], now.Naming("the lexer").Select(update => update.Id));
        Assert.Equal(["u1"], file.Naming("the parser").Select(update => update.Id));
    }

    /// <summary>
    /// The work an update tells, asked of each step it tells, takes work linear in its pieces where the updates are read from
    /// the document an earlier release kept them in, before anything puts the update again, as where they are read from this
    /// build's log. Red where the pieces read from that document stay the plain list they came in, gone through whole at
    /// each question (FlowUpdateEntry.Pieces).
    /// </summary>
    [Fact]
    public void WhatAnUpdateOfAnEarlierReleaseTells_AskedOfEachStep_TakesWorkLinearInItsPieces()
    {
        using var temp = new TempDirectory();

        LinearWork.Holds(
            held =>
            {
                var ids = OrchestrationKit.Spelt;
                var run = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), $"r{held}");
                Directory.CreateDirectory(run.Directory);
                FlowUpdatePiece[] pieces = [.. Enumerable.Range(1, held).Select(n => new FlowUpdatePiece(FlowUpdatePieceKinds.Told, For: $"work-{n}", Changed: "it is built otherwise"))];
                var whole = EarlierRelease.KeepWhole(run.UpdatesFile, Owing(("u1", null, pieces)));
                var update = new OrchestrationStore(new HarnessFactory().FileSystem, new HarnessFactory().Output).ReadFlowUpdates(run)!.Of("u1")!;
                Assert.True(File.Exists(whole));
                Assert.False(File.Exists(run.UpdatesFile));

                return () =>
                {
                    for (var n = 1; n <= held; n++)
                    {
                        Assert.Equal($"work-{n}", Assert.Single(update.ToldTo([ids.IdFor($"work-{n}")!], ids)).For);
                    }
                };
            },
            1_000,
            "what one plan update an earlier release recorded tells, asked of each step it tells");
    }

    /// <summary>
    /// The work an update tells, asked of each step it tells, takes work linear in its pieces where the run gives it them as
    /// its plan stands, over the entry it had - before anything puts the update again. Red where the pieces given so stay the
    /// plain list they came in, gone through whole at each question (FlowUpdateEntry.Pieces).
    /// </summary>
    [Fact]
    public void WhatAnUpdateGivenItsPiecesTells_AskedOfEachStep_TakesWorkLinearInThem()
        => LinearWork.Holds(
            held =>
            {
                var ids = OrchestrationKit.Spelt;
                FlowUpdatePiece[] pieces = [.. Enumerable.Range(1, held).Select(n => new FlowUpdatePiece(FlowUpdatePieceKinds.Told, For: $"work-{n}", Changed: "it is built otherwise"))];
                var update = Owed("u1", null, []) with { Pieces = pieces };

                return () =>
                {
                    for (var n = 1; n <= held; n++)
                    {
                        Assert.Equal($"work-{n}", Assert.Single(update.ToldTo([ids.IdFor($"work-{n}")!], ids)).For);
                    }
                };
            },
            1_000,
            "what one plan update given its pieces tells, asked of each step it tells");

    /// <summary>
    /// The updates an earlier release kept whole, each with its pieces inside it, are read as they were written, and go on
    /// from the first change as this build keeps them: every piece held, in its place, and one planned again taking its pieces
    /// back, fewer or none.
    /// </summary>
    [Fact]
    public void TheUpdatesOfAnEarlierRelease_HoldTheirPiecesInside_AndGoOnAsALog()
    {
        using var temp = new TempDirectory();
        var run = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        Directory.CreateDirectory(run.Directory);

        OrchestrationStore Store() => new(new HarnessFactory().FileSystem, new HarnessFactory().Output);
        IEnumerable<(string?, string?)>? Held() => Store().ReadFlowUpdates(run)!.Of("u1")!.Pieces?.Select(piece => (piece.ItemName(), piece.Ended));

        var whole = EarlierRelease.KeepWhole(run.UpdatesFile, Owing(("u1", null, [OwedPiece("one"), OwedPiece("two"), OwedPiece("three")])));
        Assert.Contains("\"pieces\"", File.ReadAllText(whole), StringComparison.Ordinal);
        Assert.Equal([("one", null), ("two", null), ("three", null)], Held()!);

        var store = Store();

        void Change(Func<FlowUpdateEntry, FlowUpdateEntry> change)
        {
            var file = store.ReadFlowUpdates(run)!;
            store.WriteFlowUpdates(run, file.Put([change(file.Of("u1")!)], OrchestrationKit.Spelt));
        }

        Change(update => update.WithPiece("two", piece => piece with { Ended = "it ended" }));
        Assert.Equal([("one", null), ("two", "it ended"), ("three", null)], Held()!);

        Change(update => update with { Pieces = [OwedPiece("two")] });
        Assert.Equal([("two", null)], Held()!);

        Change(update => update with { Pieces = [] });
        Assert.Equal([], Held()!);

        Change(update => update with { Pieces = null });
        Assert.Null(Held());

        Change(update => update with { Pieces = [OwedPiece("one"), OwedPiece("two")] });
        Assert.Equal([("one", null), ("two", null)], Held()!);
    }

    /// <summary>
    /// An update put links each instance it names first, and none it finds linked, and the update an inbox entry was taken as
    /// is found by the entry, one that added an iteration by the iteration, and those that stand in a state by the state: at
    /// the same steps after ten updates, each naming an instance of its own, as after a thousand.
    /// </summary>
    [Fact]
    public void AnUpdatePut_CostsWhatItNames_HoweverManyTheRunTook()
    {
        var costs = new List<long>();

        foreach (var held in new[] { 10, 1_000 })
        {
            var ids = new FlowInstanceTree(keyed: true);
            var loop = ids.Member(null, "rounds", 1);
            FlowUpdateEntry Update(int n) => new(FlowUpdateIds.Of(n), FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: "more", Inbox: $"e{n}", Step: loop, AddedIteration: ids.IterationAt(loop, n));
            var file = FlowUpdatesFile.Begun("r1").Put([.. Enumerable.Range(1, held).Select(Update)], ids);
            var next = Update(held + 1);
            var before = file;

            Assert.Equal(held + 1, file.Links!.Count);
            Assert.Equal("u7", file.Took("e7")?.Id);
            Assert.Null(file.Took("e0"));
            Assert.Equal("u7", file.Added(ids.IterationAt(loop, 7))?.Id);
            Assert.Equal(held, file.In(FlowUpdateStates.Done).Count);

            costs.Add(DssHarness.Core.Work.Counted(() =>
            {
                file = file.Put([next, file.Of("u7")! with { State = FlowUpdateStates.Failed }], ids);
                Assert.Equal(next.Id, file.Took(next.Inbox!)?.Id);
                Assert.Equal(next.Id, file.Added(next.AddedIteration!)?.Id);
                Assert.Equal(["u7"], file.In(FlowUpdateStates.Failed).Select(update => update.Id));
            }));

            Assert.Equal(new FlowInstanceLink(next.AddedIteration!, loop, ids.LinkOf(next.AddedIteration!).Mark), file.Links[^1]);
            Assert.Equal(held + 2, file.Links.Count);
            Assert.Equal((FlowUpdateStates.Failed, "u7"), (file.Updates[6].State, file.Took("e7")?.Id));
            Assert.Null(file.Problem());

            // What an update added and took back stands no more, and no one is found by it.
            Assert.Null(file.Put([file.Of("u7")! with { AddedWithdrawnBy = "u8" }], ids).Added(ids.IterationAt(loop, 7)));
            Assert.Equal(held, file.In(FlowUpdateStates.Done).Count);

            var change = file.Since(before)!;

            Assert.Equal((2, 1), (change.Put!.Count, change.Links!.Count));
            Assert.Null(change.Problem(before));
        }

        Assert.Single(costs.Distinct());
        Assert.True(costs[0] > 0);
    }

    /// <summary>
    /// Every question the engine asks of the run's plan updates as it goes on - by cause, by the set a changed answer
    /// changes, what is owed, withdrawn or drawn again, what told the work of an instance (its own or a scope around
    /// it), an added iteration that stands, was taken back or was taken back for a step's skip, the updates that added an
    /// iteration, the opening a check raised its update at, the
    /// loop an update added to, the newest in a state, those of given ids - answers
    /// exactly the updates it finds, and costs the same steps after ten updates of another kind as after a thousand, asked
    /// again after a change too - one that settles what was owed, moves an update that told work from under way to done and
    /// takes back the iteration that stood, so each answer that reads a state or a taking back moves with it: each is read
    /// from the record's kept index, carried on by the change, never made again from every update the run took; the updates
    /// handed whole are read through a view that counts each read. Red where a change carries an index without reading each
    /// update it puts again.
    /// </summary>
    [Fact]
    public void TheQuestionsTheEngineAsksOfItsUpdates_CostWhatTheyFind_HoweverManyTheRunTook()
    {
        var costs = new List<long>();

        foreach (var held in new[] { 10, 1_000 })
        {
            var ids = new FlowInstanceTree(keyed: true);
            var loop = ids.Member(null, "rounds", 1);
            var check = ids.Member(null, "check", 1);
            var owed = new FlowUpdatePiece("added", new JsonObject { ["name"] = "one" }, OwedTo: loop);
            var withdrawing = new FlowUpdatePiece("removed", new JsonObject { ["name"] = "two" }, OwedTo: loop, Withdrawal: true);
            var told = new FlowUpdatePiece("told", For: "rounds", Changed: "the parser moved");
            var iteration = ids.IterationAt(loop, 1);
            var fix = ids.Member(iteration, "fix", 1);
            var toldIn = new FlowUpdatePiece("told", For: "rounds#1", Changed: "the parser moved");
            string Id(int n) => FlowUpdateIds.Of(held + n);
            FlowUpdateEntry Done(int n) => new(Id(n), FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: "more");
            FlowUpdateEntry[] asked =
            [
                Done(1) with { Cause = FlowUpdateCauses.ChangedAnswer, Amendment = null, Question = "q1", FromAnswer = "a", ToAnswer = "b" },
                Done(2) with { Cause = FlowUpdateCauses.PlanCheck, Amendment = null, Check = check, Problems = ["late"] },
                Done(3) with { Pieces = [owed] },
                Done(4) with { Pieces = [withdrawing] },
                Done(5) with { Pieces = [] },
                Done(6) with { Pieces = [told] },
                Done(7) with { AddedIteration = ids.IterationAt(loop, 2), AddedWithdrawnBy = Id(8) },
                Done(8) with { AddedIteration = ids.IterationAt(loop, 1) },
                Done(9) with { Pieces = [toldIn, told with { For = "nowhere" }] },
                Done(10) with { State = FlowUpdateStates.UnderWay, Pieces = [told] },
            ];
            var file = FlowUpdatesFile.Begun("r1").Put(
                [.. Enumerable.Range(1, held).Select(n => new FlowUpdateEntry(FlowUpdateIds.Of(n), FlowUpdateCauses.Amendment, FlowUpdateStates.Failed, At(1), Amendment: "less")), .. asked],
                ids);

            void Answers(bool changed)
            {
                Assert.Equal([Id(1)], file.OfCause(FlowUpdateCauses.ChangedAnswer).Select(update => update.Id));
                Assert.Equal([Id(1)], file.Changing("q1").Select(update => update.Id));
                Assert.Empty(file.Changing("q2"));
                Assert.Equal([Id(2)], file.OfCause(FlowUpdateCauses.PlanCheck).Select(update => update.Id));
                Assert.Equal([Id(2)], file.RaisedAtOpening(check, static raised => raised, ids).Select(update => update.Id));
                Assert.Empty(file.RaisedAtOpening(loop, static raised => raised, ids));
                Assert.Equal(changed ? [] : new[] { Id(3) }, file.Owing().Select(update => update.Id));
                Assert.Equal([Id(4)], file.Withdrawing().Select(update => update.Id));
                Assert.Equal(changed ? [Id(6), Id(10)] : new[] { Id(6) }, file.ToldTo(ids.WorkIdsOf(loop), ids).Select(update => update.Id));
                // A step in the loop's iteration is told what was told the loop, whose work is that of each of its iterations.
                Assert.Equal(changed ? [Id(6), Id(9), Id(10)] : new[] { Id(6), Id(9) }, file.ToldTo(ids.WorkIdsOf(fix), ids).Select(update => update.Id));
                Assert.Empty(file.ToldTo(ids.WorkIdsOf(check), ids));
                Assert.Equal(changed ? [Id(7), Id(8)] : new[] { Id(7) }, file.TakenBack().Select(update => update.Id));
                Assert.Equal([Id(7)], file.TakenBackFor($"taken back by {Id(8)}", static update => $"taken back by {update.AddedWithdrawnBy}", ids).Select(update => update.Id));
                Assert.Empty(file.TakenBackFor($"taken back by {Id(7)}", static update => $"taken back by {update.AddedWithdrawnBy}", ids));
                Assert.Equal(changed ? new[] { Id(8) } : [], file.TakenBackFor($"taken back by {Id(9)}", static update => $"taken back by {update.AddedWithdrawnBy}", ids).Select(update => update.Id));
                Assert.Equal(changed ? [] : new[] { Id(8) }, file.Adding(ids.IterationAt(loop, 1)).Select(update => update.Id));
                Assert.Empty(file.Adding(ids.IterationAt(loop, 2)));
                Assert.Equal(changed ? [] : new[] { Id(8) }, file.Standing().Select(update => update.Id));
                Assert.Equal(changed ? 0 : 1, file.StandingCount());
                Assert.Equal(changed ? [] : new[] { Id(8) }, file.AddedTo(loop, ids).Select(update => update.Id));
                Assert.Equal(changed ? Id(10) : Id(9), file.NewestIn(FlowUpdateStates.Done)?.Id);
                Assert.Equal(FlowUpdateIds.Of(held), file.NewestIn(FlowUpdateStates.Failed)?.Id);

                // Those of given ids come in the order taken, each once, whatever order they were asked in.
                Assert.Equal([Id(1), Id(3)], file.Named([Id(3), Id(1), Id(3)]).Select(update => update.Id));
                Assert.Empty(file.Named(null));
            }

            // The first ask makes the indexes, which every ask and change after it carries on.
            Answers(changed: false);

            // The updates handed whole are read through a counted view: a look through them all is a step for each.
            Assert.Equal((long)(held + asked.Length), DssHarness.Core.Work.Counted(() => _ = file.Updates.Select(update => update.Id).ToList()));

            costs.Add(DssHarness.Core.Work.Counted(() =>
            {
                file = file.Put(
                    [
                        file.Of(Id(3))! with { Pieces = [owed with { Placed = loop }] },
                        file.Of(Id(10))! with { State = FlowUpdateStates.Done },
                        file.Of(Id(8))! with { AddedWithdrawnBy = Id(9) },
                    ],
                    ids);
                Answers(changed: true);
            }));
        }

        Assert.Single(costs.Distinct());
        Assert.True(costs[0] > 0);
    }

    /// <summary>
    /// Each index of the plan updates whose keys an update is read to over the run's instances - the opening a check raised
    /// its update at, the loop an update added to, the work an update told, why a step drawn for a round taken back ended -
    /// is kept for the tree it was read over: asked over another tree, it is made again and answers as that tree reads each
    /// update, never as the first tree did. Red where one is kept whatever tree asks: it answers by the first tree's keys.
    /// </summary>
    [Fact]
    public void AKeptIndexOfTheUpdates_AskedOverAnotherTree_IsMadeAgainForIt()
    {
        var ids = new FlowInstanceTree(keyed: true);
        var loop = ids.Member(null, "rounds", 1);
        var check = ids.Member(null, "check", 1);
        var told = new FlowUpdatePiece("told", For: "rounds", Changed: "the parser moved");
        FlowUpdateEntry Done(int n) => new(FlowUpdateIds.Of(n), FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: "more");
        var file = FlowUpdatesFile.Begun("r1").Put(
            [
                Done(1) with { Cause = FlowUpdateCauses.PlanCheck, Amendment = null, Check = check, Problems = ["late"] },
                Done(2) with { Pieces = [told] },
                Done(3) with { AddedIteration = ids.IterationAt(loop, 2), AddedWithdrawnBy = "u4" },
                Done(4) with { AddedIteration = ids.IterationAt(loop, 1) },
            ],
            ids);

        // Each index made over the run's own tree first.
        Assert.Equal(["u1"], file.RaisedAtOpening(check, static raised => raised, ids).Select(update => update.Id));
        Assert.Equal(["u4"], file.AddedTo(loop, ids).Select(update => update.Id));
        Assert.Equal(["u2"], file.ToldTo(ids.WorkIdsOf(loop), ids).Select(update => update.Id));
        Assert.Equal(["u3"], file.TakenBackFor("taken back by u4", static update => $"taken back by {update.AddedWithdrawnBy}", ids).Select(update => update.Id));

        // Another tree reads the same updates otherwise: one that spells its instances, and holds none of the run's keys.
        var other = new FlowInstanceTree(keyed: false);
        var spelt = other.Member(null, "rounds", 1);

        Assert.Equal(["u1"], file.RaisedAtOpening("elsewhere", static _ => "elsewhere", other).Select(update => update.Id));
        Assert.Empty(file.RaisedAtOpening(check, static _ => "elsewhere", other));
        Assert.Empty(file.AddedTo(loop, other));
        Assert.Equal(["u2"], file.ToldTo(other.WorkIdsOf(spelt), other).Select(update => update.Id));
        Assert.Equal(["u3"], file.TakenBackFor("withdrawn by u4", static update => $"withdrawn by {update.AddedWithdrawnBy}", other).Select(update => update.Id));
        Assert.Empty(file.TakenBackFor("taken back by u4", static update => $"withdrawn by {update.AddedWithdrawnBy}", other));
    }

    /// <summary>
    /// What <c>updates.jsonl</c> links is each instance once, however many entries name one under it: made and held to what
    /// links hold in work linear in the entries and the run's depth, each entry here naming an instance one deeper than the
    /// one before it - put at once, as a record is read whole, and one after another, as the run takes them, each change
    /// held to its own link alone, however deep what it stands in does.
    /// </summary>
    [Fact]
    public void TheLinksOfAKeyedRunsUpdates_AreMadeAndHeldTo_InWorkLinearInThem_AnyDepth()
    {
        LinearWork.HoldsAtAnySize(
            depth =>
            {
                var (ids, updates) = Deeper(depth);

                return () =>
                {
                    var linked = FlowUpdatesFile.Begun("r1").Put(updates, ids);
                    Assert.Equal(depth, linked.Links!.Count);
                    Assert.Null(linked.Problem());
                };
            },
            "the links of a run's updates");

        LinearWork.Holds(
            depth =>
            {
                var (ids, updates) = Deeper(depth);

                return () =>
                {
                    var file = FlowUpdatesFile.Begun("r1");

                    foreach (var update in updates)
                    {
                        var before = file;
                        file = file.Put([update], ids);
                        Assert.Null(file.Since(before)!.Problem(before));
                    }

                    Assert.Equal(depth, file.Links!.Count);
                };
            },
            200,
            "the links of a run's updates, one after another");

        static (FlowInstanceTree Ids, IReadOnlyList<FlowUpdateEntry> Updates) Deeper(int depth)
        {
            var ids = new FlowInstanceTree(keyed: true);
            var updates = new List<FlowUpdateEntry>();

            for (string? scope = null; updates.Count < depth;)
            {
                scope = ids.Member(scope, "a", 1);
                updates.Add(new FlowUpdateEntry($"u{updates.Count + 1}", FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: "more", Step: scope));
            }

            return (ids, updates);
        }
    }

    /// <summary>
    /// A withdrawal is owed the first round that opens after the check that raised its update, which waited for the update:
    /// a round a session reads back before that check takes none of it, the first after it takes it - with each older
    /// withdrawal of its name - and no round later finds it. A name newer work bears is withdrawn no more: it waits for the
    /// item that carries the work, which settles the withdrawal with it. Red where a withdrawal is taken by any round that
    /// opened.
    /// </summary>
    [Fact]
    public void AWithdrawal_IsOwedTheFirstRoundThatOpens_AfterTheCheckThatRaisedItsUpdate()
    {
        var owed = new FlowOwedWork(Owing(
            ("u1", "rounds#1.item-check", [Withdrawing("gone"), Withdrawing("back")]),
            ("u2", "rounds#2.item-check", [Withdrawing("gone"), OwedPiece("back"), Withdrawing("late")])));

        // The newest piece of 'gone' is the second update's: the round between the two checks opened before it was owed.
        owed.Drawn("rounds#1.item-check");
        owed.Drawn("rounds#1.items");
        Assert.Empty(owed.TakeWithdrawals());

        owed.Drawn("rounds#2.item-check");
        Assert.Equal((true, false), (owed.Withdraws("gone"), owed.Owes("gone")));
        Assert.Equal([("u1", "gone"), ("u2", "gone"), ("u2", "late")], Said(owed.TakeWithdrawals()));
        Assert.Empty(owed.TakeWithdrawals());
        Assert.Equal((false, false), (owed.Withdraws("gone"), owed.Owes("gone")));

        Assert.Equal((false, true), (owed.Withdraws("back"), owed.Owes("back")));
        Assert.Equal([("u1", "back")], Said(owed.Take("back", "u1")));
        Assert.Equal([("u2", "back")], Said(owed.Take("back", "u2")));
        Assert.True(owed.IsEmpty);
    }

    /// <summary>
    /// A withdrawal of an update no check raised is owed the first round that opens after the step that planned the update, as
    /// one a check raised is owed the first after that check: a round read back that opened before takes none of it. Red where
    /// only the check that raised an update is waited for, for such a withdrawal is then never read as taken.
    /// </summary>
    [Fact]
    public void AWithdrawalOfAnAmendment_IsOwedTheFirstRoundThatOpens_AfterTheStepThatPlannedIt()
    {
        var owed = new FlowOwedWork(FlowUpdatesFile.Begun("r1").Put([Owed("u1", null, [Withdrawing("gone")]) with { Step = "planning.planupdate" }], OrchestrationKit.Spelt));

        owed.Drawn("rounds#1.items");
        Assert.Empty(owed.TakeWithdrawals());
        owed.Drawn("planning.planupdate");
        Assert.Equal([("u1", "gone")], Said(owed.TakeWithdrawals()));
    }

    /// <summary>
    /// What updates owe a round differs from what the check that opens it was handed where a name is owed a piece of an update
    /// the check was not handed - work whatever the name, a withdrawal where the check's list holds it or it was handed the
    /// name - or where a name it was handed is owed nothing any more; the newest update that changed it is the one said: for a
    /// name owed nothing, the newest done that names it, which settled it, or the one it was handed by where none is newer. It
    /// does not where each name is owed what was handed, nor where only a withdrawal of a name the list never held came since.
    /// Red where a piece added since is passed over, where a withdrawal of the check's own item is, where the oldest is said,
    /// or where a name owed nothing is said by the update it was handed by though a newer one settled it.
    /// </summary>
    [Fact]
    public void WhatARoundIsOwed_DiffersFromWhatItsCheckWasHanded_WhereAPieceCameOrWentSince()
    {
        var owed = new FlowOwedWork(Owing(("u1", null, [OwedPiece("one")]), ("u2", null, [OwedPiece("two"), Withdrawing("own")])));

        Assert.Equal([new FlowJoined("one", "u1"), new FlowJoined("two", "u2"), new FlowJoined("own", "u2")], owed.Joined!);
        Assert.Equal((false, (string?)null), Asked(owed, owed.Joined, "own"));

        // Handed less: the newest update it was not handed a piece of is said.
        Assert.Equal((true, "u2"), Asked(owed, null, "own"));
        Assert.Equal((true, "u1"), Asked(owed, [new FlowJoined("two", "u2"), new FlowJoined("own", "u2")]));

        // Another update's piece of a name it was handed.
        Assert.Equal((true, "u2"), Asked(owed, [new FlowJoined("one", "u1"), new FlowJoined("two", "u1"), new FlowJoined("own", "u2")]));

        // A withdrawal it was not handed: of an item its list holds, and of one it never held.
        FlowJoined[] work = [new FlowJoined("one", "u1"), new FlowJoined("two", "u2")];
        Assert.Equal((true, "u2"), Asked(owed, work, "own"));
        Assert.Equal((false, null), Asked(owed, work, "another"));

        // Handed more: a name that is owed nothing any more, said by the update it was handed by where no update done names it.
        Assert.Equal((true, "u1"), Asked(owed, [.. owed.Joined!, new FlowJoined("gone", "u1")], "own"));
        Assert.Equal((true, "u2"), Asked(new FlowOwedWork(Owing()), work));

        // A name handed that a newer update settled - its work withdrawn before it was built, the withdrawal ended - is said by
        // that update, though a later one owes the round what the check was handed of it.
        var settled = new FlowOwedWork(Owing(
            ("u1", null, [OwedPiece("gone") with { Ended = "withdrawn by update u2 before it was built" }]),
            ("u2", null, [Withdrawing("gone") with { Ended = "nothing was built and nothing is undone" }]),
            ("u3", null, [OwedPiece("other")])));
        Assert.Equal((true, "u2"), Asked(settled, [new FlowJoined("gone", "u1"), new FlowJoined("other", "u3")]));
        Assert.Equal((false, null), Asked(new FlowOwedWork(Owing()), null));
        Assert.Null(new FlowOwedWork(Owing()).Joined);

        static (bool Differs, string? By) Asked(FlowOwedWork owed, IReadOnlyList<FlowJoined>? joined, params string[] listed)
            => (owed.DiffersFrom(joined, listed.Contains, out var by), by);
    }

    /// <summary>
    /// Whether what a round is owed differs from what its check was handed is asked in work linear in the two, however the names
    /// of each are ordered: each name is looked up in the other. Counted by the steps taken, at three sizes, never by a clock.
    /// Red where each name owed goes over all the check was handed.
    /// </summary>
    [Fact]
    public void WhetherWhatARoundIsOwedDiffers_IsAsked_InWorkLinearInWhatIsOwed()
        => LinearWork.Holds(
            size =>
            {
                var owed = new FlowOwedWork(Owing([.. Enumerable.Range(1, size).Select(n => (FlowUpdateIds.Of(n), (string?)null, new[] { OwedPiece($"item {n}") }))]));
                var joined = owed.Joined!.Reverse().ToList();

                return () => Assert.False(owed.DiffersFrom(joined, static _ => false, out _));
            },
            100,
            "whether what a round is owed differs from what its check was handed");

    /// <summary>
    /// A round that opens now is owed every withdrawal owed still, for every check that raised an update is drawn - one of an
    /// update that names neither a check nor a step among them, which no round a session reads back is owed, nothing saying which it was.
    /// </summary>
    [Fact]
    public void ARoundThatOpensNow_IsOwedEveryWithdrawalOwedStill()
    {
        var updates = Owing(("u1", null, [Withdrawing("unsaid")]), ("u2", "rounds#2.item-check", [Withdrawing("gone"), OwedPiece("more")]));
        var read = new FlowOwedWork(updates);

        read.Drawn("rounds#2.item-check");
        Assert.Equal([("u2", "gone")], Said(read.TakeWithdrawals()));

        var opening = new FlowOwedWork(updates);

        opening.AllDrawn();
        Assert.Equal([("u1", "unsaid"), ("u2", "gone")], Said(opening.TakeWithdrawals()));
        Assert.Equal([("u2", "more")], Said(opening.Take("more", "u2")));
        Assert.True(opening.IsEmpty);
    }

    /// <summary>
    /// What the rounds a session reads back took of what plan updates owed them is read in work linear in the rounds and in
    /// the work items the updates name: a round takes its items' pieces each by its name, and the withdrawals it is owed
    /// without a look at those the rounds after it are. Each round here is owed one item and one withdrawal, by the update
    /// its own check raised. Counted by the steps taken, at three numbers of rounds, never by a clock. Red where each round
    /// goes over every name owed.
    /// </summary>
    [Fact]
    public void WhatTheRoundsTook_IsReadBack_InWorkLinearInTheRoundsAndTheItems()
        => LinearWork.Holds(
            size =>
            {
                var updates = Owing([.. Enumerable.Range(1, size).Select(n => (FlowUpdateIds.Of(n), (string?)$"rounds#{n}.item-check", new[] { OwedPiece($"item {n}"), Withdrawing($"gone {n}") }))]);

                return () =>
                {
                    var owed = new FlowOwedWork(updates);

                    for (var n = 1; n <= size; n++)
                    {
                        owed.Drawn($"rounds#{n}.item-check");
                        owed.Drawn($"rounds#{n}.items");
                        Assert.Equal([(FlowUpdateIds.Of(n), $"item {n}")], Said(owed.Take($"item {n}", FlowUpdateIds.Of(n))));
                        Assert.Equal([(FlowUpdateIds.Of(n), $"gone {n}")], Said(owed.TakeWithdrawals()));
                    }

                    Assert.True(owed.IsEmpty);
                };
            },
            100,
            "what the rounds read back took of what updates owed them");

    /// <summary>
    /// What plan updates owe is read of the updates that owe a piece still or withdraw one, never of every update the run
    /// took: a reading beside ten times as many updates whose work was carried already costs what it did, and owes what it
    /// did, once the record's index was asked for and an update taken since. A run reads it at each check's start and each
    /// round's opening, so a session of as many updates as it is long would cost its length times over. Counted by the steps
    /// taken, never by a clock. Red where every update is read.
    /// </summary>
    [Fact]
    public void WhatUpdatesOwe_IsReadOfTheUpdatesThatOweStill_NeverOfEveryUpdateTheRunTook()
    {
        var few = Reading(10);
        Assert.Equal("newest more; newest gone", few.Owed);
        Assert.Equal(few, Reading(100));

        // The cost of reading what is owed beside so many carried updates, and what it reads, the newest update said so.
        static (long Steps, string Owed) Reading(int carried)
        {
            var updates = Owing([.. Enumerable.Range(1, carried).Select(n => (FlowUpdateIds.Of(n), (string?)null, new[] { OwedPiece($"item {n}") with { Placed = $"rounds#{n}.items[0]" } }))]);

            // The first reading makes the record's index, which every change and reading after it carries on.
            Assert.True(new FlowOwedWork(updates).IsEmpty);
            updates = updates.Put([Owed(FlowUpdateIds.Of(carried + 1), "rounds#2.item-check", [OwedPiece("more"), Withdrawing("gone")])], OrchestrationKit.Spelt);

            FlowOwedWork? owed = null;
            var steps = DssHarness.Core.Work.Counted(() => owed = new FlowOwedWork(updates));
            owed!.AllDrawn();
            var newest = FlowUpdateIds.Of(carried + 1);
            return (steps, string.Join("; ", Said(owed.Take("more", newest)).Concat(Said(owed.TakeWithdrawals())).Select(one => $"{(one.Update == newest ? "newest" : one.Update)} {one.Name}")));
        }
    }

    /// <summary>
    /// The updates that owe a piece or withdraw a work item still are read of the record's own index in one look: each once -
    /// one that owes and withdraws both too - in the order the run took them, and no update whose work was carried. The one
    /// owner of "each once, in the order taken", which what updates owe is read through (<see cref="FlowOwedWork"/>). Red
    /// where either kind is left out, or one that is both is said twice.
    /// </summary>
    [Fact]
    public void TheUpdatesThatOweOrWithdrawStill_AreEachReadOnce_InTheOrderTaken()
    {
        var updates = Owing(
        [
            (FlowUpdateIds.Of(1), (string?)null, new[] { Withdrawing("gone") }),
            (FlowUpdateIds.Of(2), null, new[] { OwedPiece("carried") with { Placed = "rounds#2.items[0]" } }),
            (FlowUpdateIds.Of(3), "rounds#2.item-check", new[] { OwedPiece("more"), Withdrawing("less") }),
            (FlowUpdateIds.Of(4), null, new[] { OwedPiece("last") }),
        ]);

        Assert.Equal([FlowUpdateIds.Of(1), FlowUpdateIds.Of(3), FlowUpdateIds.Of(4)], updates.OwingOrWithdrawing().Select(update => update.Id));
    }

    /// <summary>
    /// The newest instance of a work item is the last of its name in the newest round that holds one: one that joined an
    /// older round after a newer round opened - visited again in its place there - is no newer than the newer round's. What
    /// is asked for an instance itself is the newest but that one. A round the run took back is none it reached.
    /// </summary>
    [Fact]
    public void TheNewestInstanceOfAWorkItem_IsTheLastOfItsName_InTheNewestRoundThatHoldsOne()
    {
        var rounds = new FlowRounds();
        Assert.Null(rounds.Newest);
        Assert.Null(rounds.ItemNamed("one"));

        var (first, second, undrawn) = (Round("items"), Round("items+2"), Round("items+3"));
        rounds.Open(first);
        var (one, again) = (ItemOf(first, 0), ItemOf(first, 1));
        rounds.Join("one", one);
        Assert.Same(one, rounds.ItemNamed("one"));
        Assert.Null(rounds.NamedAlike("one", one));

        rounds.Join("one", again);
        Assert.Equal((again, one), (rounds.ItemNamed("one"), rounds.NamedAlike("one", again)));

        rounds.Open(second);
        Assert.Equal((second, again), (rounds.Newest, rounds.ItemNamed("one")));

        var newest = ItemOf(second, 0);
        rounds.Join("one", newest);
        var late = ItemOf(first, 2);
        rounds.Join("one", late);
        Assert.Equal((newest, late, newest), (rounds.ItemNamed("one"), rounds.NamedAlike("one", newest), rounds.NamedAlike("one", late)));
        Assert.Null(rounds.ItemNamed("two"));

        rounds.Open(undrawn);
        Assert.Same(undrawn, rounds.Newest);
        rounds.Forget(new HashSet<FlowInstance> { undrawn });
        Assert.Same(second, rounds.Newest);
    }

    /// <summary>
    /// The instance a piece of an update was placed in is the first it was given to, while it carries that piece: one
    /// visited again in its place for the same piece comes after it, and one given a later update's piece since carries the
    /// earlier one's no more.
    /// </summary>
    [Fact]
    public void TheInstanceAPieceWasPlacedIn_IsTheFirstItWasGivenTo_WhileItCarriesThatPiece()
    {
        var rounds = new FlowRounds();
        var round = Round("items");
        rounds.Open(round);
        var (one, again) = (ItemOf(round, 0), ItemOf(round, 1));

        Give(one, "u1");
        Give(again, "u1");
        Assert.Same(one, rounds.GivenTo("u1", "one"));
        Assert.Null(rounds.GivenTo("u1", "two"));
        Assert.Null(rounds.GivenTo("u2", "one"));

        Give(one, "u2");
        Assert.Same(one, rounds.GivenTo("u2", "one"));
        Assert.Null(rounds.GivenTo("u1", "one"));

        void Give(Scope item, string update)
        {
            item.PieceOf = update;
            rounds.Give(update, "one", item);
        }
    }

    /// <summary>
    /// The names a check is handed of the rounds are those carried as it was handed them, whatever joins a round while it runs:
    /// a name an item brings after is none of them - neither where the check asks for it nor where they are gone over - alone,
    /// with a few names more beside them, or with a few left out; a look handed after holds it. Red where the look answers of
    /// the names carried as it is asked.
    /// </summary>
    [Fact]
    public void TheNamesTheRoundsCarry_AreThoseOfTheMomentTheyWereHanded_WithAndWithoutOthers()
    {
        var rounds = new FlowRounds();
        var round = Round("items");
        rounds.Open(round);
        rounds.Join("one", ItemOf(round, 0));
        rounds.Join("two", ItemOf(round, 1));

        var handed = rounds.Carried;
        var more = handed.And(["owed"]);
        var fewer = handed.Without(["one"]);

        rounds.Join("three", ItemOf(round, 2));

        foreach (var (names, held) in new[] { (handed, new[] { "one", "two" }), (more, ["one", "two", "owed"]), (fewer, ["two"]), (rounds.Carried, ["one", "two", "three"]) })
        {
            Assert.Equal(held, names.All);
            Assert.Equal(held.Order(StringComparer.Ordinal), new[] { "one", "two", "three", "owed" }.Where(names.Holds).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// Names kept at their places are handed as they stand: each once, in the order of their places, one kept at two places
    /// until both let it go, and a look handed before a change answers as it did. Red where a look answers of what is kept as
    /// it is asked.
    /// </summary>
    [Fact]
    public void NamesKeptAtTheirPlaces_AreHandedAsTheyStand()
    {
        var kept = new FlowPlacedNames();
        kept.Keep(2, "two");
        kept.Keep(0, "one");
        var before = kept.Now;

        kept.Keep(1, "one");
        kept.Keep(2, null);
        Assert.Equal(["one"], kept.Now.All);
        kept.Keep(0, null);
        Assert.Equal((true, false), (kept.Now.Holds("one"), kept.Now.Holds("two")));
        kept.Keep(1, "three");
        Assert.Equal(["three"], kept.Now.All);

        Assert.Equal(["one", "two"], before.All);
        Assert.Equal((true, true, false), (before.Holds("one"), before.Holds("two"), before.Holds("three")));
    }

    /// <summary>
    /// A piece of a plan update is placed, one a round was owed joins it, and what an item's work goes on from is found, each
    /// by one look for the work item's name: work linear in the rounds and the items the run made. Each round here holds the
    /// one item every round carries and one of its own, each given a piece of the round's update. Counted by the steps
    /// taken, at three numbers of rounds, never by a clock. Red where an instance is sought round by round, or item by item.
    /// </summary>
    [Fact]
    public void AWorkItemsInstances_AreFoundByItsName_InWorkLinearInTheRoundsAndTheItems()
        => LinearWork.Holds(
            size =>
            {
                var made = Enumerable.Range(1, size).Select(n => Round($"items+{n}")).Select(round => (Round: round, Every: ItemOf(round, 0), Own: ItemOf(round, 1))).ToList();

                return () =>
                {
                    var rounds = new FlowRounds();
                    Scope? before = null;

                    for (var at = 0; at < made.Count; at++)
                    {
                        var (round, every, own) = made[at];
                        rounds.Open(round);

                        foreach (var (name, item) in new[] { ("every", every), ($"own {at}", own) })
                        {
                            Assert.Null(rounds.GivenTo($"u{at}", name));
                            rounds.Join(name, item);
                            item.PieceOf = $"u{at}";
                            rounds.Give($"u{at}", name, item);
                            Assert.Equal((item, item), (rounds.ItemNamed(name), rounds.GivenTo($"u{at}", name)));
                        }

                        Assert.Same(before, rounds.NamedAlike("every", every));
                        Assert.Null(rounds.NamedAlike($"own {at}", own));
                        before = every;
                    }
                };
            },
            100,
            "the instances of a run's work items, each found by its name");

    /// <summary>
    /// The updates of a run, each done: its id, the check that raised it - none for an amendment - and the pieces it owes;
    /// each as its record holds one, an amendment with its text and a plan check's with the problem it found.
    /// </summary>
    private static FlowUpdatesFile Owing(params IReadOnlyList<(string Id, string? Check, FlowUpdatePiece[] Pieces)> updates)
        => FlowUpdatesFile.Begun("r1").Put(
            [.. updates.Select(update => Owed(update.Id, update.Check, update.Pieces))],
            OrchestrationKit.Spelt);

    /// <summary>The update <paramref name="id"/>, done, with its <paramref name="pieces"/>: an amendment, or what the check <paramref name="check"/> raised where one is named.</summary>
    private static FlowUpdateEntry Owed(string id, string? check, FlowUpdatePiece[] pieces)
        => check is null
            ? new FlowUpdateEntry(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: "build it", Pieces: pieces)
            : new FlowUpdateEntry(id, FlowUpdateCauses.PlanCheck, FlowUpdateStates.Done, At(1), Check: check, Problems: ["the plan missed a step"], Pieces: pieces);

    /// <summary>A piece that adds the work item <paramref name="name"/>, owed to a round that has not opened.</summary>
    private static FlowUpdatePiece OwedPiece(string name) => new(FlowUpdatePieceKinds.Added, new JsonObject { ["name"] = name }, Changed: "it is built", OwedTo: "the next iteration of 'rounds'");

    /// <summary>A piece that takes the work item <paramref name="name"/> out of the list of a round that has not opened.</summary>
    private static FlowUpdatePiece Withdrawing(string name) => new(FlowUpdatePieceKinds.Removed, new JsonObject { ["name"] = name }, Changed: "it is not built", OwedTo: "the next iteration of 'rounds'", Withdrawal: true);

    /// <summary>Each piece taken, by its update and its work item's name.</summary>
    private static IEnumerable<(string Update, string? Name)> Said(IReadOnlyList<(string Update, FlowUpdatePiece Piece)> taken)
        => taken.Select(one => (one.Update, one.Piece.ItemName()));

    /// <summary>A visit of a work-item group, <paramref name="id"/>.</summary>
    private static FlowInstance Round(string id) => new(id, DeclaredSteps.Alone("items"), OrchestrationKit.Spelt);

    /// <summary>The item <paramref name="index"/> of <paramref name="round"/>.</summary>
    private static Scope ItemOf(FlowInstance round, int index) => new($"{round.Id}[{index.ToString(CultureInfo.InvariantCulture)}]", round.Place, null, FlowValue.Missing, index, null, round);

    /// <summary>
    /// An <c>updates.json</c> an earlier release wrote names its instances by their spellings and links none: it is read
    /// as written, and what it added is said as that release said it - read of the run's instances, never taken apart as
    /// text, so a round added to a group inside an iteration is no iteration of the loop around it.
    /// </summary>
    [Fact]
    public void AnEarlierReleasesUpdates_AreReadAsWritten_WhatTheyAddedSaidAsItSaidIt()
    {
        var ids = new FlowInstanceTree(keyed: false);
        var file = new FlowUpdatesFile(1, "r1", At(1), [new FlowUpdateEntry("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: "more", AddedIteration: "rounds#3")]);

        Assert.Null(file.Problem());
        Assert.Null(file.Put(file.Updates, ids).Links);
        Assert.Equal("rounds#3", FlowInstanceTree.Of(Flow("Running", 1), file).Spelt("rounds#3"));

        foreach (var (iteration, said) in new[]
        {
            ("rounds#3", "round 3 of 'rounds'"),
            ("a.rounds+2#3", "round 3 of 'a.rounds+2'"),
            ("build.items+2", "round 2 of 'build.items'"),
            ("rounds#2.items+2", "round 2 of 'rounds#2.items'"),
            ("items+2[0]", "'items+2[0]'"),
            ("build.items", "'build.items'"),
        })
        {
            Assert.Equal(said, FlowReports.IterationSaidOf(ids, iteration));
        }

        Assert.True(FlowGrants.AddedTo(file.Updates[0], "rounds", ids));
        Assert.False(FlowGrants.AddedTo(file.Updates[0] with { AddedIteration = "rounds#2.items+2" }, "rounds", ids));
        Assert.False(FlowGrants.AddedTo(file.Updates[0] with { AddedIteration = "rounds#2.items+2" }, "rounds#2.items", ids));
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
        Assert.Equal("build it", FlowAmendedInput.Of("build it", []).Whole());

        Assert.Equal(
            "build it\n\namended at 2026-10-29 14:00:00:\nin fact, only the parser",
            FlowAmendedInput.Of("build it", [new FlowUpdateEntry("u1", "amendment", "done", At(0), Amendment: "in fact, only the parser", Through: "amend-orchestrator-request")]).Whole());

        Assert.Equal(
            "build it\n\namended at 2026-10-29 14:00:00:\nfirst\n\namended at 2026-10-29 14:01:00, and no plan holds it:\nsecond",
            FlowAmendedInput.Of("build it",
            [
                new FlowUpdateEntry("u1", "amendment", "done", At(0), Amendment: "first"),
                new FlowUpdateEntry("u2", "amendment", "failed", At(1), Amendment: "second"),
            ]).Whole());

        Assert.Equal(
            "build it",
            FlowAmendedInput.Of("build it", [new FlowUpdateEntry("u1", "amendment", "refused", At(0), Amendment: "narrowed away", Why: "past its work items")]).Whole());
    }

    /// <summary>
    /// The input kept as amendments are taken reads as one made of them all at once, whatever became of each since: one that
    /// fails or is refused after the input was read changes what it reads and leaves those after it, each is added to it
    /// once - counted, so the readings of as many amendments as a run takes cost what they are - and what it read before an
    /// amendment holds those taken before it alone. Red where a change of one read already is passed by, and where a reading
    /// goes over every amendment again (FlowAmendedInput.Take, FlowAmendedInput.Before).
    /// </summary>
    [Fact]
    public async Task TheInputKeptAsAmendmentsAreTaken_ReadsAsOneMadeOfThemAll_EachAddedOnce()
    {
        FlowUpdateEntry Amended(int number, string state) => new(FlowUpdateIds.Of(number), "amendment", state, At(number), Amendment: $"change {number}");
        var input = FlowAmendedInput.Of("build it", []);
        Assert.False(input.Any);

        foreach (var number in new[] { 1, 2, 3 })
        {
            input.Take(Amended(number, "underWay"));
            _ = input.Whole();
        }

        input.Take(new FlowUpdateEntry("u4", "planCheck", "done", At(4)));
        Assert.Equal(FlowAmendedInput.Of("build it", [Amended(1, "done"), Amended(2, "done"), Amended(3, "done")]).Whole(), input.Whole());

        input.Take(Amended(2, "failed"));
        Assert.Equal(FlowAmendedInput.Of("build it", [Amended(1, "done"), Amended(2, "failed"), Amended(3, "done")]).Whole(), input.Whole());
        Assert.Equal(FlowAmendedInput.Of("build it", [Amended(1, "done")]).Whole(), input.Before("u2"));
        Assert.Equal("build it", input.Before("u1"));

        input.Take(Amended(1, "refused"));
        Assert.Equal(FlowAmendedInput.Of("build it", [Amended(2, "failed"), Amended(3, "done")]).Whole(), input.Whole());
        Assert.True(input.Any);

        _ = await LinearWork.HoldsAsync(
            size => () =>
            {
                var kept = FlowAmendedInput.Of("build it", []);

                for (var number = 1; number <= size; number++)
                {
                    kept.Take(Amended(number, "underWay"));
                    _ = kept.Before(FlowUpdateIds.Of(number));
                    _ = kept.Whole();
                    kept.Take(Amended(number, "done"));
                }

                return Task.CompletedTask;
            },
            20);
    }

    /// <summary>
    /// The gates every change passes, read of a run's state in one file: a run that is done has nothing to go back
    /// to; one a person's <c>fail</c> ended the run over is gone on with by no session; one past the step its <c>amend.before</c> names has a plan that is no longer changed; one past the work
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
            FlowUpdateGates.Refused(Flow("Done", round: 2).PlacedIn(definition with { Amend = open }), null, FlowUpdateCauses.Amendment));

        // Past the step before names.
        Assert.Equal(
            "run 'r1' has started 'notes': what it built is being written down, and its plan is no longer changed. Start a run for the answer once this one has ended",
            FlowUpdateGates.Refused(Flow("Paused", round: 1).PlacedIn(definition with { Amend = gates }), null, FlowUpdateCauses.ChangedAnswer));

        // Past the work items of the last round: 2 by its own bound, 0 that updates may add.
        Assert.Equal(
            "run 'r1' is past the work items of round 2 of 'rounds', the last it can run (2 by its own bound, and the 0 that amend.maxAddedIterations lets updates add): nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(Flow("Paused", round: 2).PlacedIn(definition with { Amend = addsNothing }), null, FlowUpdateCauses.Amendment));

        // Ended for good by a person's fail, whose failure stands: no session goes on past it. One whose failure alone ended
        // the run is run again by the session that goes on, and one a person's fail let the run pass over ended nothing.
        Assert.Equal(
            "run 'r1' is over: 'i2' failed and an answer ended the run over it, which stands, so no session goes on past it and nothing would carry the change out. Start a run for the request",
            FlowUpdateGates.Refused(Ended("endedRun", "visitBound").PlacedIn(definition with { Amend = open }), null, FlowUpdateCauses.Amendment));
        Assert.Equal(
            "run 'r1' is over: 'i2' failed and an answer ended the run over it, which stands, so no session goes on past it and nothing would carry the change out. Start a run for the answer",
            FlowUpdateGates.Refused(Ended("endedRun", "visitBound").PlacedIn(definition with { Amend = open }), null, FlowUpdateCauses.ChangedAnswer));
        Assert.Null(FlowUpdateGates.Refused(Ended("endedRun", null).PlacedIn(definition with { Amend = open }), null, FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(Ended("passedOver", "visitBound").PlacedIn(definition with { Amend = open }), null, FlowUpdateCauses.Amendment));

        static FlowFile Ended(string failure, string? question)
        {
            var flow = Flow("Failed", round: 1);
            return flow with { Steps = [.. flow.Steps.Select(step => step.Instance == "i2" ? step with { State = "Failed", Failure = failure, EndedByQuestion = question } : step)] };
        }

        // The round before the last still carries work, and one still open carries its own.
        Assert.Null(FlowUpdateGates.Refused(Flow("Paused", round: 1).PlacedIn(definition with { Amend = addsNothing }), null, FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(Flow("Paused", round: 2, groupRunning: true).PlacedIn(definition with { Amend = addsNothing }), null, FlowUpdateCauses.Amendment));

        // One never run - the run ended before it - carries it too: the session that goes on draws it again.
        var before = Flow("Failed", round: 2);
        Assert.Null(FlowUpdateGates.Refused((before with { Steps = [.. before.Steps.Select(step => step.Step == "rounds.items" ? step with { State = "NotRun" } : step)] }).PlacedIn(definition with { Amend = addsNothing }), null, FlowUpdateCauses.Amendment));

        // A loop the definition leaves open - no maxIterations - is never past its work items by these gates.
        var unbounded = Definition("""
            name: flow
            steps:
              - name: notes
                type: orient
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

        Assert.Null(FlowUpdateGates.Refused(Flow("Paused", round: 9).PlacedIn(unbounded with { Amend = open }), null, FlowUpdateCauses.Amendment));

        // Where the amend block names no before, and the run is not done and not past its work items, it takes one.
        Assert.Null(FlowUpdateGates.Refused(Flow("Paused", round: 0).PlacedIn(definition with { Amend = open }), null, FlowUpdateCauses.Amendment));
    }

    /// <summary>
    /// A loop around the work-item group that is itself inside a loop counts the rounds of its newest visit alone against
    /// its bound: the rounds an earlier visit of it ran - in an earlier iteration of the loop around it - never make the
    /// gates refuse a change its newest visit still carries out.
    /// </summary>
    [Fact]
    public void ALoopInsideALoop_CountsTheRoundsOfItsNewestVisit_NeverThoseAnEarlierVisitRan()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: outer
                repeat:
                  until: 'false'
                  maxIterations: 2
                steps:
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
            """) with
        {
            Amend = new FlowAmend(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "planner.replan", Then: null, Scope: "x", WhenAddScope: "outer.rounds.items.build", WhenChangeScope: "outer.rounds.items.build", WhenRemoveScope: "outer.rounds.items.build", MaxAddedIterations: 0),
        };

        // The first iteration of the outer loop ran both rounds its loop may run; the second's loop is in its first.
        FlowFile Run(string newest) => new(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0,
            [
                new FlowStepRecord("i1", "outer", true, "Running", 1, 1, [], []),
                new FlowStepRecord("i2", "outer.rounds", true, "Done", 1, 1, [], [], Iteration: 1),
                new FlowStepRecord("i3", "outer.rounds.items", true, "Done", 1, 1, [], [], Iteration: 1),
                new FlowStepRecord("i4", "outer.rounds.items", true, "Done", 1, 1, [], [], Iteration: 2),
                new FlowStepRecord("i5", "outer.rounds", true, "Running", 1, 1, [], [], Iteration: 2),
                new FlowStepRecord("i6", "outer.rounds.items", true, newest, 1, 1, [], [], Iteration: 1),
            ],
            [],
            At(0));

        Assert.Null(FlowUpdateGates.Refused(Run("Running").PlacedIn(definition), null, FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(Run("Done").PlacedIn(definition), null, FlowUpdateCauses.Amendment));
    }

    /// <summary>
    /// A work-item group with no loop around it runs its own round and each round <c>amend.maxAddedIterations</c> lets
    /// updates add - a visit of the group run again: the gates take a change while a round may still be added or the
    /// newest is under way, and refuse it, saying why, once the newest has ended and no round more is run - the rounds
    /// counted by the updates' entries, never by the group's visits, a redirect's among them, nor by the instances of
    /// its work items - or once a group around it ended otherwise than done and draws nothing more, for nothing draws a
    /// round of it again.
    /// </summary>
    [Fact]
    public void AGroupWithNoLoopAroundIt_IsPastItsWorkItems_OnceTheLastRoundItMayRunHasEnded()
    {
        var one = RoundsWithNoLoopAround();
        var none = one with { Amend = one.Amend! with { MaxAddedIterations = 0 } };
        var ids = new FlowInstanceTree(keyed: false);

        // Its own round ended, with one round still to be added; the added round under way; its own under way; and a
        // second visit a redirect drew, which no update added.
        Assert.Null(FlowUpdateGates.Refused(Rounds("Running", "Done").PlacedIn(one), Added(0), FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(Rounds("Running", "Done", "Running").PlacedIn(one), Added(1), FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(Rounds("Running", "Running").PlacedIn(none), Added(0), FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(Rounds("Running", "Done", "Done").PlacedIn(one), Added(0), FlowUpdateCauses.Amendment));

        // One never run - the run ended before it - has not ended: the session that goes on draws it again, the change in it.
        Assert.Null(FlowUpdateGates.Refused(Rounds("Running", "NotRun").PlacedIn(none), Added(0), FlowUpdateCauses.Amendment));

        // The round an update added that has not opened yet - its entry names a visit the run does not hold - takes the
        // change, which joins it, though it is the one round the allowance lets updates add: until the check that opens
        // it - the check's visit drawn after the group's newest - has started, for that check is handed the work.
        Assert.Null(FlowUpdateGates.Refused(Rounds("Running", "Done").PlacedIn(one), Added(1), FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(Checked(Rounds("Running", "Done"), "NotStarted").PlacedIn(one), Added(1), FlowUpdateCauses.Amendment));
        Assert.Equal("rounds.items+2", FlowUpdateGates.PendingRound(ids, one, one.PlaceOf("rounds.items"), Steps(one, Rounds("Running", "Done")), Added(1).Updates));
        Assert.Equal("rounds.items+2", FlowUpdateGates.PendingRound(ids, one, one.PlaceOf("rounds.items"), Steps(one, Checked(Rounds("Running", "Done"), "NotStarted")), Added(1).Updates));
        Assert.Null(FlowUpdateGates.PendingRound(ids, one, one.PlaceOf("rounds.items"), Steps(one, Checked(Rounds("Running", "Done"), "Done")), Added(1).Updates));
        Assert.Null(FlowUpdateGates.PendingRound(ids, one, one.PlaceOf("rounds.items"), Steps(one, Rounds("Running", "Done", "Running")), Added(1).Updates));
        Assert.Null(FlowUpdateGates.PendingRound(ids, one, one.PlaceOf("rounds.items"), Steps(one, Rounds("Failed", "Done")), Added(1).Updates));

        // Once that check has started, the round opens with the work it was handed alone: a change is refused until the
        // round has opened, whatever the allowance leaves.
        Assert.Equal("rounds.items+2", FlowUpdateGates.RoundNotOpened(ids, one, one.PlaceOf("rounds.items"), Steps(one, Checked(Rounds("Running", "Done"), "Done")), Added(1).Updates));
        Assert.Equal(
            "run 'r1' has checked the work of round 2 of 'rounds.items', which update u1 added, and that round opens with that work alone: nothing would carry the change out before it has opened. Give the request again once it has opened, and it joins it",
            FlowUpdateGates.Refused(Checked(Rounds("Running", "Done"), "Running").PlacedIn(one with { Amend = one.Amend! with { MaxAddedIterations = 2 } }), Added(1), FlowUpdateCauses.Amendment));
        Assert.Equal(
            "round 2 of 'rounds.items', which an update added, has been checked with the work it carries, and opens with that alone",
            FlowUpdateGates.NoRoundMore(ids, one, one.PlaceOf("rounds.items"), Steps(one, Checked(Rounds("Running", "Done"), "Done")), FlowAddedRounds.Of(Added(1).Updates)));

        // The newest round has ended and no round more is run - the one added, or its own where none may be added.
        Assert.Equal(
            "run 'r1' is past the work items of 'rounds.items', with no loop around it: its last round has ended, and updates have added the 1 round(s) amend.maxAddedIterations allows - nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(Rounds("Running", "Done", "Failed").PlacedIn(one), Added(1), FlowUpdateCauses.Amendment));
        Assert.Equal(
            "run 'r1' is past the work items of 'rounds.items', with no loop around it: its last round has ended, and updates have added the 0 round(s) amend.maxAddedIterations allows - nothing would carry the change out. Start a run for the answer once this one has ended",
            FlowUpdateGates.Refused(Rounds("Running", "Done").PlacedIn(none), Added(0), FlowUpdateCauses.ChangedAnswer));

        // A group around it that ended failed, its record saying nothing took its failure, draws no round of it again,
        // whatever may still be added.
        Assert.Equal(
            "run 'r1' is past the work items of 'rounds.items', with no loop around it: its last round has ended, and 'rounds', the group around it, ended failed, its failure neither taken by a handler nor passed over or handed on by its policy, and draws nothing more - nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(Rounds("Failed", "Failed").PlacedIn(one), Added(0), FlowUpdateCauses.Amendment));
    }

    /// <summary>
    /// A group around the work-item group, which has no loop around it, that ended failed draws a round of it again where
    /// its record says its failure was settled with its visit kept - a handler took it, or its policy passed it over or
    /// handed it on - for the engine puts that group in progress again around the round an update adds, so the gates take
    /// the change as the engine carries it. Where the record says the failure is still owed, that it ended the run, or
    /// nothing at all - its handlers at work, or a record an earlier release wrote - the group draws nothing more, and the
    /// gates refuse the change, saying why.
    /// </summary>
    /// <param name="failure">Where the group's record says its failure left the run; null where it says nothing.</param>
    /// <param name="handledBy">What the group's record says took its failure; null where nothing did.</param>
    /// <param name="taken">Whether the gates take the change.</param>
    [Theory]
    [InlineData(null, "rounds.fix", true)]
    [InlineData("passedOver", null, true)]
    [InlineData("takenByGroup", null, true)]
    [InlineData("owed", null, false)]
    [InlineData("endedRun", null, false)]
    [InlineData(null, null, false)]
    public void AGroupAroundThatEndedFailed_DrawsARoundAgain_OnlyWhereItsRecordSaysItsFailureWasSettledWithItsVisitKept(string? failure, string? handledBy, bool taken)
    {
        var definition = RoundsWithNoLoopAround();
        var ids = new FlowInstanceTree(keyed: false);
        var rounds = Rounds("Failed", "Failed");
        var flow = rounds with { Steps = [rounds.Steps[0] with { Failure = failure, HandledBy = handledBy }, .. rounds.Steps.Skip(1)] };

        // The steps the gates read say the rule's answer for the group's own record, and nothing else's.
        Assert.Equal(
            [taken, .. Enumerable.Repeat(false, 3)],
            FlowUpdateGates.StepsOf(flow.PlacedIn(definition), ids).Select(step => step.FailureKept));
        Assert.Equal(
            taken ? null : "run 'r1' is past the work items of 'rounds.items', with no loop around it: its last round has ended, and 'rounds', the group around it, ended failed, its failure neither taken by a handler nor passed over or handed on by its policy, and draws nothing more - nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(flow.PlacedIn(definition), Added(0), FlowUpdateCauses.Amendment));
    }

    /// <summary>
    /// A group around the work-item group, which has no loop around it, that ended skipped draws a round of it again only
    /// where its record says a person's answer to its failure skipped it - a failure settled with its visit kept, for the
    /// engine puts that group in progress again around the round an update adds, as it does one whose failure a handler
    /// took - so the gates take the change as the engine carries it. Any other skip, and a record an earlier release wrote,
    /// which says nothing of the answer, draws nothing more, and the gates refuse the change, saying why.
    /// </summary>
    /// <param name="skippedOverItsFailure">What the group's record says of a person's answer to its failure; null where it says nothing.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void AGroupAroundThatEndedSkipped_DrawsARoundAgain_OnlyWhereItsRecordSaysAPersonsAnswerToItsFailureSkippedIt(bool? skippedOverItsFailure)
    {
        var definition = RoundsWithNoLoopAround();
        var ids = new FlowInstanceTree(keyed: false);
        var rounds = Rounds("Skipped", "Done");
        var flow = rounds with { Steps = [rounds.Steps[0] with { SkippedOverItsFailure = skippedOverItsFailure }, .. rounds.Steps.Skip(1)] };
        var taken = skippedOverItsFailure == true;

        // The steps the gates read say the rule's answer for the group's own record, and nothing else's.
        Assert.Equal(
            [taken, .. Enumerable.Repeat(false, 3)],
            FlowUpdateGates.StepsOf(flow.PlacedIn(definition), ids).Select(step => step.FailureKept));
        Assert.Equal(
            taken ? null : "run 'r1' is past the work items of 'rounds.items', with no loop around it: its last round has ended, and 'rounds', the group around it, ended skipped and draws nothing more - nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(flow.PlacedIn(definition), Added(0), FlowUpdateCauses.Amendment));
    }

    /// <summary>
    /// A group around the work-item group that is declared inside an item of a <c>forEach</c> has its visits per item: the
    /// gates read the visit of the item the group's newest round stands in - one that ended failed, its failure not settled,
    /// refuses the change as it does outside every item, whatever another item's visit says - and find it by its item in one
    /// look, never by going over the visits other items made after it: the gates' work is the same for four times the items.
    /// Red where the gates read only visits that stand in no item, or walk the group's visits to find the item's.
    /// </summary>
    [Fact]
    public void AGroupAroundTheWorkItemGroupInsideAnItem_IsReadInTheItemItsRoundStandsIn_InOneLook()
    {
        var definition = Definition("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: outer
                forEach: 'plan.items'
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
            """) with
        {
            Amend = new FlowAmend(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "plan", Then: null, Scope: "x", WhenAddScope: "outer.rounds.items.build", WhenChangeScope: "outer.rounds.items.build", WhenRemoveScope: "outer.rounds.items.build", MaxAddedIterations: null),
        };

        // The first item's rounds ended as first says, every other's as others says; the first's rounds was drawn before every
        // other item's, and its work-item group's round ended last of all - the round a change joins.
        FlowFile Run(int items, string first, string others)
        {
            List<FlowStepRecord> steps =
            [
                new FlowStepRecord("plan", "plan", false, "Done", 1, 1, [], []),
                new FlowStepRecord("outer", "outer", true, "Running", 1, 1, [], []),
                new FlowStepRecord("outer[0].rounds", "outer.rounds", true, first, 1, 1, [], [], Index: 0),
            ];

            for (var at = 1; at < items; at++)
            {
                var item = $"outer[{at.ToString(CultureInfo.InvariantCulture)}]";
                steps.Add(new FlowStepRecord($"{item}.rounds", "outer.rounds", true, others, 1, 1, [], [], Index: at));
                steps.Add(new FlowStepRecord($"{item}.rounds.check", "outer.rounds.check", false, "Done", 1, 1, [], [], Index: at));
                steps.Add(new FlowStepRecord($"{item}.rounds.items", "outer.rounds.items", true, "Done", 1, 1, [], [], Index: at));
            }

            steps.Add(new FlowStepRecord("outer[0].rounds.check", "outer.rounds.check", false, "Done", 1, 1, [], [], Index: 0));
            steps.Add(new FlowStepRecord("outer[0].rounds.items", "outer.rounds.items", true, "Done", 1, 1, [], [], Index: 0));

            return new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, steps, [], At(0));
        }

        (string? Refused, long Work) Gates(int items, string first, string others)
        {
            var placed = Run(items, first, others).PlacedIn(definition);
            var ids = FlowInstanceTree.Of(placed.Flow);
            var steps = FlowGateSteps.Of(FlowUpdateGates.StepsOf(placed, ids));
            string? refused = null;
            var work = DssHarness.Core.Work.Counted(() => refused = FlowUpdateGates.Refused(ids, definition, "r1", "Paused", steps, FlowAddedRounds.Of([]), FlowUpdateCauses.Amendment));
            return (refused, work);
        }

        var (few, many) = (Gates(5, "Failed", "Done"), Gates(20, "Failed", "Done"));

        Assert.Equal(
            "run 'r1' is past the work items of 'outer.rounds.items', with no loop around it: its last round has ended, and 'outer.rounds', the group around it, ended failed, its failure neither taken by a handler nor passed over or handed on by its policy, and draws nothing more - nothing would carry the change out. Start a run for the request once this one has ended",
            many.Refused);
        Assert.Equal(few.Refused, many.Refused);
        Assert.Equal(few.Work, many.Work);

        // The first item's rounds ended done: the failure of every other item's visit refuses nothing.
        Assert.Null(Gates(20, "Done", "Failed").Refused);
    }

    /// <summary>
    /// A loop around the work-item group that is declared inside an item of a <c>forEach</c> counts the rounds of the item the
    /// group's newest round stands in alone against its bound: the rounds another item's visit of the loop ran, drawn after
    /// that item's loop, never make the gates refuse a change its own loop still carries out - and its own rounds at the
    /// bound refuse it, though another item's round of the same iteration, drawn just before its last, is open still. Red
    /// where the rounds are read of the group in every item.
    /// </summary>
    [Fact]
    public void ALoopInsideAnItem_CountsTheRoundsOfItsOwnItem_NeverThoseAnotherItemRan()
    {
        var definition = ItemsAround("""
                  - name: rounds
                    repeat:
                      until: 'false'
                      maxIterations: 2
                    steps:
                      - name: items
                        forEach: 'plan.items'
                        steps:
                          - name: build
                            type: orient
            """, "outer.rounds.items.build", maxAdded: 0);

        // Both loops drawn, then the second item's two rounds, and last the first item's as rounds says.
        FlowFile Run(int rounds) => InItems(
            [
                Group("outer[0].rounds", "outer.rounds", "Running", 0),
                Group("outer[1].rounds", "outer.rounds", "Done", 1),
                Group("outer[1].rounds#1.items", "outer.rounds.items", "Done", 1, 1),
                Group("outer[1].rounds#2.items", "outer.rounds.items", "Done", 1, 2),
                .. Enumerable.Range(1, rounds).Select(round => Group($"outer[0].rounds#{round.ToString(CultureInfo.InvariantCulture)}.items", "outer.rounds.items", "Done", 0, round)),
            ]);

        Assert.Null(FlowUpdateGates.Refused(Run(1).PlacedIn(definition), null, FlowUpdateCauses.Amendment));
        Assert.Equal(
            "run 'r1' is past the work items of round 2 of 'rounds', the last it can run (2 by its own bound, and the 0 that amend.maxAddedIterations lets updates add): nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(Run(2).PlacedIn(definition), null, FlowUpdateCauses.Amendment));

        // The two loops side by side, the second item's second round open still as the first item's ends at its bound.
        var beside = InItems(
            [
                Group("outer[0].rounds", "outer.rounds", "Running", 0),
                Group("outer[1].rounds", "outer.rounds", "Running", 1),
                Group("outer[1].rounds#1.items", "outer.rounds.items", "Done", 1, 1),
                Group("outer[0].rounds#1.items", "outer.rounds.items", "Done", 0, 1),
                Group("outer[1].rounds#2.items", "outer.rounds.items", "Running", 1, 2),
                Group("outer[0].rounds#2.items", "outer.rounds.items", "Done", 0, 2),
            ]);

        Assert.StartsWith("run 'r1' is past the work items of round 2 of 'rounds'", FlowUpdateGates.Refused(beside.PlacedIn(definition), null, FlowUpdateCauses.Amendment), StringComparison.Ordinal);
    }

    /// <summary>
    /// A round a plan update added to a work-item group inside an item of a <c>forEach</c> takes a change until the check that
    /// opens it has started in that item: another item's check, drawn after the group's newest round, opens no round of it.
    /// Red where the check is read in every item.
    /// </summary>
    [Fact]
    public void ARoundAddedInsideAnItem_WaitsForTheCheckOfItsOwnItem_NeverAnothers()
    {
        var definition = ItemsAround("""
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
            """, "outer.rounds.items.build", maxAdded: 1);
        var updates = new FlowUpdatesFile(1, "r1", At(0), [new FlowUpdateEntry(FlowUpdateIds.Of(1), FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At(1), Amendment: "more", AddedIteration: "outer[0].rounds.items+2")]);

        // The first item's round ended, then the second item's check ran, its round not drawn yet; then what after says.
        FlowFile Run(params FlowStepRecord[] after) => InItems(
            [
                Group("outer[0].rounds", "outer.rounds", "Running", 0),
                Group("outer[1].rounds", "outer.rounds", "Running", 1),
                Check("outer[0].rounds.check", 0, 1),
                Group("outer[0].rounds.items", "outer.rounds.items", "Done", 0),
                Check("outer[1].rounds.check", 1, 1),
                .. after,
            ]);

        Assert.Null(FlowUpdateGates.Refused(Run().PlacedIn(definition), updates, FlowUpdateCauses.Amendment));

        // Its own item's check drawn again and done: the round opens with the work that check was handed alone.
        Assert.StartsWith(
            "run 'r1' has checked the work of round 2 of 'outer[0].rounds.items', which update u1 added, and that round opens with that work alone",
            FlowUpdateGates.Refused(Run(Check("outer[0].rounds.check+2", 0, 2)).PlacedIn(definition), updates, FlowUpdateCauses.Amendment),
            StringComparison.Ordinal);

        static FlowStepRecord Check(string instance, int item, int visit) => new(instance, "outer.rounds.check", false, "Done", 1, visit, [], [], Index: item);
    }

    /// <summary>
    /// A group around the work-item group with a <c>forEach</c> between them is read in the item that <c>forEach</c>'s visit
    /// stands in - found from the round's own item out, one loop's visit for each <c>forEach</c> between - so one that ended
    /// failed, its failure not settled, refuses the change whatever the other item's visit, drawn after it, says. Red where it
    /// is looked for in the round's own item, which no visit of it stands in, or in every item.
    /// </summary>
    [Fact]
    public void AGroupAroundAForEachAroundTheWorkItemGroup_IsReadInTheOuterItem()
    {
        var definition = ItemsAround("""
                  - name: rounds
                    steps:
                      - name: middle
                        forEach: 'plan.items'
                        steps:
                          - name: items
                            forEach: 'plan.items'
                            steps:
                              - name: build
                                type: orient
            """, "outer.rounds.middle.items.build", maxAdded: null);

        // The second item of outer drawn after the first, the round of the second item of the first's middle ended last of all.
        FlowFile Run(string first, string second) => InItems(
            [
                Group("outer[0].rounds", "outer.rounds", first, 0),
                Group("outer[0].rounds.middle", "outer.rounds.middle", "Done", 0),
                Group("outer[1].rounds", "outer.rounds", second, 1),
                Group("outer[1].rounds.middle", "outer.rounds.middle", "Done", 1),
                Group("outer[1].rounds.middle[0].items", "outer.rounds.middle.items", "Done", 0),
                Group("outer[0].rounds.middle[1].items", "outer.rounds.middle.items", "Done", 1),
            ]);

        Assert.Equal(
            "run 'r1' is past the work items of 'outer.rounds.middle.items', with no loop around it: its last round has ended, and 'outer.rounds', the group around it, ended failed, its failure neither taken by a handler nor passed over or handed on by its policy, and draws nothing more - nothing would carry the change out. Start a run for the request once this one has ended",
            FlowUpdateGates.Refused(Run("Failed", "Done").PlacedIn(definition), null, FlowUpdateCauses.Amendment));
        Assert.Null(FlowUpdateGates.Refused(Run("Done", "Failed").PlacedIn(definition), null, FlowUpdateCauses.Amendment));
    }

    /// <summary>
    /// The definition of a flow whose <c>outer</c>, a <c>forEach</c>, holds <paramref name="inside"/> - its steps, as deep as
    /// the file writes them there - and whose <c>amend</c> block owes the work of an update to <paramref name="work"/>.
    /// </summary>
    private static WorkflowDefinition ItemsAround(string inside, string work, int? maxAdded)
        => Definition($"name: flow\nsteps:\n  - name: plan\n    type: orient\n  - name: outer\n    forEach: 'plan.items'\n    steps:\n{inside}") with
        {
            Amend = new FlowAmend(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "plan", Then: null, Scope: "x", WhenAddScope: work, WhenChangeScope: work, WhenRemoveScope: work, MaxAddedIterations: maxAdded),
        };

    /// <summary>The state of a paused run of such a flow (<see cref="ItemsAround"/>): its plan done, <c>outer</c> under way, and <paramref name="inside"/> in the order the run made them.</summary>
    private static FlowFile InItems(IReadOnlyList<FlowStepRecord> inside)
        => new(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0,
            [
                new FlowStepRecord("plan", "plan", false, "Done", 1, 1, [], []),
                new FlowStepRecord("outer", "outer", true, "Running", 1, 1, [], []),
                .. inside,
            ],
            [],
            At(0));

    /// <summary>A group's own record in the item <paramref name="item"/> of the <c>forEach</c> nearest around it, and the iteration of the loop it stands in, where one holds it.</summary>
    private static FlowStepRecord Group(string instance, string step, string state, int item, int? iteration = null)
        => new(instance, step, true, state, 1, 1, [], [], Index: item, Iteration: iteration);

    /// <summary>
    /// The definition of a run whose work-item group, <c>rounds.items</c>, has no loop around it - the group <c>rounds</c>,
    /// whose check opens its rounds - and whose <c>amend</c> block owes it the work of an update and lets updates add as
    /// many rounds as they will.
    /// </summary>
    private static WorkflowDefinition RoundsWithNoLoopAround()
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

        return definition with { Amend = new FlowAmend(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "planner.replan", Then: null, Scope: "x", WhenAddScope: "rounds.items.build", WhenChangeScope: "rounds.items.build", WhenRemoveScope: "rounds.items.build", MaxAddedIterations: null) };
    }

    /// <summary>The run's state of <paramref name="flow"/> with the check that opens a round drawn once more after its rounds, standing as <paramref name="state"/> says.</summary>
    private static FlowFile Checked(FlowFile flow, string state)
        => flow with { Steps = [.. flow.Steps, new FlowStepRecord("rounds.check+2", "rounds.check", false, state, 1, 2, [], [])] };

    /// <summary>The steps of <paramref name="flow"/> as the gates read them, each by its instance's id and the step of <paramref name="definition"/> it is a visit of; none for a work item's own.</summary>
    private static FlowGateSteps Steps(WorkflowDefinition definition, FlowFile flow)
        => FlowGateSteps.Of([.. flow.Steps.Select(step => new FlowStepAt(step.Index is not null && step.Group ? null : definition.PlaceOf(step.Step), step.State, step.Group, step.Iteration, step.Index, step.Visit, step.Instance))]);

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

    /// <summary>The store takes one update into the run's record under its own lock, as one line of it: the id over every update the record holds, so two taken at once never share one.</summary>
    [Fact]
    public async Task TheStoreGivesEachUpdateItsOwnId_UnderTheRunsOwnLock()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig { Workflows = ["flow"] });

        var store = harness.OrchestrationStore;
        var run = new OrchestratorLayout("r1", Path.Combine(temp.Path, ".orchestrators", "r1"));
        harness.RunStands(run);

        var first = store.AddUpdate(run, At(0), id => new FlowUpdateEntry(id, "amendment", "queued", At(0), Amendment: "one", Through: "amend-orchestrator-request"));
        var second = store.AddUpdate(run, At(1), id => new FlowUpdateEntry(id, "amendment", "queued", At(1), Amendment: "two", Through: "amend-orchestrator-request"));

        Assert.Equal(("u1", "one"), (first.Id, first.Amendment));
        Assert.Equal(("u2", "two"), (second.Id, second.Amendment));
        Assert.Equal(["u1", "u2"], store.ReadSpeltUpdates(run)!.Updates.Select(update => update.Id));
        Assert.Equal("the run's plan updates", OrchestrationStore.UpdatesKind);
        Assert.Equal(
            ["u1", "u2"],
            File.ReadLines(run.UpdatesFile).Skip(1).Select(line => Assert.Single(JsonNode.Parse(line)!["put"]!.AsArray())!["id"]!.GetValue<string>()));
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

        Assert.Equal("rounds.items", RoundOpenedBy(shipped, "rounds.item-check"));
        Assert.Null(RoundOpenedBy(shipped, "planning.check"));
        Assert.Null(RoundOpenedBy(shipped, "recover.remedy-check"));
        Assert.Equal(["rounds.item-check"], Checks(shipped).Where(check => RoundOpenedBy(shipped, check) is not null));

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
        static FlowAmend AddingTo(string scope)
            => new(Input: "request", ChangedAnswerMinutes: 5, Before: null, Step: "planner.replan", Then: null, Scope: "x", WhenAddScope: scope, WhenChangeScope: scope, WhenRemoveScope: scope, MaxAddedIterations: null);

        // With no plan updates and no loop, a group runs once: its check opens no round.
        Assert.Null(RoundOpenedBy(once, "work.check"));
        Assert.Null(RoundOpenedBy(once, "check"));

        // The group plan updates owe their work to runs in rounds an update adds, in a group or at the flow's top; the
        // check of any other group, and a check no forEach expands from, opens none.
        Assert.Equal("work.items", RoundOpenedBy(once with { Amend = AddingTo("work.items.build") }, "work.check"));
        Assert.Null(RoundOpenedBy(once with { Amend = AddingTo("work.items.build") }, "check"));
        Assert.Equal("items", RoundOpenedBy(once with { Amend = AddingTo("items.build") }, "check"));
        Assert.Null(RoundOpenedBy(once with { Amend = AddingTo("items.build") }, "work.check"));
        Assert.Null(RoundOpenedBy(once with { Amend = AddingTo("items.build") }, "side"));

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
        Assert.Equal("rounds.items", RoundOpenedBy(looped, "rounds.check"));
        Assert.Null(RoundOpenedBy(looped, "rounds.items"));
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

        Assert.Equal("check", shipped.Amend!.Then);
        Assert.True(ChecksTheItemsARoundOpensWith(shipped, "rounds.item-check"));
        Assert.True(ChecksTheItemsARoundOpensWith(shipped, "planning.check"));
        Assert.False(ChecksTheItemsARoundOpensWith(shipped, "recover.remedy-check"));

        // Nor does the check of a way to split tests, which is no round's, though a loop asks for one again.
        var ways = Assert.Single(Checks(shipped), check => check == "shard-ways.ways.check");
        Assert.False(ChecksTheItemsARoundOpensWith(shipped, ways));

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
        // The rounds' check opens a round; the plan's check and the audit's read what it reads - the plan, and the audit
        // of the iteration before - so the items each checks are those a round opens with.
        Assert.True(ChecksTheItemsARoundOpensWith(flow, "rounds.item-check"));
        Assert.True(ChecksTheItemsARoundOpensWith(flow, "plan-check"));
        Assert.True(ChecksTheItemsARoundOpensWith(flow, "rounds.audit-check"));

        // Each names the group whose rounds open with what it checks, which the engine asks to say whether the round its
        // items open is the next: the one the run holds its items to the owed issues for.
        Assert.Equal(["rounds.items"], RoundsOpenedWith(flow, "rounds.item-check"));
        Assert.Equal(["rounds.items"], RoundsOpenedWith(flow, "plan-check"));
        Assert.Equal(["rounds.items"], RoundsOpenedWith(flow, "rounds.audit-check"));
        Assert.Empty(RoundsOpenedWith(flow, "side"));
        Assert.Empty(RoundsOpenedWith(flow, "recover.remedy-check"));

        // A check of a list no round opens with takes none, and neither does a recovery's, though it reads the plan.
        Assert.False(ChecksTheItemsARoundOpensWith(flow, "side"));
        Assert.False(ChecksTheItemsARoundOpensWith(flow, "recover.remedy-check"));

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

        Assert.False(ChecksTheItemsARoundOpensWith(once, "check"));
        Assert.Contains(
            $"(`{nameof(FlowUpdateGates)}.{nameof(FlowUpdateGates.ChecksTheItemsARoundOpensWith)}`, over `{nameof(FlowUpdateGates)}.{nameof(FlowUpdateGates.RoundsOpenedWith)}`,",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        // Which of them hold their list to the owed issues is the engine's one gate, as the run stands.
        Assert.Contains("is one gate (`FlowCoordinator.HoldsTheOwedIssues`): every check whose list the next round opens with", Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
    }

    /// <summary>Each plan check <paramref name="definition"/> declares, by its path.</summary>
    private static IEnumerable<string> Checks(WorkflowDefinition definition)
        => FlowScope.Declared(definition).Where(declared => declared.Step.Type == "validate-plan").Select(declared => declared.Path);

    /// <summary>The path of the group whose round the check at <paramref name="check"/> opens (<see cref="FlowUpdateGates.RoundOpenedBy"/>); null where it opens none.</summary>
    private static string? RoundOpenedBy(WorkflowDefinition definition, string check)
    {
        var placed = definition.PlaceOf(check);
        return FlowUpdateGates.RoundOpenedBy(definition, placed.Parent, placed.Step)?.Path;
    }

    /// <summary>Whether the check at <paramref name="check"/> checks the items a round opens with (<see cref="FlowUpdateGates.ChecksTheItemsARoundOpensWith"/>).</summary>
    private static bool ChecksTheItemsARoundOpensWith(WorkflowDefinition definition, string check)
    {
        var placed = definition.PlaceOf(check);
        return FlowUpdateGates.ChecksTheItemsARoundOpensWith(definition, placed.Parent, placed.Step);
    }

    /// <summary>The paths of the groups whose rounds open with what the check at <paramref name="check"/> checks (<see cref="FlowUpdateGates.RoundsOpenedWith"/>).</summary>
    private static IReadOnlyList<string> RoundsOpenedWith(WorkflowDefinition definition, string check)
    {
        var placed = definition.PlaceOf(check);
        return [.. FlowUpdateGates.RoundsOpenedWith(definition, placed.Parent, placed.Step).Select(group => group.Path)];
    }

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
