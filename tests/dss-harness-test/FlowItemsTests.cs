using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>
/// Which work item each instance of a run carries, where a group is opened again in the place of an earlier visit of it -
/// by a retry, a resume, a redirect or a raise made again, in the group itself or one around it: what each of its items
/// carries on is told by its whole value among the items of the visit whose place it took, and by nothing else; what
/// cannot be told is one item, whose changes nobody is known to have made; and so is what an earlier release recorded.
/// </summary>
public sealed class FlowItemsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A work item whose group is opened again - by a retry, or by a redirect - is the same item: what it changed holds what
    /// its first agent folded, and what that agent still holds - or, sent back by a redirect, what its deletion folded -
    /// though its second changed something else, with nothing in doubt and all of it known to be its own. One a resume of
    /// the failure that stopped the run takes up where it stood - or one after a crash right after the resume put its group
    /// in progress again - goes on in its own visit, its finished steps standing and its failed step run again: what it
    /// changed is what its one agent folded and still holds, nothing in doubt and all of it known to be its own.
    /// </summary>
    [Theory]
    [InlineData("retry")]
    [InlineData("resume")]
    [InlineData("crash")]
    [InlineData("redirect")]
    public async Task AnItemWhoseGroupIsOpenedAgain_KeepsWhatItChangedBefore(string how)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var definition = Parse($$"""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                dependsOn: [plan]
                forEach: plan.items
            {{(how == "retry" ? "    onFailure: pause" : "    onFailure: stop")}}
                steps:
                  - name: make
                    type: create-agent
                    agent: builder
                  - name: fold
                    type: fold
                    of: make
                    dependsOn: [make]
                  - name: verify
                    type: build
                    dependsOn: [fold]
            {{(how == "redirect" ? "      - {name: close, type: delete-agent, of: make, dependsOn: [verify]}" : string.Empty)}}
              - name: check
                type: build
                dependsOn: [items]
              - name: back
                type: orient
                on: {step: check, outcome: failure}
                then: items
            """);
        var asked = new List<ItemOwnChanges>();
        var failed = false;
        var runner = new Runner()
            .On("plan", _ => Task.FromResult(Planned(new JsonObject { ["name"] = "one" })))
            .On("make", async run =>
            {
                var worktree = await kit.CreateAgentAsync(run.Made!.Name);

                // The second agent finds what the first folded, and changes another file.
                OrchestrationKit.Write(worktree, run.Spelling == "items[0].make" ? "a.txt" : "b.txt", "changed\n");
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("fold", async run =>
            {
                var folded = await new ItemSteps(kit).Folding().RunAsync(run, Token);

                if (run.Spelling == "items[0].fold")
                {
                    OrchestrationKit.Write(kit.Worktree(run.WorksIn!), "docs/x.md", "not folded\n");
                }

                return folded;
            })

            // A run goes back only once each agent made since is closed, which folds what it still holds.
            .On("close", run => new ItemSteps(kit).Deleting().RunAsync(run, Token))
            .On(how == "redirect" ? "check" : "verify", _ => Task.FromResult(!failed && (failed = true) ? Red : Green))
            .On(how == "redirect" ? "verify" : "check", _ => Task.FromResult(Green))
            .Before("verify", async run => asked.Add(await new ItemSteps(kit).ChangesAsync(run.Instance, sides: true)));
        var place = new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, definition) { StartTree = TreeDirectories.Of("start", []) };
        using var counting = new SessionSteps(runner, Token);

        FlowCoordinator Over(IFlowRecords records, bool resumes)
            => TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records, place: place, resume: resumes ? ResumeOf(kit.Harness, kit.Layout, definition) : null);

        FlowRunRecords Records() => new(kit.Harness.FileSystem, kit.Harness.OrchestrationStore, kit.Layout, FlowRunContext.Of(OrchestrationKit.Orchestrator, definition));

        FlowSessionEnd end;

        using (var records = Records())
        {
            var first = Over(records, resumes: false);

            // A redirect closes the item's agent before the check fails once and sends the run back; the check and the item's
            // visit run again as new visits once it is back.
            string[] sentBack =
            [
                "plan",
                "items[0].make", "items[0].fold", "items[0].verify", "items[0].close",
                "check", "back",
                "items+2[0].make", "items+2[0].fold", "items+2[0].verify", "items+2[0].close",
                "check+2",
            ];

            end = how == "redirect"
                ? await counting.EndedAsync(first, sentBack)
                : await counting.EndedAsync(first, "plan", "items[0].make", "items[0].fold", "items[0].verify");

            if (how == "retry")
            {
                Assert.Equal(FlowRunStatus.Paused, end.Status);
                Assert.True(first.TryAnswer(Assert.Single(first.OpenQuestions).Id, "retry", out _));
                end = await counting.EndedAsync(first, "items+2[0].make", "items+2[0].fold", "items+2[0].verify", "check");
            }
        }

        if (how == "crash")
        {
            Assert.Equal(FlowRunStatus.Failed, end.Status);
            var settling = false;

            // The group the resume puts in progress again is written, and the process ends there on the disk; in memory the
            // session goes on to the run's end, asking for the failed step and the check as the next session does.
            using (var cut = Records())
            {
                var cutting = new CrashingRecords(cut, _ => false, picksStep: (instance, _) => settling && instance == "items");
                using var none = new SessionSteps(new Runner(), Token);
                var second = TestAdvice.Coordinator(definition, none, new RunnerFacts(), new JumpingClock(), records: cutting, place: place, resume: ResumeOf(kit.Harness, kit.Layout, definition));
                settling = true;
                _ = await none.EndedAsync(second, "items[0].verify", "check");
                Assert.True(cutting.Ended);
            }

            var stood = Step(kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.Layout)!, "items");
            Assert.Equal((nameof(FlowInstanceState.Running), (bool?)null), (stood.State, stood.Retried));
        }

        if (how is "resume" or "crash")
        {
            using var records = Records();
            end = await counting.EndedAsync(Over(records, resumes: true), "items[0].verify", "check");
        }

        Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary}: {string.Join("; ", end.OpenQuestions.Select(question => question.Problem))}");

        var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.Layout)!;

        Assert.Equal(2, asked.Count);
        Assert.All(asked, changes => Assert.Equal(("items[0]", 0), (changes.Spelling, changes.Doubts.Count)));
        Assert.Equal(["a.txt", "docs/x.md"], asked[0].Files.Select(file => file.Path));

        if (how is "resume" or "crash")
        {
            // Taken up where it stood: no visit opened again, the item's own visit run to its end.
            Assert.Equal(("items[0]", nameof(FlowInstanceState.Done)), (Step(flow, "items[0]").CarriesOn, Step(flow, "items[0]").State));
            Assert.DoesNotContain(flow.Steps, step => step.Instance.StartsWith("items+", StringComparison.Ordinal));
            Assert.Equal(["a.txt", "docs/x.md"], asked[1].Files.Select(file => file.Path));
            Assert.Equal(["a.txt", "docs/x.md"], asked[1].Sides.Select(side => side.Path).Order(StringComparer.Ordinal));
            Assert.All(asked[1].Files, file => Assert.True(file.OwnerKnown, file.Path));
            Assert.All(asked[1].Sides, side => Assert.True(side.OwnerKnown, side.Path));
            return;
        }

        Assert.Equal(("items", "items[0]"), (Step(flow, "items+2").InPlaceOf, Step(flow, "items+2[0]").CarriesOn));
        Assert.Equal(["a.txt", "b.txt", "docs/x.md"], asked[1].Files.Select(file => file.Path).Order(StringComparer.Ordinal));
        Assert.Equal(["a.txt", "b.txt", "docs/x.md"], asked[1].Sides.Select(side => side.Path).Order(StringComparer.Ordinal));
        Assert.All(asked[1].Files, file => Assert.True(file.OwnerKnown, file.Path));
        Assert.All(asked[1].Sides, side => Assert.True(side.OwnerKnown, side.Path));
    }

    /// <summary>
    /// What an item of a visit that took another's place carries on is the one earlier item of its whole value, wherever
    /// either stands in its list and whatever is named alike: one whose value changed may be any earlier item that began
    /// and is none of those, and is one item with them, whose owner is not known. Where each earlier item is found again,
    /// any other is its own, though it is named as one of them is.
    /// </summary>
    [Fact]
    public async Task AnItemCarriesOnTheOneOfItsWholeValue_AndOneThatCannotBeTold_IsOneItemWithAllItMayBe()
    {
        JsonObject[][] lists =
        [
            [Item("one", "1"), Item("two", "2"), Item("three", "3"), Item("four", "4")],

            // In another order; three and four are done differently, and a second item is named one.
            [Item("two", "2"), Item("one", "1"), Item("four", "4, done differently"), Item("one", "new")],

            // All of the last are found again, and one more is named two.
            [Item("one", "new"), Item("two", "more"), Item("four", "4, done differently"), Item("one", "1"), Item("two", "2")],
        ];
        var flow = await AgainAsync(lists, "then: plan", """
                steps:
                  - name: work
                    type: orient
            """, works: 13);
        var items = FlowItems.Of(flow);

        Assert.Equal(
            [
                ("items[0]", "items[0]", "items[0]", true),
                ("items[1]", "items[1]", "items[1]", true),
                ("items[2]", "items[2]", "items[2]", false),
                ("items[3]", "items[3]", "items[2]", false),
                ("items+2[0]", "items[1]", "items[1]", true),
                ("items+2[1]", "items[0]", "items[0]", true),
                ("items+2[2]", null, "items[2]", false),
                ("items+2[3]", null, "items[2]", false),
                ("items+3[0]", "items+2[3]", "items[2]", false),
                ("items+3[1]", "items+3[1]", "items+3[1]", true),
                ("items+3[2]", "items+2[2]", "items[2]", false),
                ("items+3[3]", "items+2[1]", "items[0]", true),
                ("items+3[4]", "items+2[0]", "items[1]", true),
            ],
            ItemsOf(flow).Select(item => (item.Instance, item.CarriesOn, items.ItemOf(item.Instance), items.OwnerNamed(item.Instance) is not null)));
        Assert.Equal((null, "items", "items+2"), (Step(flow, "items").InPlaceOf, Step(flow, "items+2").InPlaceOf, Step(flow, "items+3").InPlaceOf));

        // What each is known to be a step of, which is all that counts as its own: its item, or its instance alone.
        Assert.Equal(
            ("items[0]", "items+2[2]", "items[2]", "plan"),
            (items.KnownItemOf("items+3[3].work"), items.KnownItemOf("items+2[2].work"), items.KnownItemOf("items[2].work"), items.KnownItemOf("plan")));
    }

    /// <summary>
    /// Two earlier items of one value cannot be told apart, nor can two opened for one: each that may be either is one
    /// item with both. And an earlier item no step of which began is nobody's work, so what took its place is its own.
    /// </summary>
    [Fact]
    public async Task ItemsOfOneValueAreNotToldApart_AndOneThatNeverBeganIsCarriedOnByNothing()
    {
        var alike = await AgainAsync([[Item("one", "1"), Item("one", "1"), Item("two", "2")], [Item("one", "1"), Item("two", "2"), Item("two", "2")]], "then: plan", """
                steps:
                  - name: work
                    type: orient
            """, works: 6);
        var items = FlowItems.Of(alike);

        Assert.Equal(
            [("items+2[0]", null, "items[0]"), ("items+2[1]", null, "items[0]"), ("items+2[2]", null, "items[0]")],
            ItemsOf(alike).Skip(3).Select(item => (item.Instance, item.CarriesOn, items.ItemOf(item.Instance))));
        Assert.Equal("items[0]", items.ItemOf("items[2]"));
        Assert.All(ItemsOf(alike), item => Assert.Null(items.OwnerNamed(item.Instance)));

        var never = await AgainAsync([[Item("one", "1"), Item("two", "2")], [Item("one", "other"), Item("three", "3")]], "then: plan", """
                steps:
                  - name: work
                    type: orient
                    when: item.value != '1' && item.value != '2'
            """, works: 2);
        items = FlowItems.Of(never);

        Assert.Equal(
            [("items+2[0]", "items+2[0]", "items+2[0]"), ("items+2[1]", "items+2[1]", "items+2[1]")],
            ItemsOf(never).Skip(2).Select(item => (item.Instance, item.CarriesOn, items.OwnerNamed(item.Instance))));
    }

    /// <summary>
    /// A visit that opened no item passes on the place it took: what the next opens carries on the items of the visit
    /// before it, the same where the group around it is what opened nothing.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AVisitThatOpenedNothing_PassesOnThePlaceItTook(bool around)
    {
        JsonObject[]?[] lists = [[Item("one", "1")], null, [Item("one", "1")]];
        var flow = await AgainAsync(
            lists,
            "then: plan",
            """
                steps:
                  - name: work
                    type: orient
            """,
            works: 2,
            around);
        var (group, inner) = around ? ("phase", ".items") : ("items", string.Empty);

        Assert.Equal((group, $"{group}+2"), (Step(flow, $"{group}+2").InPlaceOf, Step(flow, $"{group}+3").InPlaceOf));
        Assert.Equal([$"{group}{inner}[0]", $"{group}+3{inner}[0]"], ItemsOf(flow).Select(item => item.Instance));
        Assert.Equal($"{group}{inner}[0]", Step(flow, $"{group}+3{inner}[0]").CarriesOn);
        Assert.Equal($"{group}{inner}[0]", FlowItems.Of(flow).OwnerNamed($"{group}+3{inner}[0]"));
    }

    /// <summary>
    /// Where the group around one that expands items is opened again, the items inside carry on those of the group there
    /// before - a block's, and, of an item's own forEach, those of the item it carries on and of no other: where which
    /// item that is cannot be told, they may be those of any it may be, and are told by nothing. A round of a repeat that
    /// begins again may be any round before it.
    /// </summary>
    [Fact]
    public async Task ItemsInsideAGroupOpenedAgain_CarryOnThoseThatWereThereBefore()
    {
        var block = await AgainAsync([[Item("one", "1"), Item("two", "2")], [Item("two", "2"), Item("one", "1")]], "then: plan", """
                steps:
                  - name: work
                    type: orient
            """, around: true, works: 4);

        Assert.Equal(
            [("phase+2.items[0]", "phase.items[1]"), ("phase+2.items[1]", "phase.items[0]")],
            ItemsOf(block).Skip(2).Select(item => (item.Instance, item.CarriesOn)));
        Assert.Equal((null, "phase"), (Step(block, "phase+2.items").InPlaceOf, Step(block, "phase+2").InPlaceOf));

        JsonObject[] parts = [Item("left", "l"), Item("right", "r")];
        var nested = await AgainAsync(
            [
                [With("one", "1", parts), With("two", "2", parts), With("three", "3", parts)],
                [With("two", "2", parts), With("one", "1", parts), With("three", "3, done differently", parts)],
            ],
            "then: plan",
            """
                steps:
                  - name: parts
                    forEach: item.parts
                    steps:
                      - name: work
                        type: orient
            """,
            works: 12);
        var items = FlowItems.Of(nested);

        Assert.Equal(
            [
                ("items+2[0].parts[0]", "items[1].parts[0]", "items[1].parts[0]"),
                ("items+2[0].parts[1]", "items[1].parts[1]", "items[1].parts[1]"),
                ("items+2[1].parts[0]", "items[0].parts[0]", "items[0].parts[0]"),
                ("items+2[1].parts[1]", "items[0].parts[1]", "items[0].parts[1]"),
                ("items+2[2].parts[0]", null, null),
                ("items+2[2].parts[1]", null, null),
            ],
            ItemsOf(nested).Where(item => item.Instance.StartsWith("items+2", StringComparison.Ordinal) && item.Instance.Contains(".parts[", StringComparison.Ordinal))
                .OrderBy(item => item.Instance, StringComparer.Ordinal)
                .Select(item => (item.Instance, item.CarriesOn, items.OwnerNamed(item.Instance))));
        Assert.Equal(("items[2].parts[0]", "items[2].parts[1]"), (items.ItemOf("items+2[2].parts[0]"), items.ItemOf("items+2[2].parts[1]")));
        Assert.Null(items.OwnerNamed("items[2].parts[0]"));

        var rounds = await AgainAsync(
            [[Item("one", "1"), Item("two", "2")], [Item("one", "1"), Item("three", "3")]],
            "then: plan",
            """
                steps:
                  - name: work
                    type: orient
            """,
            around: true,
            repeat: 2,
            works: 8);
        items = FlowItems.Of(rounds);

        // Each round made two items, and the rounds of the first visit hold the same two values each.
        Assert.Equal(["phase#1.items[0]", "phase#1.items[1]", "phase#2.items[0]", "phase#2.items[1]"], ItemsOf(rounds).Take(4).Select(item => item.Instance));
        Assert.All(ItemsOf(rounds).Skip(4), item => Assert.Equal((null, "phase#1.items[0]", null), (item.CarriesOn, items.ItemOf(item.Instance), items.OwnerNamed(item.Instance))));

        // Which one each carries on cannot be told, and its record names each it may carry on; every item's record says
        // whose work item it carries on, or each it may, wherever the run opened it.
        Assert.All(ItemsOf(rounds).Skip(4), item => Assert.NotNull(item.MayCarryOn));
        Assert.All(ItemsOf(block).Concat(ItemsOf(nested)).Concat(ItemsOf(rounds)), item => Assert.True(item.CarriesOn is null != item.MayCarryOn is null, item.Instance));
    }

    /// <summary>
    /// A handler's and a recovery's group raised anew is new work: its items are their own, though of the same value. One
    /// raised again for the ending it was raised for - a retry of it - carries on the items of the visit that failed, also
    /// where a session ends between the failure and the retry, and the next, which takes the run up from its records, is
    /// answered it. (A resume opens no visit for a failure that stopped the run: the visit goes on where it stood.)
    /// </summary>
    /// <param name="raised">Whether an ending's handler raises it, or the recovery is taken.</param>
    /// <param name="resumed">Whether the session that met the failure ends, and the retry is answered in one that resumes the run.</param>
    [Theory]
    [InlineData("handler", false)]
    [InlineData("recovery", false)]
    [InlineData("handler", true)]
    [InlineData("recovery", true)]
    public async Task ItemsOfARaiseMadeAgain_CarryOnThoseOfTheOneThatFailed_AndThoseOfANewOneDoNot(string raised, bool resumed)
    {
        using var temp = new TempDirectory();
        var group = raised == "handler" ? "fix" : "recover";
        var definition = Parse(raised == "handler"
            ? $$"""
                name: flow
                steps:
                  - name: plan
                    type: orient
                  - name: build
                    type: build
                    dependsOn: [plan]
                  - name: fix
                    on: {step: build, outcome: failure}
                    then: build
                    maxVisits: 9
                    onFailure: pause
                    steps:
                      - name: remedies
                        forEach: plan.items
                        steps:
                          - name: work
                            type: orient
                      - name: fixed
                        type: build
                        dependsOn: [remedies]
                """
            : $$"""
                name: flow
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  maxVisits: 9
                  steps:
                    - name: remedies
                      forEach: plan.items
                      steps:
                        - name: work
                          type: orient
                    - name: fixed
                      type: build
                      dependsOn: [remedies]
                steps:
                  - name: plan
                    type: orient
                  - name: build
                    type: build
                    dependsOn: [plan]
                    onFailure: recover
                """);
        var builds = 0;
        var fixes = 0;
        var runner = new Runner()
            .On("plan", _ => Task.FromResult(Planned(Item("one", "1"))))
            .On("build", _ => Task.FromResult(++builds < 3 ? Red : Green))
            .On("fixed", _ => Task.FromResult(++fixes == 1 ? Red : Green));
        var (harness, layout) = RunIn(temp.Path);
        using var counting = new SessionSteps(runner, Token);

        // The retry's visit with the build it mends, then the visit a new failure raises with the build that passes: each build
        // a new visit, as each raise is.
        string[] again = [$"{group}+2.remedies[0].work", $"{group}+2.fixed", "build+2", $"{group}+3.remedies[0].work", $"{group}+3.fixed", "build+3"];
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        FlowSessionEnd end;

        using (var records = Records())
        {
            var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records);
            end = await counting.EndedAsync(coordinator, "plan", "build", $"{group}.remedies[0].work", $"{group}.fixed");

            Assert.Equal(FlowRunStatus.Paused, end.Status);

            if (!resumed)
            {
                Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", out _));
                end = await counting.EndedAsync(coordinator, again);
            }
        }

        if (resumed)
        {
            // The retry is answered in a session that takes the run up from the records alone.
            using var records = Records();
            var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition));
            Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", out var refused), refused);
            end = await counting.EndedAsync(coordinator, again);
        }

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var items = harness.OrchestrationStore.ReadSpeltItems(layout);

        Assert.Equal((null, group, $"{group}+3"), (Step(flow, group).InPlaceOf, Step(flow, $"{group}+2").InPlaceOf, Step(flow, $"{group}+3").InPlaceOf));
        Assert.Equal(
            [
                ($"{group}.remedies[0]", $"{group}.remedies[0]", $"{group}.remedies[0]"),
                ($"{group}+2.remedies[0]", $"{group}.remedies[0]", $"{group}.remedies[0]"),
                ($"{group}+3.remedies[0]", $"{group}+3.remedies[0]", $"{group}+3.remedies[0]"),
            ],
            ItemsOf(flow).Select(item => (item.Instance, item.CarriesOn, items.OwnerNamed(item.Instance))));
    }

    /// <summary>
    /// A handler's and a recovery's group that an earlier release raised says whose place it took no more than its attempt
    /// did: one raised by the same ending as one before is one item with it, whose owner is not known - where no attempt
    /// is named, only one that failed was raised again - and one raised by any other ending is new work.
    /// </summary>
    [Fact]
    public void AnEarlierReleasesRaise_IsOfTheSameItems_OnlyWhereTheSameEndingMayHaveRaisedBoth()
    {
        static FlowStepRecord Raised(string visit, string by, int? attempt, string state = "Done")
            => new(visit, "fix", true, state, 1, OrchestrationKit.Spelt.VisitOf(visit), [], [], RaisedBy: by, RaisedByAttempt: attempt);

        static FlowStepRecord[] Opened(FlowStepRecord visit) => [visit, Loop($"{visit.Instance}.remedies"), Of($"{visit.Instance}.remedies[0]", Item("one", "1")), Worked($"{visit.Instance}.remedies[0]")];

        var items = FlowItems.Of(Flow(
        [
            .. Opened(Raised("fix", "build", 1)),
            .. Opened(Raised("fix+2", "test", 1)),
            .. Opened(Raised("fix+3", "build", 1)),
            .. Opened(Raised("fix+4", "build", 2, "Failed")),
            .. Opened(Raised("fix+5", "build", null)),
            .. Opened(Raised("fix+6", "build", null)),
        ]));

        Assert.Equal(
            [("fix", null), ("fix+2", "fix+2"), ("fix", null), ("fix+4", null), ("fix+4", null), ("fix+6", "fix+6")],
            new[] { "fix", "fix+2", "fix+3", "fix+4", "fix+5", "fix+6" }.Select(visit =>
                (items.ItemOf($"{visit}.remedies[0]")!.Split('.')[0], items.OwnerNamed($"{visit}.remedies[0]")?.Split('.')[0])));
    }

    /// <summary>
    /// An earlier release said which visit it left or retried, and never whose place the next took, nor which item of it
    /// each of its own carries on: each is told as the engine tells it, and nobody is known to have made its changes. A
    /// round such a release added for plan updates alone took no place, so the items it was owed are told as their pieces
    /// tell them, and never as those of the round before.
    /// </summary>
    [Fact]
    public void AnEarlierReleasesGroupOpenedAgain_IsOfTheSameItems_WhoseOwnerIsNotKnown()
    {
        static FlowStepRecord[] Worked(string item, JsonObject value, string? pieceOf = null) => [Of(item, value) with { PieceOf = pieceOf }, FlowItemsTests.Worked(item)];

        foreach (var left in new[] { Retried("items"), Loop("items") with { LeftBy = "back" } })
        {
            var items = FlowItems.Of(Flow(
            [
                left,
                .. Worked("items[0]", Item("one", "1")),
                .. Worked("items[1]", Item("two", "2")),
                Loop("items+2"),
                .. Worked("items+2[0]", Item("two", "2")),
                .. Worked("items+2[1]", Item("one", "changed"), "u1"),
                .. Worked("items+2[2]", Item("named otherwise", "changed"), "u1"),
            ]));

            Assert.Equal(("items[1]", "items[0]", "items[0]"), (items.ItemOf("items+2[0]"), items.ItemOf("items+2[1]"), items.ItemOf("items+2[2]")));
            Assert.Equal((null, null, null, null), (items.OwnerNamed("items[0]"), items.OwnerNamed("items[1]"), items.OwnerNamed("items+2[0]"), items.OwnerNamed("items+2[1]")));
        }

        // So is one in a block opened again, whose first visit there took the place of the first before it.
        var inside = FlowItems.Of(Flow(
        [
            Retried("phase"),
            Loop("phase.items"),
            .. Worked("phase.items[0]", Item("one", "1")),
            Loop("phase+2"),
            Loop("phase+2.items"),
            .. Worked("phase+2.items[0]", Item("named otherwise", "changed"), "u1"),
        ]));

        Assert.Equal(("phase.items[0]", null), (inside.ItemOf("phase+2.items[0]"), inside.OwnerNamed("phase.items[0]")));

        // An item began where only a step of an item inside it did; one that never did is nobody's work to carry on.
        var began = FlowItems.Of(Flow(
        [
            Retried("items"),
            Of("items[0]", Item("one", "1")),
            Loop("items[0].parts"),
            .. Worked("items[0].parts[0]", Item("left", "l")),
            Of("items[1]", Item("two", "2")),
            Loop("items+2"),
            .. Worked("items+2[0]", Item("three", "3")),
        ]));

        Assert.Equal(("items[0]", null, "items[1]"), (began.ItemOf("items+2[0]"), began.OwnerNamed("items[0]"), began.OwnerNamed("items[1]")));

        var never = FlowItems.Of(Flow([Retried("items"), Of("items[0]", Item("one", "1")), Loop("items+2"), .. Worked("items+2[0]", Item("three", "3"))]));

        Assert.Equal(("items+2[0]", "items[0]"), (never.OwnerNamed("items+2[0]"), never.OwnerNamed("items[0]")));

        // One added for two pieces: the first is named as an item before is, and the second as none. An item its own list
        // opened there may have been there before all the same.
        var added = FlowItems.Of(Flow(
        [
            Loop("items"),
            .. Worked("items[0]", Item("one", "1")),
            .. Worked("items[1]", Item("two", "2")),
            Loop("items+2"),
            .. Worked("items+2[0]", Item("one", "changed"), "u1"),
            .. Worked("items+2[1]", Item("three", "3"), "u1"),
        ]));

        Assert.Equal(("items[0]", "items+2[1]"), (added.ItemOf("items+2[0]"), added.OwnerNamed("items+2[1]")));
        Assert.Equal((null, "items[1]"), (added.OwnerNamed("items[0]"), added.OwnerNamed("items[1]")));

        // What one of them opened inside it may carry on what is in the item its piece may be of.
        var parts = FlowItems.Of(Flow(
        [
            Loop("items"),
            Of("items[0]", Item("one", "1")),
            Loop("items[0].parts"),
            .. Worked("items[0].parts[0]", Item("left", "l")),
            Loop("items+2"),
            Of("items+2[0]", Item("one", "changed")) with { PieceOf = "u1" },
            Loop("items+2[0].parts"),
            .. Worked("items+2[0].parts[0]", Item("left", "l")),
        ]));

        Assert.Equal(("items[0].parts[0]", null), (parts.ItemOf("items+2[0].parts[0]"), parts.OwnerNamed("items[0].parts[0]")));

        var unsaid = FlowItems.Of(Flow([Loop("items"), .. Worked("items[0]", Item("one", "1")), Loop("items+2"), .. Worked("items+2[0]", Item("one", "1"))]));

        Assert.Equal(("items[0]", null), (unsaid.ItemOf("items+2[0]"), unsaid.OwnerNamed("items[0]")));

        // The engine said that one took no place: what it opened is its own, though nothing else is different.
        var said = FlowItems.Of(Flow([Loop("items"), .. Worked("items[0]", Item("one", "1")), Loop("items+2") with { InPlaceOf = "items+2" }, .. Worked("items+2[0]", Item("one", "1"))]));

        Assert.Equal(("items+2[0]", "items[0]"), (said.OwnerNamed("items+2[0]"), said.OwnerNamed("items[0]")));
    }

    /// <summary>
    /// An item of a visit that may have taken the place of any of several is told among the items of them all, and leaves
    /// none of those to itself: each round of a repeat that begins again may be any before it, so one whose value none
    /// holds may be any item of any of them, whichever another of its own round is.
    /// </summary>
    [Fact]
    public void AnItemOfARoundThatBeginsAgain_MayBeAnyItemOfAnyRoundBeforeIt()
    {
        FlowStepRecord[] Round(string visit, int round, params JsonObject[] items) =>
        [
            new($"{visit}#{round}", "phase", true, "Done", 1, OrchestrationKit.Spelt.VisitOf(visit), [], [], Iteration: round),
            Loop($"{visit}#{round}.items"),
            .. items.SelectMany((item, at) => new[] { Of($"{visit}#{round}.items[{at}]", item), Worked($"{visit}#{round}.items[{at}]") }),
        ];

        var items = FlowItems.Of(Flow(
        [
            Loop("phase"),
            .. Round("phase", 1, Item("one", "1")),
            .. Round("phase", 2, Item("two", "2")),
            Loop("phase+2") with { InPlaceOf = "phase" },
            .. Round("phase+2", 1, Item("one", "1"), Item("three", "3")),
        ]));

        Assert.Equal(
            ("phase#1.items[0]", "phase#1.items[0]", "phase#1.items[0]", "phase#1.items[0]"),
            (items.ItemOf("phase#1.items[0]"), items.ItemOf("phase#2.items[0]"), items.ItemOf("phase+2#1.items[0]"), items.ItemOf("phase+2#1.items[1]")));
        Assert.Null(items.OwnerNamed("phase#1.items[0]"));
    }

    /// <summary>
    /// Inside a group opened again, only the visits that stood when it was are taken the place of, so an item one of them
    /// left behind is no item of theirs; and what an ending raises there is new work, whatever it is raised in.
    /// </summary>
    [Fact]
    public void InsideAGroupOpenedAgain_OnlyTheVisitsThatStoodAreTakenThePlaceOf_AndARaiseIsNew()
    {
        var items = FlowItems.Of(Flow(
        [
            Loop("phase"),
            Loop("phase.items"),
            Of("phase.items[0]", Item("one", "1")),
            Worked("phase.items[0]"),
            Of("phase.items[1]", Item("two", "2")),
            Worked("phase.items[1]"),
            Loop("phase.items+2") with { InPlaceOf = "phase.items" },
            Of("phase.items+2[0]", Item("one", "1")) with { CarriesOn = "phase.items[0]" },
            Worked("phase.items+2[0]"),
            Loop("phase.fix") with { RaisedBy = "phase.build", RaisedByAttempt = 1 },
            Loop("phase.fix.remedies"),
            Of("phase.fix.remedies[0]", Item("remedy", "r")),
            Worked("phase.fix.remedies[0]"),
            Loop("phase+2") with { InPlaceOf = "phase" },
            Loop("phase+2.items"),
            Of("phase+2.items[0]", Item("two", "2")) with { CarriesOn = "phase+2.items[0]" },
            Worked("phase+2.items[0]"),
            Of("phase+2.items[1]", Item("one", "1")),
            Worked("phase+2.items[1]"),
            Loop("phase+2.fix") with { RaisedBy = "phase+2.build", RaisedByAttempt = 1 },
            Loop("phase+2.fix.remedies"),
            Of("phase+2.fix.remedies[0]", Item("remedy", "r")),
            Worked("phase+2.fix.remedies[0]"),
        ]));

        Assert.Equal(("phase.items[1]", "phase+2.items[0]"), (items.OwnerNamed("phase.items[1]"), items.OwnerNamed("phase+2.items[0]")));
        Assert.Equal(("phase.items[0]", null), (items.ItemOf("phase+2.items[1]"), items.OwnerNamed("phase.items[0]")));
        Assert.Equal(("phase.fix.remedies[0]", "phase+2.fix.remedies[0]"), (items.OwnerNamed("phase.fix.remedies[0]"), items.OwnerNamed("phase+2.fix.remedies[0]")));

        // Told to the engine alike: the items of the visit that stood, and none of the one it took the place of.
        var places = new FlowPlaces(new FlowInstanceTree(keyed: false), Found(
            new("phase"), new("phase.items"), new("phase.items[0]"), new("phase.items+2") { InPlaceOf = "phase.items" }, new("phase.items+2[0]"),
            new("phase+2") { InPlaceOf = "phase" }, new("phase+2.items")));

        Assert.Equal((true, "phase.items+2[0]"), (places.ItemsBefore("phase+2.items").Told, Assert.Single(places.ItemsBefore("phase+2.items").Ids)));

        // Told alike in a run this build began, whose instances are keys: a member of the group before is asked of the run's
        // instances, never made of their ids' text.
        var ids = new FlowInstanceTree(keyed: true);
        var keyed = new FlowPlaces(ids, Found(
            new(ids.Named("phase")), new(ids.Named("phase.items")), new(ids.Named("phase.items[0]")),
            new(ids.Named("phase.items+2")) { InPlaceOf = ids.Named("phase.items") }, new(ids.Named("phase.items+2[0]")),
            new(ids.Named("phase+2")) { InPlaceOf = ids.Named("phase") }, new(ids.Named("phase+2.items"))));
        var before = keyed.ItemsBefore(ids.Named("phase+2.items"));

        Assert.Equal((true, "phase.items+2[0]"), (before.Told, ids.Spelt(Assert.Single(before.Ids))));

        // A visit the engine says took no place stands as any other does: its own place is no place taken, so what opens after
        // it is told to take the place of it and of the one that stood before it alike.
        var ownPlace = new FlowPlaces(new FlowInstanceTree(keyed: false), Found(
            new("phase"), new("phase.items"), new("phase.items[0]"), new("phase.items+2") { InPlaceOf = "phase.items" }, new("phase.items+3") { InPlaceOf = "phase.items+3" },
            new("phase+2") { InPlaceOf = "phase" }));

        Assert.Equal(["phase.items+2", "phase.items+3"], ownPlace.VisitsBefore("phase+2.items").Ids);
    }

    /// <summary>
    /// Where the items of one visit carry on those of the visit whose place it took, and an item of a visit after that may
    /// be any of them, every instance is the item that first carried it: the second visit's instances are joined under the
    /// first's, which are joined anew under the one made before them all, and a chain two joins long is followed to its end.
    /// </summary>
    [Fact]
    public void AnItemCarriedOnThroughTwoVisits_IsOfTheItemThatFirstCarriedIt()
    {
        var items = FlowItems.Of(Flow(
        [
            Loop("phase"),
            Loop("phase.items"),
            Of("phase.items[0]", Item("one", "1")),
            Worked("phase.items[0]"),
            Of("phase.items[1]", Item("two", "2")),
            Worked("phase.items[1]"),
            Loop("phase.items+2") with { InPlaceOf = "phase.items" },
            Of("phase.items+2[0]", Item("two", "2")) with { CarriesOn = "phase.items[1]" },
            Worked("phase.items+2[0]"),
            Of("phase.items+2[1]", Item("one", "1")) with { CarriesOn = "phase.items[0]" },
            Worked("phase.items+2[1]"),
            Loop("phase+2") with { InPlaceOf = "phase" },
            Loop("phase+2.items"),
            Of("phase+2.items[0]", Item("three", "3")),
            Worked("phase+2.items[0]"),
        ]));
        string[] carried = ["phase.items+2[0]", "phase.items+2[1]", "phase+2.items[0]"];

        Assert.Equal(["phase.items[0]", "phase.items[0]", "phase.items[0]"], carried.Select(instance => items.ItemOf(instance)));
        Assert.All(carried, instance => Assert.Null(items.OwnerNamed(instance)));
    }

    /// <summary>
    /// Whose items a visit's carry on is told only where each place on the way to them is: not past a visit that opened
    /// none and whose own place an earlier release never said, nor inside an item such a release gave a piece of a plan
    /// update, which may be another's too.
    /// </summary>
    [Fact]
    public void WhoseItemsAVisitsCarryOn_IsToldOnlyWhereEachPlaceOnTheWayIs()
    {
        static FlowEarlier Before(string visit, params FlowItemStep[] groups) => new FlowPlaces(new FlowInstanceTree(keyed: false), Found(groups)).ItemsBefore(visit);

        var told = Before("items+3", new("items"), new("items[0]"), new("items+2") { InPlaceOf = "items" }, new("items+3") { InPlaceOf = "items+2" });
        var untold = Before("items+3", new("items"), new("items[0]"), new("items+2"), new("items+3") { InPlaceOf = "items+2" });

        Assert.Equal((true, "items[0]"), (told.Told, Assert.Single(told.Ids)));
        Assert.Equal((false, "items[0]"), (untold.Told, Assert.Single(untold.Ids)));
        Assert.Same(FlowEarlier.None, Before("items+2", new("items"), new("items[0]"), new("items+2") { InPlaceOf = "items+2" }));
        Assert.Same(FlowEarlier.None, Before("items[0].parts", new("items"), new("items[0]"), new("items[0].parts")));
        Assert.False(Before("items[0].parts", new("items"), new("items[0]") { PieceOf = "u1" }, new("items[0].parts")).Told);
    }

    /// <summary>
    /// What an item carries on is told by its value among the earlier items no other is known to carry on, as the newest
    /// instance of the one that is: an item carried on under another value is one item of both, so two opened with one
    /// each are not told apart. Where others may have taken the same place, what one carries on is left to any other too.
    /// </summary>
    [Fact]
    public void WhatAnItemCarriesOn_IsTheNewestInstanceOfTheOneEarlierItemOfItsValue()
    {
        static FlowItemStep Opened(string instance, string value) => new(instance) { Value = () => Item("one", value), Began = true };

        var earlier = new FlowEarlierItems([Opened("a[0]", "1"), Opened("a[1]", "2"), Opened("a[2]", "1, done again") with { CarriesOn = "a[0]" }]);

        string Carried(string[] values, string[]? carried = null, bool alone = true)
            => string.Join("; ", earlier.CarriedBy([.. values.Select((value, at) => Opened($"b[{at}]", value))], carried ?? [], alone)
                .OrderBy(item => item.Key, StringComparer.Ordinal)
                .Select(item => item.Value.One ?? $"any of {string.Join(", ", item.Value.Any)}"));

        Assert.Equal("a[2]", Carried(["1"]));
        Assert.Equal("a[2]; a[1]", Carried(["1, done again", "2"]));
        Assert.Equal("any of a[2], a[1]; any of a[2], a[1]", Carried(["1", "1, done again"]));
        Assert.Equal("a[1]; any of a[2]", Carried(["2", "another"]));
        Assert.Equal("a[1]; any of a[2], a[1]", Carried(["2", "another"], alone: false));
        Assert.Equal("any of a[2]", Carried(["2"], ["a[1]"]));
        Assert.Equal("a[1]", Carried(["2"], ["a[1]"], alone: false));
    }

    /// <summary>
    /// An item that cannot be told, given a piece of a plan update after, is still told by nothing: its name, which an
    /// earlier release alone leaves it to, says nothing of it.
    /// </summary>
    [Fact]
    public void AnItemThatCannotBeTold_GivenAPieceAfter_IsNeverToldByItsName()
    {
        var items = FlowItems.Of(Flow(
        [
            Loop("rounds") with { Step = "rounds" },
            new("rounds#1", "rounds", true, "Done", 1, 1, [], [], Iteration: 1),
            Loop("rounds#1.items"),
            Of("rounds#1.items[0]", Item("one", "older")),
            Worked("rounds#1.items[0]"),
            new("rounds#2", "rounds", true, "Done", 1, 1, [], [], Iteration: 2),
            Loop("rounds#2.items"),
            Of("rounds#2.items[0]", Item("two", "2")),
            Worked("rounds#2.items[0]"),
            Loop("rounds#2.items+2") with { InPlaceOf = "rounds#2.items" },
            Of("rounds#2.items+2[0]", Item("one", "new")) with { PieceOf = "u1" },
            Worked("rounds#2.items+2[0]"),
        ]));

        Assert.Equal(("rounds#1.items[0]", "rounds#2.items[0]", null), (items.OwnerNamed("rounds#1.items[0]"), items.ItemOf("rounds#2.items+2[0]"), items.OwnerNamed("rounds#2.items[0]")));
    }

    /// <summary>
    /// An earlier release's item given a piece of a plan update is told by the instance its record says it visits again
    /// before it is told by its name: where that instance is not the newest before it named alike, it is the one it visits
    /// again that it is one item with - a name alone tells it only where the record says nothing.
    /// </summary>
    [Fact]
    public void AnEarlierReleasesItemGivenAPiece_IsToldByTheInstanceItVisitsAgain_BeforeItsName()
    {
        var items = FlowItems.Of(Flow(
        [
            Loop("items"),
            Of("items[0]", Item("one", "1")),
            Worked("items[0]"),
            Of("items[1]", Item("one", "done again")),
            Worked("items[1]"),
            Loop("items+2"),
            Of("items+2[0]", Item("one", "1")) with { PieceOf = "u1", AgainOf = "items[0]" },
            Worked("items+2[0]"),
        ]));

        Assert.Equal("items[0]", items.ItemOf("items+2[0]"));
        Assert.Null(items.OwnerNamed("items+2[0]"));
    }

    /// <summary>
    /// What an item is known to have done counts as its own whichever instance carried it: the sweep of its own arms takes
    /// its newest commit, though an earlier instance's step folded it, and one of an item that may be it is taken too. A
    /// commit counts as its own touch of a home only where it is known to be.
    /// </summary>
    [Fact]
    public void AnItemsCommits_AreThoseOfEveryInstanceThatCarriesIt()
    {
        static FlowFoldEntry Fold(string id, string instance) => new(id, instance, 1, "fold", "a1", FlowFoldEntry.Applied, DateTimeOffset.UnixEpoch, [], [], DateTimeOffset.UnixEpoch);

        static FlowCommitEntry Commit(string id, string state, string? sha, params string[] folds)
            => new(id, "checkpoint", 1, state, null, [new FlowCommitPath("a.txt", null)], folds, DateTimeOffset.UnixEpoch, state == FlowCommitEntry.Staged ? null : DateTimeOffset.UnixEpoch, sha);

        var ledger = new FlowFoldLedgerFile(1, "r1", [Fold("f1", "items[0].fold"), Fold("f2", "items[1].fold"), Fold("f3", "items+2[0].fold")])
        {
            Commits =
            [
                Commit("c1", FlowCommitEntry.Committed, "aaa", "f1"),
                Commit("c2", FlowCommitEntry.Committed, "bbb", "f2"),
                Commit("c3", FlowCommitEntry.Staged, null, "f3"),
            ],
        };

        // The second visit's item carries on the first's; the third's record says only that it may, so whose it is is not known.
        var items = FlowItems.Of(Flow(
        [
            Loop("items"),
            Of("items[0]", Item("one", "1")),
            Of("items[1]", Item("two", "2")),
            Loop("items+2"),
            Of("items+2[0]", Item("one", "1")) with { CarriesOn = "items[0]" },
            Loop("items+3"),
            Of("items+3[0]", Item("two", "2")) with { MayCarryOn = ["items[1]"] },
        ]));
        var settled = ledger with { Commits = [.. ledger.Commits, Commit("c4", FlowCommitEntry.Committed, "ccc", "f3")] };

        Assert.Equal(["aaa"], FoldLedger.CommitsOf(ledger, items, "items+2[0].proof", known: true));
        Assert.Equal(["aaa", "ccc"], FoldLedger.CommitsOf(settled, items, "items[0]", known: true));
        Assert.Equal(["bbb"], FoldLedger.CommitsOf(ledger, items, "items+3[0].proof", known: false));
        Assert.Empty(FoldLedger.CommitsOf(ledger, items, "items+3[0].proof", known: true));
        Assert.Equal(["bbb"], FoldLedger.CommitsOf(ledger, items, "items[1].fold", known: true));
        Assert.Empty(FoldLedger.CommitsOf(ledger, items, "gate", known: false));
        Assert.Empty(FoldLedger.CommitsOf(null, items, "items[0]", known: false));
    }

    /// <summary>
    /// The run's own words name each item by the item, whichever of its instances did the work: a class-closure check the
    /// later visit of a group opened again runs stands for the item the first visit carried on, and the counts say that
    /// item once, by its newest check - never the first visit's item beside the later instance's as an item of its own.
    /// </summary>
    [Fact]
    public async Task TheRunsCounts_NameAnItemsNewestCheck_ByTheItem_ThoughALaterVisitJudgedIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                dependsOn: [plan]
                forEach: plan.items
                onFailure: stop
                steps:
                  - name: make
                    type: create-agent
                    agent: builder
                  - name: closing
                    type: class-closure
                    in: make
                    dependsOn: [make]
                    classes: 'item.classes'
                    record: 'item.record'
                  - name: close
                    type: delete-agent
                    of: make
                    dependsOn: [closing]
              - name: check
                type: build
                dependsOn: [items]
              - name: back
                type: orient
                on: {step: check, outcome: failure}
                then: items
              - name: tell
                type: pause
                dependsOn: [check]
                question: 'counts: {run.counts}'
                options: [ok]
            """);
        JsonObject Checked(string @class) => new()
        {
            ["passed"] = true,
            ["problems"] = new JsonArray(),
            ["hotspots"] = new JsonArray(),
            ["touches"] = new JsonArray(),
            ["record"] = new JsonArray(new JsonObject { ["class"] = @class, ["claim"] = "it holds" }),
        };

        var checks = 0;
        var runner = new Runner()
            .On("plan", _ => Task.FromResult(Planned(new JsonObject { ["name"] = "one", ["classes"] = new JsonArray(), ["record"] = new JsonArray() })))
            .On("closing", run => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Checked(run.Spelling == "items[0].closing" ? "c-first" : "c-again"))))
            .On("check", _ => Task.FromResult(++checks == 1 ? Red : Green));
        var (harness, layout) = RunIn(temp.Path);
        using var counting = new SessionSteps(runner, Token);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records);

            // The check is asked once before the run is sent back, and once after it is, as a new visit.
            string[] sentBack =
            [
                "plan",
                "items[0].make", "items[0].closing", "items[0].close",
                "check", "back",
                "items+2[0].make", "items+2[0].closing", "items+2[0].close", "check+2",
            ];
            var end = await counting.EndedAsync(coordinator, sentBack);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(
                "counts: 'items[0]': 0 review round(s), 0 home audit(s), classes 'c-again' (0 site(s) consolidated, 0 deleted, 0 cell(s) pinned, "
                + "0 neighbour(s) measured, 0 unmeasured, never sent back)",
                coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;

        Assert.Equal(("items", "items[0]"), (Step(flow, "items+2").InPlaceOf, Step(flow, "items+2[0]").CarriesOn));
    }

    /// <summary>
    /// A class-closure check whose output's record counts its cells pinned below none - an earlier release stored its
    /// agent's answer as given, which no door held to a least of 0 - never refuses the run's words where they read its
    /// counts: the class is said with its cells pinned uncounted, and a note follows the items, naming the check by its
    /// instance, the count and where it stands, and the value being read, by the name the template reads it by, as what
    /// leaves it out - never the run's report, which nothing here makes, and never a count of -1 cells pinned said in the
    /// question. Red where the stored count refuses the run's words, or the note names no value, or another's.
    /// </summary>
    [Fact]
    public async Task ACheckCountingItsCellsPinnedBelowNone_IsSaidUncountedByTheRunsCounts_NamingTheValueBeingRead()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                dependsOn: [plan]
                forEach: plan.items
                steps:
                  - name: make
                    type: create-agent
                    agent: builder
                  - name: closing
                    type: class-closure
                    in: make
                    dependsOn: [make]
                    classes: 'item.classes'
                    record: 'item.record'
                  - name: close
                    type: delete-agent
                    of: make
                    dependsOn: [closing]
              - name: tell
                type: pause
                dependsOn: [items]
                question: 'counts: {run.counts}'
                options: [ok]
            """);
        var checkedOutput = new JsonObject
        {
            ["passed"] = true,
            ["problems"] = new JsonArray(),
            ["hotspots"] = new JsonArray(),
            ["touches"] = new JsonArray(),
            ["record"] = new JsonArray(new JsonObject
            {
                ["class"] = "c-rate",
                ["claim"] = "it holds",
                ["universe"] = new JsonObject { ["axes"] = new JsonArray(), ["cellsPinned"] = -1, ["cellsArmed"] = 0 },
            }),
        };

        var runner = new Runner()
            .On("plan", _ => Task.FromResult(Planned(new JsonObject { ["name"] = "one", ["classes"] = new JsonArray(), ["record"] = new JsonArray() })))
            .On("closing", _ => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: checkedOutput.DeepClone())));
        var (harness, layout) = RunIn(temp.Path);
        using var counting = new SessionSteps(runner, Token);
        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await counting.EndedAsync(coordinator, ["plan", "items[0].make", "items[0].closing", "items[0].close"]);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            "counts: 'items[0]': 0 review round(s), 0 home audit(s), classes 'c-rate' (0 site(s) consolidated, 0 deleted, cells pinned uncounted, "
                + "0 neighbour(s) measured, 0 unmeasured, never sent back); "
                + "The output of 'items[0].closing' counts -1 at '$.record[0].universe.cellsPinned', no whole number of none or more, and a record is never guessed at: "
                + "'{run.counts}' leaves it out of its counts, saying it uncounted",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
    }

    /// <summary>
    /// An item of a visit opened after a resume, whose value no earlier item of the visit whose place it took holds, may
    /// be any earlier item that began work, as it is where the whole run is one session: the earlier items are read back
    /// from their records as having begun. Otherwise none may have, and the item is told its own with its changes known
    /// to be nobody else's.
    /// </summary>
    [Fact]
    public async Task AnItemOfANewValue_InAVisitOpenedAfterAResume_MayBeAnyEarlierItemThatBegan()
    {
        JsonObject[][] lists =
        [
            [Item("one", "1"), Item("two", "2"), Item("three", "3"), Item("four", "4")],
            [Item("two", "2"), Item("one", "1"), Item("four", "4, done differently"), Item("one", "new")],
        ];

        // The process ends right after the plan answered the second list: the visit it opens is drawn by the next session.
        var flow = await AgainAcrossACrashAsync(lists, (instance, to) => instance == "plan+2" && to == nameof(FlowInstanceState.Done), works: 8, resumed: 5);
        var items = FlowItems.Of(flow);

        Assert.Equal(
            [("items+2[0]", "items[1]"), ("items+2[1]", "items[0]"), ("items+2[2]", null), ("items+2[3]", null)],
            ItemsOf(flow).Skip(4).Select(item => (item.Instance, item.CarriesOn)));
        Assert.Equal(("items[2]", "items[2]"), (items.ItemOf("items+2[2]"), items.ItemOf("items+2[3]")));
        Assert.Equal((null, null), (items.OwnerNamed("items+2[2]"), items.OwnerNamed("items+2[3]")));

        // Each of a new value names in its record each earlier item it may carry on; every other item says whose it carries on.
        Assert.All(ItemsOf(flow), item => Assert.Equal(item.Instance is "items+2[2]" or "items+2[3]", item.MayCarryOn is not null));
        Assert.All(ItemsOf(flow), item => Assert.True(item.CarriesOn is null != item.MayCarryOn is null, item.Instance));
    }

    /// <summary>
    /// A visit that opened nothing, restored from its record at a resume, passes on the place it took: what the next visit
    /// opens carries on the items of the visit before it, told as it is where the whole run is one session. Without the
    /// place the record says, the next visit could not tell whose items it may carry on, and nobody's changes would be
    /// known to be their own.
    /// </summary>
    [Fact]
    public async Task AVisitThatOpenedNothing_AndWasRestoredAtAResume_PassesOnThePlaceItTook()
    {
        JsonObject[]?[] lists = [[Item("one", "1")], null, [Item("one", "1")]];

        // The process ends right after the plan answered the third list: the visit it opens is drawn by the next session.
        var flow = await AgainAcrossACrashAsync(lists, (instance, to) => instance == "plan+3" && to == nameof(FlowInstanceState.Done), works: 2, resumed: 2);
        var items = FlowItems.Of(flow);

        Assert.Equal(("items", "items+2"), (Step(flow, "items+2").InPlaceOf, Step(flow, "items+3").InPlaceOf));
        Assert.Equal([$"items+3[0]"], ItemsOf(flow).Skip(1).Select(item => item.Instance));
        Assert.Equal("items[0]", Step(flow, "items+3[0]").CarriesOn);
        Assert.Equal("items[0]", items.OwnerNamed("items+3[0]"));
    }

    /// <summary>
    /// The always steps run once per session, and an always group an earlier session ran is opened again by the next in
    /// the place of its earlier visit: its items carry on that visit's, so the work it does again is the same items'.
    /// </summary>
    [Fact]
    public async Task AnAlwaysGroupRunAgainByTheNextSession_OpensInThePlaceOfItsEarlierVisit_AndItsItemsCarryOn()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: ask
                type: pause
                dependsOn: [plan]
                question: go on?
                options: [go]
              - name: after
                type: orient
                dependsOn: [ask]
              - name: report
                dependsOn: [plan]
                forEach: plan.items
                always: true
                steps:
                  - name: note
                    type: orient
            """);
        var runner = new Runner().On("plan", _ => Task.FromResult(Planned(Item("one", "1"), Item("two", "2"))));
        var (harness, layout) = RunIn(temp.Path);
        using var counting = new SessionSteps(runner, Token);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records);

            // The pause asks for itself: the plan, then the always notes of this session, are all the runner is asked for.
            var end = await counting.EndedAsync(coordinator, "plan", "report[0].note", "report[1].note");

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            string[] notes = [.. coordinator.Instances.Keys.Where(id => id.EndsWith(".note", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
            Assert.Equal(["report[0].note", "report[1].note"], notes);
            Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "go", out _));

            end = await counting.EndedAsync(coordinator, "after", "report+2[0].note", "report+2[1].note");
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var items = harness.OrchestrationStore.ReadSpeltItems(layout);

        Assert.Equal(("report", "report[0]", "report[1]"), (Step(flow, "report+2").InPlaceOf, Step(flow, "report+2[0]").CarriesOn, Step(flow, "report+2[1]").CarriesOn));
        Assert.Equal(
            [("report[0]", "report[0]"), ("report[1]", "report[1]")],
            new[] { "report+2[0]", "report+2[1]" }.Select(instance => (items.ItemOf(instance), items.OwnerNamed(instance))));
    }

    /// <summary>
    /// A retry answered while another failure is ending the run is drawn as the run ended - a place-holder that never
    /// ran - and the session that takes the run up draws the group again under the same id, in the place of the visit
    /// that failed: its items carry on that visit's, as the answer meant, and are not new work of their own.
    /// </summary>
    [Fact]
    public async Task ARetryDrawnAsTheRunEnded_IsDrawnAgainInPlaceByTheNextSession_AndItsItemsCarryOn()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: broke
                type: orient
                dependsOn: [plan]
                onFailure: stop
              - name: items
                dependsOn: [plan]
                forEach: plan.items
                onFailure: pause
                steps:
                  - name: work
                    type: orient
              - name: slow
                type: orient
                dependsOn: [plan]
            """);
        var (harness, layout) = RunIn(temp.Path);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var runner = new Runner().On("plan", _ => Task.FromResult(Planned(Item("one", "1"))));
            var work = runner.Hold("work");
            var broke = runner.Hold("broke");
            var slow = runner.Hold("slow");
            using var counting = new SessionSteps(runner, Token);
            var first = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records);

            // The plan and the three held steps: the retry the session draws as it ends never runs, so it asks for nothing more.
            counting.WorkIs(4);
            var session = first.RunAsync(counting.Token);

            // The item's failure pauses the run on its question; while that stands open, another failure ends the run.
            await runner.StartedAsync("items[0].work");
            await runner.StartedAsync("broke");
            await runner.StartedAsync("slow");
            work.Fail();
            await first.SettledAsync(Token);
            var asked = Assert.Single(first.OpenQuestions, question => question.Kind == "failure");
            broke.Fail();
            await first.SettledAsync(Token);

            // Answered retry, and the last step in flight ends: the group's next visit was drawn as the run ended - read
            // once the session is over, for it is drawn in the pass after the answer - and never ran in this session.
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await first.Weighed(first.OfferAnswerAsync(asked.Id, "retry")));
            slow.Done();
            Assert.Equal(FlowRunStatus.Failed, (await counting.Ended(session)).Status);
            var placeholder = first.Instances["items+2"];

            // An instance holds the one it stands in place of by its key, as the run's records do.
            Assert.Equal((FlowInstanceState.NotRun, first.Instances["items"].Id, "the run ended before it"), (placeholder.State, placeholder.InPlaceOf, placeholder.NotRunBecause));
        }

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            using var resumed = new SessionSteps(new Runner().On("plan", _ => Task.FromResult(Planned(Item("one", "1")))), Token);
            var second = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition));

            // The failure that ended the run is given a new attempt, beside the group's visit drawn in place of the failed one.
            var end = await resumed.EndedAsync(second, "broke", "items+2[0].work");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal((second.Instances["items"].Id, 2, FlowInstanceState.Done), (second.Instances["items+2"].InPlaceOf, second.Instances["items+2"].Visit, second.Instances["items+2"].State));
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var items = harness.OrchestrationStore.ReadSpeltItems(layout);

        Assert.Equal(("items", "items[0]"), (Step(flow, "items+2").InPlaceOf, Step(flow, "items+2[0]").CarriesOn));
        Assert.Equal(("items[0]", "items[0]"), (items.ItemOf("items+2[0].work"), items.OwnerNamed("items+2[0]")));
    }

    /// <summary>
    /// A recovery an earlier release recorded - naming no attempt of its source - that failed, its failure asked, and is taken
    /// again by the retry that question is answered in the session that takes the run up takes a place that cannot be told: its items may be the failed visit's, one item with them whose owner is
    /// not known. Said to take its own place, it would be read as new work whose changes are its own.
    /// </summary>
    [Fact]
    public async Task ARecoveryAnEarlierReleaseRecordedFailed_AndTakenAgainAtAResume_TakesAPlaceThatCannotBeTold()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 9
              steps:
                - name: remedies
                  forEach: plan.items
                  steps:
                    - name: work
                      type: orient
                - name: fixed
                  type: build
                  dependsOn: [remedies]
            steps:
              - name: plan
                type: orient
              - name: build
                type: build
                dependsOn: [plan]
                onFailure: recover
            """);
        var builds = 0;
        var fixes = 0;
        Runner Runs() => new Runner()
            .On("plan", _ => Task.FromResult(Planned(Item("one", "1"))))
            .On("build", _ => Task.FromResult(++builds < 3 ? Red : Green))
            .On("fixed", _ => Task.FromResult(++fixes == 1 ? Red : Green));
        var (harness, layout) = RunIn(temp.Path);
        var runner = Runs();
        using var counting = new SessionSteps(runner, Token);

        // The recovery's visit fails, and its failure is asked: it stands paused on that question.
        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var end = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records), "plan", "build", "recover.remedies[0].work", "recover.fixed");

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        // An earlier release named no attempt on a recovery's record, and said neither whose place a visit took nor whose
        // work item an item carries on: the failed visit is read back as that release wrote it.
        Assert.True(EarlierRelease.Steps(layout) > 0, "the record held nothing an earlier release did not write");
        var stripped = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal(("build", null, nameof(FlowInstanceState.Paused)), (Step(stripped, "recover").RaisedBy, Step(stripped, "recover").RaisedByAttempt, Step(stripped, "recover").State));

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            // The visit taken again and the build it mends, then the visit a new failure raises with the build that passes: each
            // build a new visit, as each raise is.
            var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition));
            Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", out var refused), refused);
            var end = await counting.EndedAsync(
                coordinator,
                "recover+2.remedies[0].work", "recover+2.fixed", "build+2", "recover+3.remedies[0].work", "recover+3.fixed", "build+3");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var items = harness.OrchestrationStore.ReadSpeltItems(layout);

        // The earlier release's visit is read back without an attempt; the visit taken again names its source's.
        Assert.Equal((null, 1), (Step(flow, "recover").RaisedByAttempt, Step(flow, "recover+2").RaisedByAttempt));
        Assert.Equal((null, "recover+3"), (Step(flow, "recover+2").InPlaceOf, Step(flow, "recover+3").InPlaceOf));
        Assert.Null(Step(flow, "recover+2.remedies[0]").CarriesOn);
        Assert.Equal(("recover.remedies[0]", null), (items.ItemOf("recover+2.remedies[0]"), items.OwnerNamed("recover+2.remedies[0]")));

        // The earlier release's item, whose record said nothing of it, is settled once by the session that took the run up -
        // its own, its visit the first - and written; every item's record says whose work item it carries on, or each it may.
        Assert.Equal(("recover.remedies[0]", null), (Step(flow, "recover.remedies[0]").CarriesOn, Step(flow, "recover.remedies[0]").MayCarryOn));
        Assert.All(ItemsOf(flow), item => Assert.True(item.CarriesOn is null != item.MayCarryOn is null, item.Instance));
    }

    /// <summary>
    /// The run's work items and its own values are kept as the run makes its instances, each item taken once as it is made
    /// and settled already - its own, where its visit is the first - and the run's record of affected tests by key and by
    /// work item: a run of many items, a step of each reading the run's values as it starts (<c>run.itemAffected</c>) and
    /// keeping its filter's units under its item's name, takes work linear in its items, never reading every instance it
    /// made, nor every item's entries, again for a read or a keep. Counted by the steps the run takes, at three lengths of
    /// its list, never by a clock - each operation of admission's ordered queues one step, for they deepen with what they
    /// hold (<see cref="DssHarness.Core.Work.Operation"/>), and every item's index of one digit, for the spellings the run
    /// makes count their characters (<see cref="DssHarness.Core.Work.Text"/>). Red where a work item's affected tests are sought among every
    /// entry the record holds.
    /// </summary>
    [Fact]
    public async Task ARunOfManyItemsReadingTheRunsValues_KeepsItsItemsAsItMakesThem_LinearInTheItems()
    {
        const int Size = 3;
        var counted = new Dictionary<int, long>();
        var definition = AgainDefinition(
            "then: plan",
            """
                steps:
                  - name: look
                    type: test
                    filter: [B.1]
                    affected: '{item.name}'
                    exclude: ['{run.itemAffected}']
            """,
            around: false,
            repeat: 0);

        foreach (var size in new[] { Size, 2 * Size, 3 * Size })
        {
            using var temp = new TempDirectory();
            var (harness, layout) = RunIn(temp.Path);
            var ats = Enumerable.Range(0, size).Select(at => at.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
            using var counting = new SessionSteps(AgainRunner([[.. ats.Select(at => Item("i" + at, at))]]).On("look", _ => Task.FromResult(Green)), Token);

            using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
            {
                var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records);
                counted[size] = await DssHarness.Core.Work.CountedAsync(async () =>
                {
                    var end = await counting.EndedAsync(coordinator, ["plan", .. ats.Select(at => $"items[{at}].look"), "check"]);
                    Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                }, operations: true);
            }

            Assert.Equal(ats.Select(at => ($"items[{at}]", (string?)$"items[{at}]")), ItemsOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!).Select(item => (item.Instance, item.CarriesOn)));
            Assert.Equal(
                ats.Select(at => ($"i{at}", (string?)$"items[{at}]")).OrderBy(entry => entry.Item1, StringComparer.Ordinal),
                harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries.Select(entry => (entry.Key, entry.Item)).OrderBy(entry => entry.Key, StringComparer.Ordinal));
        }

        _ = LinearWork.Grows(size => counted[size], Size, "a run of many items, a step of each reading the run's values as it starts and keeping its units");
    }

    /// <summary>
    /// The engine reads a group's instance as the run's record does: a recovery an earlier release recorded failed, taken
    /// again by the retry answered at a resume, is one item with the failed visit's in the session as in its record, so a test step of it that
    /// fills the key the earlier visit's step kept joins that entry, which stays the earlier item's. Red where the engine
    /// reads the failed visit as one that did not fail: the step's item is its own there, and it fails 12 as another owner's.
    /// </summary>
    [Fact]
    public async Task ARecoveryAnEarlierReleaseRecordedFailed_TakenAgain_IsOneItemWithItInTheSession_ItsTestStepJoiningItsEntry()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 9
              steps:
                - name: remedies
                  forEach: plan.items
                  steps:
                    - name: verify
                      type: test
                      filter: [B.1]
                      affected: 'a'
                - name: fixed
                  type: build
                  dependsOn: [remedies]
            steps:
              - name: plan
                type: orient
              - name: build
                type: build
                dependsOn: [plan]
                onFailure: recover
            """);
        var builds = 0;
        var fixes = 0;
        var runner = new Runner()
            .On("plan", _ => Task.FromResult(Planned(Item("one", "1"))))
            .On("build", _ => Task.FromResult(++builds < 2 ? Red : Green))
            .On("fixed", _ => Task.FromResult(++fixes == 1 ? Red : Green));
        var (harness, layout) = RunIn(temp.Path);
        using var counting = new SessionSteps(runner, Token);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var end = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records), "plan", "build", "recover.remedies[0].verify", "recover.fixed");

            Assert.Equal(FlowRunStatus.Paused, end.Status);
        }

        // The run as a release from 0.6.21 to 0.6.23 wrote it: no attempt on the recovery's record, and the units under 'a'
        // saying no owner.
        Assert.True(EarlierRelease.Steps(layout) > 0, "the record held nothing an earlier release did not write");
        _ = EarlierRelease.KeepWhole(layout.AffectedTestsFile, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "B.1"
                  ],
                  "by": "recover.remedies[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition));
            Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", out var refused), refused);
            var end = await counting.EndedAsync(
                coordinator,
                "recover+2.remedies[0].verify", "recover+2.fixed", "build+2");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var items = harness.OrchestrationStore.ReadSpeltItems(layout);
        var entry = Assert.Single(harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries);

        Assert.Equal("recover.remedies[0]", items.ItemOf("recover+2.remedies[0]"));
        Assert.Equal(("a", "recover.remedies[0]", "recover+2.remedies[0].verify"), (entry.Key, entry.Item, entry.By));
        Assert.Equal(["B.1"], entry.Filters);
    }

    /// <summary>
    /// A run a release from 0.6.21 to 0.7.2 began is taken up with each entry of its record of affected tests of the work
    /// item the resume's own reading of the run's steps gives the step that kept it: a later visit's item that could not
    /// be told from the earlier ones is one item with them, so an entry an earlier item kept is that one item's - the
    /// engine reading the visit that release left as its record does - and the later item's test step that fills the key
    /// joins it. Red where the resume reads the owners without the run's steps, and where the engine reads that visit as
    /// one nobody left: the later step fails 12 as another owner's.
    /// </summary>
    [Fact]
    public async Task ARunRelease072Began_ReadsEachEntrysOwnerFromTheResumesSteps_AnItemFoundOneWithItJoiningItsEntry()
    {
        using var temp = new TempDirectory();
        var definition = AgainDefinition(
            "then: plan",
            """
                steps:
                  - name: work
                    type: orient
                  - name: verify
                    type: test
                    dependsOn: [work]
                    filter: [B.1]
                    affected: '{item.name}'
            """,
            around: false,
            repeat: 0);
        JsonObject[][] lists = [[Item("one", "1"), Item("two", "2")], [Item("two", "new")]];
        var (harness, layout) = RunIn(temp.Path);

        // The process ends once the later visit's item has done its first step: its test step is the next session's.
        using (var held = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var cutting = new CrashingRecords(held, _ => false, picksStep: (instance, to) => instance == "items+2[0].work" && to == nameof(FlowInstanceState.Done));
            using var counting = new SessionSteps(AgainRunner(lists), Token);
            _ = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: cutting), 11);
            Assert.True(cutting.Ended, "the process ended where the test put its end");
        }

        // As that release wrote it: no place a visit took, and the units under each key saying no owner.
        Assert.True(EarlierRelease.StepsOf072(layout) > 0, "the record held nothing an earlier release did not write");
        _ = EarlierRelease.KeepWhole(layout.AffectedTestsFile, """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "one",
                  "units": [
                    "B.1"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                },
                {
                  "key": "two",
                  "units": [
                    "B.1"
                  ],
                  "by": "items[1].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """);

        // The later visit took the place of the one the redirect left, and its item of a new value may be either earlier
        // one: the three are one item, the first the run made standing for them.
        var resume = ResumeOf(harness, layout, definition);
        Assert.Equal([("one", "items[0]"), ("two", "items[0]")], resume.AffectedTests!.Select(entry => (entry.Key, entry.Item)));

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            using var again = new SessionSteps(AgainRunner([]), Token);
            var end = await again.EndedAsync(TestAdvice.Coordinator(definition, again, new RunnerFacts(), new JumpingClock(), records: records, resume: resume), "items+2[0].verify", "check+2");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var entries = harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries;
        Assert.Equal([("one", "items[0]", "items[0].verify"), ("two", "items[0]", "items+2[0].verify")], entries.Select(entry => (entry.Key, entry.Item, entry.By)));
    }

    /// <summary>
    /// A run release 0.7.2 began, which said no place a visit took, is taken up with the later visit's items each written
    /// with what it may carry on, and whether it alone: where that visit's place is not told but is the one visit before it
    /// alone, an item of an earlier item's whole value may carry on that one alone - its record says so from the resume on -
    /// and so may each item of its own forEach, which the session opens, of the one earlier item of its value there; one of
    /// a new value may be any earlier item, and not alone. A session that takes the run up again once the item's own
    /// forEach was written reads what each item may carry on back from its record, and the run's records say at its end
    /// what one session's say. Red where the resume's settling, or the forEach it opens, writes no item alone, and where a
    /// later resume reads an item's record without its being alone.
    /// </summary>
    /// <param name="takenUpAgain">Whether the process ends again once the first item's own forEach is written, and a third session ends the run.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnItemOfAVisitWhoseUntoldPlaceIsItsAlone_MayCarryOnTheOneItemAlone_AsItsRecordSaysAcrossResumes(bool takenUpAgain)
    {
        using var temp = new TempDirectory();
        var definition = AgainDefinition(
            "then: plan",
            """
                steps:
                  - name: work
                    type: orient
                  - name: parts
                    forEach: item.parts
                    dependsOn: [work]
                    steps:
                      - name: piece
                        type: orient
            """,
            around: false,
            repeat: 0);
        JsonObject[] parts = [Item("left", "l"), Item("right", "r")];
        JsonObject[][] lists = [[With("one", "1", parts), With("two", "2", parts)], [With("one", "1", parts), With("three", "3", parts)]];
        var (harness, layout) = RunIn(temp.Path);

        // The process ends once the later visit's first item has done its first step: its own forEach is the next session's.
        using (var held = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var cutting = new CrashingRecords(held, _ => false, picksStep: (instance, to) => instance == "items+2[0].work" && to == nameof(FlowInstanceState.Done));
            using var counting = new SessionSteps(AgainRunner(lists), Token);
            _ = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: cutting), 17);
            Assert.True(cutting.Ended, "the process ended where the test put its end");
        }

        // As that release wrote it: no place a visit took, and no item saying whose work item it carries on.
        Assert.True(EarlierRelease.StepsOf072(layout) > 0, "the record held nothing an earlier release did not write");
        string[] left = ["items+2[0].parts[0].piece", "items+2[0].parts[1].piece", "items+2[1].work", "items+2[1].parts[0].piece", "items+2[1].parts[1].piece", "check+2"];

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            // Where it is taken up again, the process ends as the first item's own forEach starts its first step, its items written.
            var cutting = new CrashingRecords(records, _ => false, picksStep: (instance, to) => takenUpAgain && instance == "items+2[0].parts[0].piece" && to == nameof(FlowInstanceState.Running));
            using var taken = new SessionSteps(AgainRunner([]), Token);
            var end = await taken.EndedAsync(TestAdvice.Coordinator(definition, taken, new RunnerFacts(), new JumpingClock(), records: cutting, resume: ResumeOf(harness, layout, definition)), left);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(takenUpAgain, cutting.Ended);
        }

        if (takenUpAgain)
        {
            using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
            using var again = new SessionSteps(AgainRunner([]), Token);
            var end = await again.EndedAsync(TestAdvice.Coordinator(definition, again, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition)), left);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        static (string, string?, string?, bool?) Said(FlowStepRecord item)
            => (item.Instance, item.CarriesOn, item.MayCarryOn is { } may ? string.Join(", ", may) : null, item.MayCarryOnAlone);

        Assert.Equal(
            [
                ("items+2[0]", null, "items[0]", true),
                ("items+2[0].parts[0]", null, "items[0].parts[0]", true),
                ("items+2[0].parts[1]", null, "items[0].parts[1]", true),
            ],
            ItemsOf(flow).Where(item => item.Instance.StartsWith("items+2[0]", StringComparison.Ordinal)).OrderBy(item => item.Instance, StringComparer.Ordinal).Select(Said));
        Assert.All(
            ItemsOf(flow).Where(item => item.Instance.StartsWith("items+2[1]", StringComparison.Ordinal)),
            item => Assert.Equal((item.Instance, true, (bool?)null), (item.Instance, item.CarriesOn is null != item.MayCarryOn is null, item.MayCarryOnAlone)));
    }

    /// <summary>
    /// A run release 0.7.2 began, which said no place a visit took and no item whose work item it carries on, is settled
    /// once: the session that takes it up writes each item it settled into the item's own record as its start's first
    /// writes, so a later session reads every item as written, though the one between rewrote only some of their records.
    /// Two items of the later visit hold the earlier one's very value, which began: each may carry it on, neither alone. In
    /// the session between the process ends as the first item's ending is written, before the second's. Red where the settled items
    /// are written only as each is next rewritten: the third session finds the second unsaid beside the first, read as
    /// written, and settles it as carrying on the earlier item alone.
    /// </summary>
    [Fact]
    public async Task AnEarlierReleasesItemsSettledByAResume_AreWrittenAtItsStart_ALaterResumeReadingThemAsSettled()
    {
        using var temp = new TempDirectory();
        var definition = AgainDefinition(
            "then: plan",
            """
                steps:
                  - name: work
                    type: orient
            """,
            around: false,
            repeat: 0);
        var (harness, layout) = RunIn(temp.Path);

        // The process ends once the later visit's items are written, each in its own record: nothing of them run.
        using (var held = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var cutting = new CrashingRecords(held, _ => false, picksStep: (instance, to) => instance == "items+2[1]" && to == nameof(FlowInstanceState.Running));
            using var counting = new SessionSteps(AgainRunner([[Item("one", "1")], [Item("one", "1"), Item("one", "1")]]), Token);
            _ = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: cutting), "plan", "items[0].work", "check", "back", "plan+2", "items+2[0].work", "items+2[1].work", "check+2");
            Assert.True(cutting.Ended, "the process ended where the test put its end");
        }

        Assert.True(EarlierRelease.StepsOf072(layout) > 0, "the record held nothing an earlier release did not write");

        // The session between: both items' work ends, and the process ends as the first item's ending is written - a visit's
        // items end together, once the work of every one of them has (FlowCoordinator.EndGroups) - before the second's, the
        // second item's own record as the session's start left it. No step waits on that ending: a step held until it is
        // written would hold it off for ever.
        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var cutting = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "items+2[0]" && to == nameof(FlowInstanceState.Done));
            using var between = new SessionSteps(AgainRunner([]), Token);
            var end = await between.EndedAsync(TestAdvice.Coordinator(definition, between, new RunnerFacts(), new JumpingClock(), records: cutting, resume: ResumeOf(harness, layout, definition)), "items+2[0].work", "items+2[1].work", "check+2");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.True(cutting.Ended, "the process ended where the test put its end");
        }

        // The later session ends the second item and the visit from what the records hold, and runs the visit's check: the
        // work of both items ended before the process did.
        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            using var later = new SessionSteps(AgainRunner([]), Token);
            var end = await later.EndedAsync(TestAdvice.Coordinator(definition, later, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition)), "check+2");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal(
            [("items+2[0]", null, "items[0]", null), ("items+2[1]", null, "items[0]", null)],
            ItemsOf(flow).Where(item => item.Instance.StartsWith("items+2", StringComparison.Ordinal)).Select(item => (item.Instance, item.CarriesOn, item.MayCarryOn is { } may ? string.Join(", ", may) : null, item.MayCarryOnAlone)));
    }

    /// <summary>
    /// A <c>forEach</c>'s visit and the items it opens are recorded together, the visit's own record first, written once
    /// every item is made: where the process ends as that record, or the first item's own, reaches the disk, the session
    /// that takes the run up finds every item and runs each. Where the records hold the visit alone - running, no item of it
    /// recorded, as an earlier build that wrote the visit first left a process that ended there, or stopped, where the run
    /// was stopped since - that session opens the visit's items as it would have, its record saying so, and never reads it
    /// as a visit of no item. Red where the visit's record is written before its items are made (the first two: none of
    /// them, or one, read back, and the run never runs the rest), and where the resume leaves a visit holding no item as it
    /// found it (the last two).
    /// </summary>
    /// <param name="crash">The instance whose first record ends the process once it reaches the disk.</param>
    /// <param name="alone">How the visit stands in the records, then made to hold it alone, as an earlier build left them; null where they stay as the process left them.</param>
    [Theory]
    [InlineData("items", null)]
    [InlineData("items[0]", null)]
    [InlineData("items", "Running")]
    [InlineData("items", "Stopped")]
    public async Task AForEachsVisitTheProcessEndedInAsItOpened_HasEveryItemRunAtTheResume_NeverFewer(string crash, string? alone)
    {
        using var temp = new TempDirectory();
        var definition = AgainDefinition(
            "then: plan",
            """
                steps:
                  - name: work
                    type: orient
            """,
            around: false,
            repeat: 0);
        var (harness, layout) = RunIn(temp.Path);

        using (var held = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var cutting = new CrashingRecords(held, _ => false, picksStep: (instance, to) => instance == crash && to == nameof(FlowInstanceState.Running));
            using var counting = new SessionSteps(AgainRunner([[Item("one", "1"), Item("two", "2")]]), Token);
            _ = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: cutting), "plan", "items[0].work", "items[1].work", "check");
            Assert.True(cutting.Ended, "the process ended where the test put its end");
        }

        var cut = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((nameof(FlowInstanceState.Running), "items[0], items[1]"), (Step(cut, "items").State, string.Join(", ", ItemsOf(cut).Select(item => item.Instance))));

        if (alone is not null)
        {
            // As an earlier build left it, the process ending once the visit's own record was written: none of its items.
            _ = EarlierRelease.NamesOf072(layout);
            cut = harness.OrchestrationStore.ReadFlow(layout)!;
            var visit = Step(cut, "items") with { State = alone };
            harness.OrchestrationStore.WriteStepRecord(layout.StepRecordFile("items"), visit);
            harness.OrchestrationStore.WriteFlow(layout, cut with
            {
                Steps = [.. cut.Steps.Where(step => !step.Instance.StartsWith("items[", StringComparison.Ordinal)).Select(step => step.Instance == "items" ? visit : step)],
            });
        }

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            using var again = new SessionSteps(AgainRunner([]), Token);
            var end = await again.EndedAsync(TestAdvice.Coordinator(definition, again, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition)), "items[0].work", "items[1].work", "check");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal(
            [("items", "Done", null), ("items[0]", "Done", "one"), ("items[1]", "Done", "two")],
            flow.Steps.Where(step => step.Instance.StartsWith("items", StringComparison.Ordinal) && step.Group).Select(step => (step.Instance, step.State, (string?)step.Item?["name"]?.GetValue<string>())));

        // Only a visit read back holding no item is opened at the resume, and its record says so once.
        var opened = SpeltRun.ReadEvents(layout).Events.Where(read => read.Instance == "items" && read.Detail is not null && read.Detail.StartsWith("its items are opened", StringComparison.Ordinal)).Select(read => read.Detail);
        Assert.Equal(alone is not null ? new string?[] { "its items are opened at the resume: the process that drew it ended before the run's state held any of them (2 opened)" } : [], opened);
    }

    /// <summary>
    /// A <c>forEach</c>'s visit recorded alone whose items cannot be opened - its list is no list, they would pass the
    /// run's instance bound, or an input of the workflow it uses cannot be read - fails at the resume as it would have where
    /// it was drawn, with that code and why and none of its items made: never read as a visit of no item, done with none,
    /// nor left running.
    /// </summary>
    /// <param name="unopened">What its items cannot be opened for: its <c>list</c>, the <c>bound</c>, or a <c>with</c> value.</param>
    /// <param name="exit">The code it fails with.</param>
    /// <param name="why">Why it failed, whole.</param>
    [Theory]
    [InlineData("list", HarnessExit.ConfigInvalid, "expression 'forEach' of 'items': 'plan.items' is a text, and a list is read there")]
    [InlineData("bound", HarnessExit.Refused, "group 'items' would bring this run to 6 step instances, and at most 5 are allowed (maxInstances). A step instance is one run of a step: one for each work item, each iteration and each visit. Raise maxInstances, or lower a loop's bounds")]
    [InlineData("with", HarnessExit.ConfigInvalid, "expression 'with.title' of 'items[0]': '{item.absent}' reads nothing")]
    public async Task AForEachsVisitRecordedAlone_WhoseItemsCannotBeOpened_FailsAtTheResume_AsItWouldHave(string unopened, int exit, string why)
    {
        using var temp = new TempDirectory();
        var caller = Parse($$"""
            name: flow{{(unopened == "bound" ? "\nmaxInstances: 5" : string.Empty)}}
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.items
                dependsOn: [plan]
                onFailure: continue
            {{Indented(unopened == "with" ? "use: ./part/part.yml\nwith:\n  title: '{item.absent}'" : "steps:\n  - name: work\n    type: orient", 4)}}
            """);
        var definition = WorkflowResolver.Resolve(caller, "flow", path => path != "flow/part/part.yml" ? null : """
            name: part
            inputs:
              - name: title
                kind: text
                required: true
            steps:
              - name: work
                type: orient
            """).Definition;
        var (harness, layout) = RunIn(temp.Path);

        // The visit's first record holds no item, for none can be opened: the process ends with it, before its failure.
        using (var held = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var cutting = new CrashingRecords(held, _ => false, picksStep: (instance, to) => instance == "items" && to == nameof(FlowInstanceState.Running));
            using var counting = new SessionSteps(AgainRunner(unopened == "list" ? [] : [[Item("one", "1"), Item("two", "2")]]), Token);
            _ = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: cutting), "plan");
            Assert.True(cutting.Ended, "the process ended where the test put its end");
        }

        var cut = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((nameof(FlowInstanceState.Running), string.Empty), (Step(cut, "items").State, string.Join(", ", ItemsOf(cut).Select(item => item.Instance))));

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            using var again = new SessionSteps(AgainRunner([]), Token);
            var end = await again.EndedAsync(TestAdvice.Coordinator(definition, again, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition)), 0);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["items"], end.PassedOver);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((nameof(FlowInstanceState.Failed), (int?)exit, why), (Step(flow, "items").State, Step(flow, "items").Exit, Step(flow, "items").Error));
        Assert.Empty(ItemsOf(flow));
    }

    /// <summary>
    /// A run paused, or stopped, while work items are open - each item's own instance running as its visit does, and
    /// holding no item - is taken up inside them: the steps of each item that had not ended run, the group and the run end
    /// done, and nothing is opened again. Red where an item's own instance is read as a <c>forEach</c>'s visit that opened
    /// none of its items: the resume opens items inside the item, or ends in a defect before it runs anything.
    /// </summary>
    /// <param name="stopped">Whether the session was stopped, rather than paused.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunPausedOrStoppedInsideItsItems_IsTakenUpInsideThem_NoItemOpenedAgain(bool stopped)
    {
        using var temp = new TempDirectory();
        var definition = AgainDefinition(
            "then: plan",
            """
                steps:
                  - name: work
                    type: orient
                  - name: verify
                    type: orient
                    dependsOn: [work]
            """,
            around: false,
            repeat: 0);
        var (harness, layout) = RunIn(temp.Path);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var runner = AgainRunner([[Item("one", "1"), Item("two", "2")]]);
            var work = runner.Hold("work");
            using var counting = new SessionSteps(runner, Token);

            // A clock that passes no bound of its own: each step ends as its runner answers it.
            var first = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new TimerClock(), records: records);
            counting.WorkIs(3);
            var session = first.RunAsync(counting.Token);
            await runner.StartedAsync("items[0].work");
            await runner.StartedAsync("items[1].work");

            if (stopped)
            {
                first.RequestStop();
            }
            else
            {
                first.RequestPause("command");
            }

            // Read before either item's work ends, so no step of an item starts after it.
            await first.SettledAsync(Token);
            work.Done();

            Assert.Equal(stopped ? FlowRunStatus.Stopped : FlowRunStatus.Paused, (await counting.Ended(session)).Status);
        }

        var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var working = stopped ? nameof(FlowInstanceState.Stopped) : nameof(FlowInstanceState.Done);
        Assert.Equal(
            [
                ("items", nameof(FlowInstanceState.Running)),
                ("items[0]", nameof(FlowInstanceState.Running)),
                ("items[0].work", working),
                ("items[1]", nameof(FlowInstanceState.Running)),
                ("items[1].work", working),
            ],
            left.Steps.Where(step => step.Instance is "items" or "items[0]" or "items[1]" or "items[0].work" or "items[1].work")
                .Select(step => (step.Instance, step.State))
                .OrderBy(step => step.Instance, StringComparer.Ordinal));

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            using var again = new SessionSteps(AgainRunner([]), Token);
            string[] asked = stopped
                ? ["items[0].work", "items[1].work", "items[0].verify", "items[1].verify", "check"]
                : ["items[0].verify", "items[1].verify", "check"];
            var end = await again.EndedAsync(TestAdvice.Coordinator(definition, again, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition)), asked);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(
            [("items", "Done", null), ("items[0]", "Done", "one"), ("items[1]", "Done", "two")],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Group).Select(step => (step.Instance, step.State, (string?)step.Item?["name"]?.GetValue<string>())));
        Assert.DoesNotContain(
            SpeltRun.ReadEvents(layout).Events,
            read => read.Detail is { } detail && detail.StartsWith("its items are opened", StringComparison.Ordinal));
    }

    /// <summary>
    /// An entry is of the work item the item it was kept for is one with as the run's steps read them now: where a later
    /// visit's item of a new value may be any earlier item that began, those are one item since, the first the run made
    /// standing for them, and a step of it that fills the key another of them kept joins that entry. Read without the
    /// join, each is its own. Red where an entry is read as the item it was kept for alone: the later step fails 12. A
    /// template the later item fills before its test step keeps (<c>run.itemAffected</c>) reads both entries as its own -
    /// the one the first visit's other item kept still saying that item: red where an entry's item is read as it was kept.
    /// </summary>
    [Fact]
    public async Task AnEntryOfAnItemFoundOneWithAnEarlierSince_IsThatItemsEntry_ALaterStepOfItJoiningIt()
    {
        using var temp = new TempDirectory();
        var definition = AgainDefinition(
            "then: plan",
            """
                steps:
                  - name: look
                    type: test
                    when: item.value == 'new'
                    exclude: ['{run.itemAffected}']
                  - name: verify
                    type: test
                    dependsOn: [look]
                    filter: [B.1]
                    affected: '{item.name}'
            """,
            around: false,
            repeat: 0);
        var (harness, layout) = RunIn(temp.Path);
        var looked = new System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        using var counting = new SessionSteps(
            AgainRunner([[Item("one", "1"), Item("two", "2")], [Item("two", "new")]]).On("look", run =>
            {
                looked[run.Spelling] = run.Step.Exclude;
                return Task.FromResult(Green);
            }),
            Token);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var end = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records), "plan", "items[0].verify", "items[1].verify", "check", "back", "plan+2", "items+2[0].look", "items+2[0].verify", "check+2");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var items = harness.OrchestrationStore.ReadSpeltItems(layout);
        var entries = harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries;
        var (second, later) = (SpeltRun.IdOf(layout, "items[1]"), SpeltRun.IdOf(layout, "items+2[0]"));
        var kept = new FlowAffectedTests("two", ["B.1"], SpeltRun.IdOf(layout, "items[1].verify"), default) { Item = second };

        Assert.Equal(("items[0]", "items[0]"), (items.ItemOf("items[1]"), items.ItemOf("items+2[0]")));
        Assert.Equal([("one", "items[0]", "items[0].verify"), ("two", "items[0]", "items+2[0].verify")], entries.Select(entry => (entry.Key, entry.Item, entry.By)));
        Assert.Equal((SpeltRun.IdOf(layout, "items[0]"), true), (kept.OwnerAmong(items.Items), kept.IsOf(later, items.Items)));

        // Among items no run holds yet the entry is its own item's: asked as such a reading names its instances - spelt, for
        // a tree refuses an id not of its own form (FlowInstanceTree).
        var spelt = kept with { Item = "items[1]", By = "items[1].verify" };
        Assert.Equal(("items[1]", false), (spelt.OwnerAmong(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)), spelt.IsOf("items+2[0]", SpeltRun.ItemsOf(null, OrchestrationKit.Spelt))));
        Assert.Equal(
            ["'one': given every leg as a person wrote its filter: B.1\n'two': given every leg as a person wrote its filter: B.1"],
            looked["items+2[0].look"]);
    }

    /// <summary>
    /// The units a check named for a work item are handed every later test step of the item that chooses by its changes,
    /// of every instance found one item with it since: where a later visit's item of a new value may be any earlier item
    /// that began, the unit a check named for the second earlier item is handed the later item's step - the item read as
    /// the first the run made, the entry kept under the second. Red where an item's entries are those kept for that item
    /// alone: the later step is handed nothing.
    /// </summary>
    [Fact]
    public async Task TheUnitsACheckNamedForAnItemFoundOneWithAnEarlierSince_AreHandedTheLaterItemsTestStep()
    {
        using var temp = new TempDirectory();
        var definition = AgainDefinition(
            "then: plan",
            """
                steps:
                  - name: route
                    type: orient
                  - name: verify
                    type: test
                    dependsOn: [route]
                    filterFrom: changes
            """,
            around: false,
            repeat: 0);
        var (harness, layout) = RunIn(temp.Path);
        DssHarness.Core.Testing.Affected.AffectedNamed[] check = [new("Check.1", DssHarness.Core.Testing.Affected.AffectedNamers.Check)];
        var handed = new System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<DssHarness.Core.Testing.Affected.AffectedNamed>>(StringComparer.Ordinal);
        using var counting = new SessionSteps(
            AgainRunner([[Item("one", "1"), Item("two", "2")], [Item("two", "new")]])
                .On("route", run => Task.FromResult(run.Spelling == "items[1].route" ? Green with { Named = check } : Green))
                .On("verify", run =>
                {
                    handed[run.Spelling] = run.Named;
                    return Task.FromResult(Green);
                }),
            Token);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var end = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records), "plan", "items[0].route", "items[0].verify", "items[1].route", "items[1].verify", "check", "back", "plan+2", "items+2[0].route", "items+2[0].verify", "check+2");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal("items[0]", harness.OrchestrationStore.ReadSpeltItems(layout).ItemOf("items+2[0]"));
        Assert.Equal((0, 1, 1), (handed["items[0].verify"].Count, handed["items[1].verify"].Count, handed["items+2[0].verify"].Count));
        Assert.Equal(check, handed["items+2[0].verify"]);
    }

    /// <summary>
    /// A run whose group <c>items</c> - in a block, or a repeat, named <c>phase</c> where <paramref name="around"/> says so -
    /// expands each of <paramref name="lists"/> in turn, sent back by <paramref name="then"/> until the last: what its
    /// records hold. A null list is one that cannot be expanded: the group fails, the run goes on, and is sent back as of any other.
    /// Its one session asks its runner for the plan and for the check once per list, for the sending back once per list but
    /// the last, and for <paramref name="works"/> steps inside the items - and for nothing else.
    /// </summary>
    /// <param name="lists">The lists the plan answers, one per visit; null for one that cannot be expanded.</param>
    /// <param name="then">Where the run is sent back to.</param>
    /// <param name="steps">The items' own steps, as the definition's text.</param>
    /// <param name="works">The steps the items' own steps ask for over every list and every round: none for a list that cannot be expanded.</param>
    /// <param name="around">Whether the group sits in a block named <c>phase</c>.</param>
    /// <param name="repeat">How many rounds the block repeats, where it does.</param>
    /// <returns>What the run's records hold at its end.</returns>
    private static async Task<FlowFile> AgainAsync(JsonObject[]?[] lists, string then, string steps, int works, bool around = false, int repeat = 0)
    {
        using var temp = new TempDirectory();
        var definition = AgainDefinition(then, steps, around, repeat);
        var (harness, layout) = RunIn(temp.Path);
        using var counting = new SessionSteps(AgainRunner(lists), Token);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var end = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records), (lists.Length * 3) - 1 + works);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        return harness.OrchestrationStore.ReadSpeltFlow(layout)!;
    }

    /// <summary>
    /// The run of <see cref="AgainAsync"/> over <paramref name="lists"/>, sent back to <c>plan</c> each time, in two sessions:
    /// the process ends where <paramref name="crash"/> says - after the step's change that names it reached the disk - and
    /// a session that takes the run up from the records goes on to its end. What its records hold then. In memory the first
    /// session goes on to the run's end, asking for every step it would have (<paramref name="works"/> inside the items);
    /// the second asks for the <paramref name="resumed"/> steps the records left undone.
    /// </summary>
    /// <param name="lists">The lists the plan answers, one per visit; null for one that cannot be expanded.</param>
    /// <param name="crash">The step and the state it goes to that end the process, by instance.</param>
    /// <param name="works">The steps the items' own steps ask for over every list, as the one session of <see cref="AgainAsync"/> asks for them.</param>
    /// <param name="resumed">The steps the session that takes the run up asks for.</param>
    /// <returns>What the run's records hold at the second session's end.</returns>
    private static async Task<FlowFile> AgainAcrossACrashAsync(JsonObject[]?[] lists, Func<string?, string?, bool> crash, int works, int resumed)
    {
        using var temp = new TempDirectory();
        var definition = AgainDefinition(
            "then: plan",
            """
                steps:
                  - name: work
                    type: orient
            """,
            around: false,
            repeat: 0);
        var (harness, layout) = RunIn(temp.Path);

        using (var held = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var cutting = new CrashingRecords(held, _ => false, picksStep: crash);
            using var counting = new SessionSteps(AgainRunner(lists), Token);
            _ = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: cutting), (lists.Length * 3) - 1 + works);
            Assert.True(cutting.Ended, "the process ended where the test put its end");
        }

        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        using var again = new SessionSteps(AgainRunner([]), Token);
        var end = await again.EndedAsync(TestAdvice.Coordinator(definition, again, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition)), resumed);

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

        return harness.OrchestrationStore.ReadSpeltFlow(layout)!;
    }

    /// <summary>
    /// The definition of <see cref="AgainAsync"/>: the lists' group, in a block or a repeat where <paramref name="around"/>
    /// and <paramref name="repeat"/> say so, before a check that sends the run back by <paramref name="then"/>.
    /// </summary>
    private static WorkflowDefinition AgainDefinition(string then, string steps, bool around, int repeat)
    {
        // What it holds is given as deep as it stands in a group of the file's own steps.
        var group = $"""
            - name: items
            {(around ? string.Empty : "  dependsOn: [plan]")}
              forEach: plan.items
              onFailure: continue
            {string.Join('\n', steps.Split('\n').Select(line => line[2..]))}
            """;
        var phase = around
            ? $"""
                - name: phase
                  dependsOn: [plan]
                {(repeat > 0 ? $"  repeat: {{until: iteration == {repeat}, maxIterations: 9}}" : string.Empty)}
                  steps:
                {Indented(group, 4)}
                """
            : group;

        return Parse($$"""
            name: flow
            steps:
              - name: plan
                type: orient
            {{Indented(phase, 2)}}
              - name: check
                type: build
                dependsOn: [{{(around ? "phase" : "items")}}]
              - name: back
                type: orient
                on: {step: check, outcome: failure}
                {{then}}
                maxVisits: 9
            """);
    }

    /// <summary>
    /// The runner of <see cref="AgainAsync"/>: <c>plan</c> answers each of <paramref name="lists"/> in turn, and no list
    /// wherever it is asked past them or for one that is null; <c>check</c> fails until the last list has been answered -
    /// green throughout where there is none.
    /// </summary>
    private static Runner AgainRunner(JsonObject[]?[] lists)
    {
        var plans = 0;

        return new Runner()
            .On("plan", _ => Task.FromResult(plans < lists.Length && lists[plans++] is { } list
                ? Planned([.. list])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = "no list" })))
            .On("check", _ => Task.FromResult(plans < lists.Length ? Red : Green));
    }

    private static string Indented(string text, int by)
        => string.Join('\n', text.Split('\n').Where(line => line.Trim().Length > 0).Select(line => new string(' ', by) + line.TrimEnd('\r')));

    private static (HarnessFactory Harness, OrchestratorLayout Layout) RunIn(string directory)
        => (new HarnessFactory(), OrchestratorLayout.Of(new HarnessLayout(directory, directory), "r1"));

    private static WorkflowDefinition Parse(string text) => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    private static FlowResumeState ResumeOf(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
        => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

    private static FlowStepResult Green => FlowStepResult.Ended(passed: true, HarnessExit.Success);

    private static FlowStepResult Red => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)");

    private static FlowStepResult Planned(params JsonObject[] items)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray([.. items.Select(item => item.DeepClone())]) });

    /// <summary>
    /// A visit the engine has not drawn yet, which no record of the run names, is of the item it would stand in, read over the
    /// instances the engine holds: what a check that judges a builder's answer before its own visit is drawn counts a home's
    /// touches by. Red where the items are asked of the instances the record names alone, which refuse it.
    /// </summary>
    [Fact]
    public void AVisitNotDrawnYet_IsOfTheItemItWouldStandIn_AmongTheInstancesTheEngineHolds()
    {
        var spelt = Flow([Loop("items"), Of("items[0]", Item("one", "1")), Worked("items[0]"), Of("items[1]", Item("two", "2")), Worked("items[1]")]);
        var flow = SpeltRun.Keyed(spelt, spelt);
        var ids = FlowInstanceTree.Of(flow);
        var item = ids.Named("items[1]");
        var closing = ids.Member(item, "close", 1);

        var items = FlowItems.AmongRecorded(flow, ids, (_, _) => { }).Now();

        Assert.Equal((item, item), (items.KnownItemOf(closing), items.ItemOf(closing)));
        Assert.Equal($"'{closing}' names no instance this run holds.", Assert.Throws<InvalidOperationException>(() => FlowItems.Of(flow).KnownItemOf(closing)).Message);
    }

    private static JsonObject Item(string name, string value) => new() { ["name"] = name, ["value"] = value };

    private static JsonObject With(string name, string value, JsonObject[] parts)
        => new() { ["name"] = name, ["value"] = value, ["parts"] = new JsonArray([.. parts.Select(part => part.DeepClone())]) };

    private static FlowStepRecord Step(FlowFile flow, string instance) => flow.Steps.Single(step => step.Instance == instance);

    /// <summary>Each item's own record of <paramref name="flow"/>, in the order the run made them.</summary>
    private static IEnumerable<FlowStepRecord> ItemsOf(FlowFile flow)
        => flow.Steps.Where(step => step.Group && FlowInstanceTree.Of(flow).ItemOrNone(step.Instance) == step.Instance);

    private static FlowStepRecord Loop(string instance)
        => new(instance, OrchestrationKit.Spelt.PathOf(instance), true, "Done", 1, OrchestrationKit.Spelt.VisitOf(instance), [], []);

    /// <summary>A loop's visit retried, as every build writes one: failed, and saying its next visit the schedule draws in its place.</summary>
    private static FlowStepRecord Retried(string instance)
        => Loop(instance) with { State = nameof(FlowInstanceState.Failed), Retried = true };

    private static FlowStepRecord Of(string instance, JsonObject item)
        => new(instance, OrchestrationKit.Spelt.PathOf(instance), true, "Done", 1, 1, [], [], Item: item, Index: 0);

    private static FlowStepRecord Worked(string item)
        => new($"{item}.work", OrchestrationKit.Spelt.PathOf($"{item}.work"), false, "Done", 1, 1, [], [], Type: "orient", StartedAt: DateTimeOffset.UnixEpoch);

    private static Func<string, FlowItemStep?> Found(params FlowItemStep[] groups)
        => groups.ToDictionary(group => group.Instance, StringComparer.Ordinal).GetValueOrDefault;

    private static FlowFile Flow(IReadOnlyList<FlowStepRecord> steps)
        => new(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, steps, [], DateTimeOffset.UnixEpoch);

    /// <summary>A runner that ends each step as its test says, green where it says nothing, and holds open the steps a test holds.</summary>
    private sealed class Runner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _steps = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, Task>> _before = new(StringComparer.Ordinal);
        private readonly StepStarts _starts = new();

        public Runner On(string step, Func<FlowStepRun, Task<FlowStepResult>> ends)
        {
            _steps[step] = ends;
            return this;
        }

        public Runner Before(string step, Func<FlowStepRun, Task> does)
        {
            _before[step] = does;
            return this;
        }

        /// <summary>Holds every visit of <paramref name="step"/> open until the test ends it through what this returns.</summary>
        /// <param name="step">The step's name.</param>
        public Held Hold(string step)
        {
            // Without asynchronous continuations: the engine's read of the step's end is posted before the test's ending
            // of it returns, so it is among the messages a settled session has read (FlowSettling).
            var gate = new StepStarts.Gate<FlowStepResult>(_starts, inline: true);
            _steps[step] = _ => gate.Hand();
            return new Held(gate);
        }

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/>, failing as soon as the session it waits in ended without it (<see cref="StepStarts"/>).</summary>
        /// <param name="instance">The instance's id.</param>
        public RunWait<string> StartedAsync(string instance)
            => _starts.WaitAsync(instance);

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            var before = _before.GetValueOrDefault(run.Step.Name);
            var ends = _steps.GetValueOrDefault(run.Step.Name);

            _starts.Made(run.Spelling);

            if (before is not null)
            {
                await before(run);
            }

            return ends is not null ? await ends(run) : Green;
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    /// <summary>A held step's end, in the test's hand: every visit of the step waits on the one gate.</summary>
    private sealed class Held(StepStarts.Gate<FlowStepResult> gate)
    {
        /// <summary>Ends the step done.</summary>
        public void Done() => _ = gate.TrySetResult(Green);

        /// <summary>Ends the step failed, with its code and why.</summary>
        public void Fail() => _ = gate.TrySetResult(Red);
    }

    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => false;
    }
}
