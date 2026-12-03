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
    /// A work item whose group is opened again - by a retry, by a resume of a failure that stopped the run, by one after a
    /// crash right after that retry was recorded, or by a redirect - is the same item: what it changed holds what its
    /// first agent folded, and what that agent still holds - or, sent back by a redirect, what its deletion folded - though
    /// its second changed something else, with nothing in doubt and all of it known to be its own.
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
                OrchestrationKit.Write(worktree, run.Instance == "items[0].make" ? "a.txt" : "b.txt", "changed\n");
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("fold", async run =>
            {
                var folded = await new ItemSteps(kit).Folding().RunAsync(run, Token);

                if (run.Instance == "items[0].fold")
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

            // The retry the resume makes is written, and the process ends there on the disk; in memory the session goes on to the
            // run's end, asking for the retry's visit and the check as the next session does.
            using (var cut = Records())
            {
                var cutting = new CrashingRecords(cut, _ => false, picksStep: (instance, _) => settling && instance == "items");
                using var none = new SessionSteps(new Runner(), Token);
                var second = TestAdvice.Coordinator(definition, none, new RunnerFacts(), new JumpingClock(), records: cutting, place: place, resume: ResumeOf(kit.Harness, kit.Layout, definition));
                settling = true;
                _ = await none.EndedAsync(second, "items+2[0].make", "items+2[0].fold", "items+2[0].verify", "check");
                Assert.True(cutting.Ended);
            }

            Assert.True(kit.Harness.OrchestrationStore.ReadFlow(kit.Layout)!.Steps.Single(step => step.Instance == "items").Retried);
        }

        if (how is "resume" or "crash")
        {
            using var records = Records();
            end = await counting.EndedAsync(Over(records, resumes: true), "items+2[0].make", "items+2[0].fold", "items+2[0].verify", "check");
        }

        Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary}: {string.Join("; ", end.OpenQuestions.Select(question => question.Problem))}");

        var flow = kit.Harness.OrchestrationStore.ReadFlow(kit.Layout)!;
        Assert.Equal(("items", "items[0]"), (Step(flow, "items+2").InPlaceOf, Step(flow, "items+2[0]").CarriesOn));

        Assert.Equal(2, asked.Count);
        Assert.All(asked, changes => Assert.Equal(("items[0]", 0), (changes.Item, changes.Doubts.Count)));
        Assert.Equal(["a.txt", "docs/x.md"], asked[0].Files.Select(file => file.Path));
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
                ("items[0]", null, "items[0]", true),
                ("items[1]", null, "items[1]", true),
                ("items[2]", null, "items[2]", false),
                ("items[3]", null, "items[2]", false),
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
    }

    /// <summary>
    /// A handler's and a recovery's group raised anew is new work: its items are their own, though of the same value. One
    /// raised again for the ending it was raised for - a retry of it - carries on the items of the visit that failed, also
    /// where a session ends between the failure and the retry, and the next resumes the run from its records.
    /// </summary>
    /// <param name="raised">Whether an ending's handler raises it, or the recovery is taken.</param>
    /// <param name="resumed">Whether the run is stopped by the failure and the retry made by a session that resumes it.</param>
    [Theory]
    [InlineData("handler", false)]
    [InlineData("recovery", false)]
    [InlineData("handler", true)]
    [InlineData("recovery", true)]
    public async Task ItemsOfARaiseMadeAgain_CarryOnThoseOfTheOneThatFailed_AndThoseOfANewOneDoNot(string raised, bool resumed)
    {
        using var temp = new TempDirectory();
        var group = raised == "handler" ? "fix" : "recover";
        var policy = resumed ? "stop" : "pause";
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
                    onFailure: {{policy}}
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
                  onFailure: {{policy}}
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

            Assert.Equal(resumed ? FlowRunStatus.Failed : FlowRunStatus.Paused, end.Status);

            if (!resumed)
            {
                Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", out _));
                end = await counting.EndedAsync(coordinator, again);
            }
        }

        if (resumed)
        {
            // The failure stopped the run: the retry is made by a session that resumes it from the records alone.
            using var records = Records();
            end = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition)), again);
        }

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var items = FlowItems.Of(flow);

        Assert.Equal((null, group, $"{group}+3"), (Step(flow, group).InPlaceOf, Step(flow, $"{group}+2").InPlaceOf, Step(flow, $"{group}+3").InPlaceOf));
        Assert.Equal(
            [
                ($"{group}.remedies[0]", null, $"{group}.remedies[0]"),
                ($"{group}+2.remedies[0]", $"{group}.remedies[0]", $"{group}.remedies[0]"),
                ($"{group}+3.remedies[0]", null, $"{group}+3.remedies[0]"),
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
            => new(visit, "fix", true, state, 1, FlowInstanceId.VisitOf(visit), [], [], RaisedBy: by, RaisedByAttempt: attempt);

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
            new($"{visit}#{round}", "phase", true, "Done", 1, FlowInstanceId.VisitOf(visit), [], [], Iteration: round),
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
        var places = new FlowPlaces(Found(
            new("phase"), new("phase.items"), new("phase.items[0]"), new("phase.items+2") { InPlaceOf = "phase.items" }, new("phase.items+2[0]"),
            new("phase+2") { InPlaceOf = "phase" }, new("phase+2.items")));

        Assert.Equal((true, "phase.items+2[0]"), (places.ItemsBefore("phase+2.items").Told, Assert.Single(places.ItemsBefore("phase+2.items").Ids)));

        // A visit the engine says took no place stands as any other does: its own place is no place taken, so what opens after
        // it is told to take the place of it and of the one that stood before it alike.
        var ownPlace = new FlowPlaces(Found(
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
        static FlowEarlier Before(string visit, params FlowItemStep[] groups) => new FlowPlaces(Found(groups)).ItemsBefore(visit);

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

        Assert.Equal(["aaa"], FoldLedger.CommitsOf(ledger, step => step is "items[0].fold" or "items+2[0].fold"));
        Assert.Equal(["aaa", "bbb"], FoldLedger.CommitsOf(ledger, _ => true));
        Assert.Empty(FoldLedger.CommitsOf(ledger, step => step == "items+2[0].fold"));
        Assert.Empty(FoldLedger.CommitsOf(null, _ => true));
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
            .On("closing", run => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Checked(run.Instance == "items[0].closing" ? "c-first" : "c-again"))))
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
                + "0 neighbour(s) measured, 0 unmeasured, sent back 0 time(s))",
                coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal(("items", "items[0]"), (Step(flow, "items+2").InPlaceOf, Step(flow, "items+2[0]").CarriesOn));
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

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var items = FlowItems.Of(flow);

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
            Assert.True(first.TryAnswer(asked.Id, "retry", out var problem), problem ?? "taken");
            slow.Done();
            Assert.Equal(FlowRunStatus.Failed, (await counting.Ended(session)).Status);
            var placeholder = first.Instances["items+2"];

            Assert.Equal((FlowInstanceState.NotRun, "items", "the run ended before it"), (placeholder.State, placeholder.InPlaceOf, placeholder.NotRunBecause));
        }

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            using var resumed = new SessionSteps(new Runner().On("plan", _ => Task.FromResult(Planned(Item("one", "1")))), Token);
            var second = TestAdvice.Coordinator(definition, resumed, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition));

            // The failure that ended the run is given a new attempt, beside the group's visit drawn in place of the failed one.
            var end = await resumed.EndedAsync(second, "broke", "items+2[0].work");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(("items", 2, FlowInstanceState.Done), (second.Instances["items+2"].InPlaceOf, second.Instances["items+2"].Visit, second.Instances["items+2"].State));
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var items = FlowItems.Of(flow);

        Assert.Equal(("items", "items[0]"), (Step(flow, "items+2").InPlaceOf, Step(flow, "items+2[0]").CarriesOn));
        Assert.Equal(("items[0]", "items[0]"), (items.ItemOf("items+2[0].work"), items.OwnerNamed("items+2[0]")));
    }

    /// <summary>
    /// A recovery an earlier release recorded - naming no attempt of its source - that failed and is taken again at a
    /// resume takes a place that cannot be told: its items may be the failed visit's, one item with them whose owner is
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
              onFailure: stop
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

        // The recovery's visit fails, and its failure ends the run.
        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var end = await counting.EndedAsync(TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records), "plan", "build", "recover.remedies[0].work", "recover.fixed");

            Assert.Equal(FlowRunStatus.Failed, end.Status);
        }

        // An earlier release named no attempt on a recovery's record, and said neither whose place a visit took nor whose
        // work item an item carries on: the failed visit is read back as that release wrote it.
        Assert.True(EarlierRelease.Steps(layout) > 0, "the record held nothing an earlier release did not write");
        var stripped = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal(("build", null, nameof(FlowInstanceState.Failed)), (Step(stripped, "recover").RaisedBy, Step(stripped, "recover").RaisedByAttempt, Step(stripped, "recover").State));

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            // The visit taken again and the build it mends, then the visit a new failure raises with the build that passes: each
            // build a new visit, as each raise is.
            var end = await counting.EndedAsync(
                TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: records, resume: ResumeOf(harness, layout, definition)),
                "recover+2.remedies[0].work", "recover+2.fixed", "build+2", "recover+3.remedies[0].work", "recover+3.fixed", "build+3");

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var items = FlowItems.Of(flow);

        // The earlier release's visit is read back without an attempt; the visit taken again names its source's.
        Assert.Equal((null, 1), (Step(flow, "recover").RaisedByAttempt, Step(flow, "recover+2").RaisedByAttempt));
        Assert.Equal((null, "recover+3"), (Step(flow, "recover+2").InPlaceOf, Step(flow, "recover+3").InPlaceOf));
        Assert.Null(Step(flow, "recover+2.remedies[0]").CarriesOn);
        Assert.Equal(("recover.remedies[0]", null), (items.ItemOf("recover+2.remedies[0]"), items.OwnerNamed("recover+2.remedies[0]")));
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

        return harness.OrchestrationStore.ReadFlow(layout)!;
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

        return harness.OrchestrationStore.ReadFlow(layout)!;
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
        => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition);

    private static FlowStepResult Green => FlowStepResult.Ended(passed: true, HarnessExit.Success);

    private static FlowStepResult Red => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)");

    private static FlowStepResult Planned(params JsonObject[] items)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray([.. items.Select(item => item.DeepClone())]) });

    private static JsonObject Item(string name, string value) => new() { ["name"] = name, ["value"] = value };

    private static JsonObject With(string name, string value, JsonObject[] parts)
        => new() { ["name"] = name, ["value"] = value, ["parts"] = new JsonArray([.. parts.Select(part => part.DeepClone())]) };

    private static FlowStepRecord Step(FlowFile flow, string instance) => flow.Steps.Single(step => step.Instance == instance);

    /// <summary>Each item's own record of <paramref name="flow"/>, in the order the run made them.</summary>
    private static IEnumerable<FlowStepRecord> ItemsOf(FlowFile flow)
        => flow.Steps.Where(step => step.Group && FlowInstanceId.ItemOrNone(step.Instance) == step.Instance);

    private static FlowStepRecord Loop(string instance)
        => new(instance, FlowInstanceId.PathOf(instance), true, "Done", 1, FlowInstanceId.VisitOf(instance), [], []);

    /// <summary>A loop's visit retried, as every build writes one: failed, and saying its next visit the schedule draws in its place.</summary>
    private static FlowStepRecord Retried(string instance)
        => Loop(instance) with { State = nameof(FlowInstanceState.Failed), Retried = true };

    private static FlowStepRecord Of(string instance, JsonObject item)
        => new(instance, FlowInstanceId.PathOf(instance), true, "Done", 1, 1, [], [], Item: item, Index: 0);

    private static FlowStepRecord Worked(string item)
        => new($"{item}.work", FlowInstanceId.PathOf($"{item}.work"), false, "Done", 1, 1, [], [], Type: "orient", StartedAt: DateTimeOffset.UnixEpoch);

    private static Func<string, FlowItemStep?> Found(params FlowItemStep[] groups)
        => groups.ToDictionary(group => group.Instance, StringComparer.Ordinal).GetValueOrDefault;

    private static FlowFile Flow(IReadOnlyList<FlowStepRecord> steps)
        => new(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, steps, [], DateTimeOffset.UnixEpoch);

    /// <summary>A runner that ends each step as its test says, green where it says nothing, and holds open the steps a test holds.</summary>
    private sealed class Runner : IFlowStepRunner
    {
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _steps = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, Task>> _before = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource> _starts = new(StringComparer.Ordinal);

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
            var gate = new TaskCompletionSource<FlowStepResult>();
            _steps[step] = _ => gate.Task;
            return new Held(gate);
        }

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/>, ended by the test's own token and by nothing else.</summary>
        /// <param name="instance">The instance's id.</param>
        public Task StartedAsync(string instance)
            => StartOf(instance).Task.WaitAsync(Token);

        private TaskCompletionSource StartOf(string instance)
        {
            lock (_starts)
            {
                if (!_starts.TryGetValue(instance, out var started))
                {
                    started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _starts.Add(instance, started);
                }

                return started;
            }
        }

        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            StartOf(run.Instance).TrySetResult();

            if (_before.TryGetValue(run.Step.Name, out var before))
            {
                await before(run);
            }

            return _steps.TryGetValue(run.Step.Name, out var ends) ? await ends(run) : Green;
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    /// <summary>A held step's end, in the test's hand: every visit of the step waits on the one gate.</summary>
    private sealed class Held(TaskCompletionSource<FlowStepResult> gate)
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
