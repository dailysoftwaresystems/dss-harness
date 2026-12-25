using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using FakeRunner = DssHarness.Tests.FlowPlanUpdateTests.FakeRunner;
using RunnerFacts = DssHarness.Tests.FlowPlanUpdateTests.RunnerFacts;

namespace DssHarness.Tests;

/// <summary>
/// What a run's files say of each other wherever a write of one lands and a write of another does not - the process ended
/// between the two, the disk refused one once, or for good - and what the session that takes the run up makes of it: nothing
/// a person said, an agent was paid for or a gate is to run is lost, and nothing is decided or asked twice.
/// </summary>
public sealed class FlowWriteOrderTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The entry a resume leaves under a key of the run's affected tests is the one the run kept last there, whole, by its own
    /// order and never by the clock, whose seconds two entries may share: a leg owed a choice stays owed however often it is
    /// taken up, an older entry on the disk makes place, a later one - another step's - stands, and one a skipped step
    /// took out is gone, but one kept after that. Red where a kept entry is joined as a later visit's choice, which owes its
    /// legs nothing and has the gate run fewer tests in silence; and where the one kept last is told by its second
    /// (FlowResume.TakeUpTheKeeping).
    /// </summary>
    /// <param name="disk">Where in the run's order the record's entry was kept, by <c>two</c>; 0 for none there.</param>
    /// <param name="own">Where the entry a step's own record says it keeps was kept, by <c>one</c>; 0 for none.</param>
    /// <param name="takenOut">Where a skipped step's own record says it took the key's entry out; 0 for none.</param>
    /// <param name="stands">Where what stands was kept; 0 for nothing.</param>
    [Theory]
    [InlineData(0, 5, 0, 5)]
    [InlineData(5, 5, 0, 5)]
    [InlineData(4, 5, 0, 5)]
    [InlineData(6, 5, 0, 6)]
    [InlineData(5, 0, 6, 0)]
    [InlineData(0, 5, 6, 0)]
    [InlineData(5, 0, 4, 5)]
    [InlineData(4, 6, 5, 6)]
    public void WhatAResumeFindsUnderAKeyOfTheAffectedTests_IsWhatTheRunDidLastThere_Whole(int disk, int own, int takenOut, int stands)
    {
        using var temp = new TempDirectory();
        var (harness, layout, records) = Records(temp);

        using (records)
        {
            ((IFlowRecords)records).Write(FlowChangeKind.SessionBegan, Snapshot([StepOf("one", FlowInstanceState.Done), StepOf("two", FlowInstanceState.Done), StepOf("gone", FlowInstanceState.Skipped)]));
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        flow = flow with
        {
            Steps =
            [
                flow.Steps[0] with { Keeping = own == 0 ? null : [Kept("one", own)] },
                flow.Steps[1],
                flow.Steps[2] with { TookOut = takenOut == 0 ? null : new FlowTookOut("kept", takenOut) },
            ],
        };
        var affected = FlowAffectedTestsFile.Begun("r1") with { Entries = disk == 0 ? [] : [Kept("two", disk)] };

        var (once, without, changed) = FlowResume.TakeUpTheKeeping(affected, flow);
        var (twice, _, again) = FlowResume.TakeUpTheKeeping(once, flow);

        Assert.Equal(disk != stands, changed);
        Assert.False(again);
        Assert.All(without.Steps, step => Assert.Null(step.Keeping));

        foreach (var taken in new[] { once, twice })
        {
            if (stands == 0)
            {
                Assert.Empty(taken.Entries);
                continue;
            }

            var entry = Assert.Single(taken.Entries);
            Assert.Equal((stands, own == stands && disk != stands ? "one" : "two", true), (entry.KeptIn, entry.By, entry.Legs!.Single(leg => leg.Leg == "b").Owed));
        }
    }

    /// <summary>
    /// A step whose kept tests no write of the run's record of them held goes on saying them in its own record once another
    /// step kept over them, until a write is whole: the process may end before that other step's record says the later. Red
    /// where only the last to keep under a key says what stands there (FlowRunRecords.KeepingOf).
    /// </summary>
    [Fact]
    public void AStepsKeptTests_AreSaidByItsRecord_ThoughAnotherStepKeptOverThem_UntilTheDiskHoldsThem()
    {
        using var temp = new TempDirectory();
        var refused = new Refused(new HarnessFactory().FileSystem, OrchestratorLayout.AffectedTestsFileName);
        var (harness, layout, records) = Records(temp, refused);
        refused.On = true;

        using (records)
        {
            IFlowRecords told = records;
            Assert.Same(refused.Why, Assert.Throws<IOException>(() => told.AffectedTests(OrchestrationKit.Spelt, [Kept("one", 1)], false, [])));
            Assert.Same(refused.Why, Assert.Throws<IOException>(() => told.AffectedTests(OrchestrationKit.Spelt, [Kept("two", 2)], false, [])));

            told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Done)]), "one", "Running", "Done");
            Assert.Equal(1, Assert.Single(Own(harness, layout, "one").Keeping!).KeptIn);

            refused.On = false;
            told.WriteOwed();
            told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Done) with { Attempt = 2 }]), "one", "Done", "Done");
            Assert.Null(Own(harness, layout, "one").Keeping);
        }
    }

    /// <summary>
    /// The entry a skipped step takes out of the run's affected tests is gone for the session that takes the run up though no
    /// write of the record without it was whole: the skip's own record says what it took out. Red where nothing says it: the
    /// gate runs the units of an item a person left out (FlowStepRecord.TookOut).
    /// </summary>
    [Fact]
    public async Task WhatASkipTookOutOfTheAffectedTests_ThatNoWriteHeld_IsTakenOutAgainByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: test
                filter: [Alpha]
                affected: 'kept'
              - name: gone
                type: test
                dependsOn: [first]
                when: 'false'
                filter: [Gamma]
                affected: 'kept'
            """);
        var refused = new Refused(new HarnessFactory().FileSystem, OrchestratorLayout.AffectedTestsFileName, "\"drop\"") { On = true };
        var (harness, layout, records) = Records(temp, refused, definition);

        using (records)
        {
            var met = await Assert.ThrowsAnyAsync<Exception>(async () => await TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), records: records).EndsAsync(Token));
            Assert.Contains(refused.Why, KnownCauses.EachKept(met));
        }

        Assert.Equal("kept", Assert.Single(Entries()).Key);
        Assert.Equal((nameof(FlowInstanceState.Skipped), "kept"), (Own(harness, layout, "gone").State, Own(harness, layout, "gone").TookOut?.Key));

        for (var resume = 1; resume <= 2; resume++)
        {
            Assert.Empty(new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!).AffectedTests!);
            Assert.Empty(Entries());
        }

        IReadOnlyList<FlowAffectedTests> Entries()
            => harness.OrchestrationStore.ReadAffectedTests(layout, FlowItems.Of(harness.OrchestrationStore.ReadFlow(layout)!))!.Entries;
    }

    /// <summary>
    /// The record that follows the state - the visit that decided a rerun, whose redirect the state holds - is written
    /// whichever of the change's other files the disk refuses after the state: the issues it lists, the next round's, the
    /// event that tells of it. Red where one of them ends the write first: the record is left behind, owed by nothing
    /// (FlowRunRecords, IFlowRecords.Write).
    /// </summary>
    /// <param name="file">The file refused.</param>
    /// <param name="words">What the write refused writes.</param>
    [Theory]
    [InlineData(OrchestratorLayout.PreExistingIssuesFileName, "pe-1")]
    [InlineData(OrchestratorLayout.NextRoundFileName, "nx-1")]
    [InlineData(OrchestratorLayout.EventsFileName, "sent back")]
    public void TheRecordThatFollowsTheState_IsWritten_WhateverTheDiskRefusesAfterTheState(string file, string words)
    {
        using var temp = new TempDirectory();
        var refused = new Refused(new HarnessFactory().FileSystem, file, words) { On = true };
        var (harness, layout, records) = Records(temp, refused);
        var mend = Visit("mend");

        using (records)
        {
            IFlowRecords told = records;
            told.Write(FlowChangeKind.Step, Snapshot([mend]), "mend", "Running", "Done");

            var decided = Snapshot([mend with { Reruns = ["one"] }]) with
            {
                Redirects = [new FlowRedirectRecord("mend", "one", ["one"], SentBack: "one")],
                Issues = [new PreExistingIssue("pe-1", "a broken test", "it fails on the base commit", ["tests/a.c"], new PreExistingProof("ran", "abc123", Command: "make test", Output: "1 failed"), "in no step's way", "triage", At)],
                NextRound = [new FlowNextIssue("nx-1", "a hole", "what it is", ["src/a.c"], ["src/a.c"], "mend it", [], "triage", At)],
            };

            Assert.Same(refused.Why, Assert.Throws<IOException>(() => told.Write(FlowChangeKind.Step, decided, "mend", "Done", "Done", detail: "sent back")));
        }

        Assert.Equal("one", Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!).SentBack);
        Assert.Equal(["one"], Own(harness, layout, "mend").Reruns);
    }

    /// <summary>
    /// The state never names, in a redirect, a question the disk holds nowhere: where the write of the questions that raised
    /// it was refused, the handler's own record holds the question before the state is written, saying no rerun the state does
    /// not hold; and where that record is refused too, the state is not written. Red where the state goes first: the process
    /// ended there leaves a redirect that waits on nothing (FlowRunRecords.HoldWhatTheyAsk).
    /// </summary>
    /// <param name="recordToo">Whether the handler's own record is refused too.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuestionARedirectAsks_ThatNoWriteHeld_IsInItsHandlersRecordBeforeTheStateNamesIt(bool recordToo)
    {
        using var temp = new TempDirectory();
        var questions = new Refused(new HarnessFactory().FileSystem, OrchestratorLayout.QuestionsFileName);
        var steps = new Refused(questions, OrchestratorLayout.StepRecordFileName, "\"q1\"") { On = recordToo };
        var (harness, layout, records) = Records(temp, steps);
        questions.On = true;
        var mend = Visit("mend");
        string? before = null;

        using (records)
        {
            IFlowRecords told = records;
            told.Write(FlowChangeKind.Step, Snapshot([mend]), "mend", "Running", "Done");
            Assert.Same(questions.Why, Assert.Throws<IOException>(() => told.Question([Asked("q1", "mend")], null)));

            var asks = Snapshot([mend with { Question = "q1", Reruns = ["one"] }]) with { Redirects = [new FlowRedirectRecord("mend", "one", ["one"], "q1", "one")] };
            steps.Coming = path => before ??= Path.GetFileName(path) == "flow.json" ? $"{Own(harness, layout, "mend").Asking?.Id}, {Own(harness, layout, "mend").Reruns!.Count} rerun(s)" : null;

            if (recordToo)
            {
                Assert.Contains(steps.Why, KnownCauses.EachKept(Assert.ThrowsAny<Exception>(() => told.Write(FlowChangeKind.Step, asks, "mend", "Done", "Done"))));
                Assert.True(harness.OrchestrationStore.ReadFlow(layout)!.Redirects is null or []);
                return;
            }

            told.Write(FlowChangeKind.Step, asks, "mend", "Done", "Done");
        }

        Assert.Equal("q1, 0 rerun(s)", before);
        Assert.Equal("q1", Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!).Question);
        Assert.Equal("q1", Own(harness, layout, "mend").Asking!.Id);
        Assert.Equal(["one"], Own(harness, layout, "mend").Reruns);
    }

    /// <summary>
    /// A redirect that asks again, its new question refused by the disk, is said by the state asking the question before,
    /// which the disk holds answered - so the resume carries that answer out and asks again - and the new one once the disk
    /// holds it. Red where the state names the question the disk lacks (FlowRunRecords.RedirectsOf).
    /// </summary>
    [Fact]
    public void ARedirectThatAsksAgain_IsSaidAskingTheQuestionBefore_UntilTheNewOneIsOnTheDisk()
    {
        using var temp = new TempDirectory();
        var refused = new Refused(new HarnessFactory().FileSystem, OrchestratorLayout.QuestionsFileName, "\"q2\"") { On = true };
        var (harness, layout, records) = Records(temp, refused);
        var first = Asked("q1", "back");
        var owed = new FlowRedirectRecord("back", "one", ["one"], "q1");

        using (records)
        {
            IFlowRecords told = records;
            told.Question([first], null);
            told.Write(FlowChangeKind.Step, Snapshot([StepOf("back", FlowInstanceState.Done) with { Question = "q1" }]) with { Redirects = [owed] }, "back", "Running", "Done");
            first = first with { State = "answered", Answers = [new FlowAnswerRecord("retry", At, null, new FlowAnswerBy("person"))] };
            told.Question([first], null);
            Assert.Same(refused.Why, Assert.Throws<IOException>(() => told.Question([first, Asked("q2", "back")], null)));

            var again = Snapshot([StepOf("back", FlowInstanceState.Done) with { Question = "q2" }]) with { Redirects = [owed with { Question = "q2" }] };
            told.Write(FlowChangeKind.Step, again, "back", "Done", "Done");
            Assert.Equal("q1", Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!).Question);

            refused.On = false;
            told.WriteOwed();
            told.Write(FlowChangeKind.Answer, again);
            Assert.Equal("q2", Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!).Question);
        }
    }

    /// <summary>
    /// A redirect whose record names a question the run's records hold nowhere asks again before it goes, in the session that
    /// takes the run up, and its answer decides it: the agent it would leave open is never left unasked. Red where the
    /// redirect is made as one that asks nothing (FlowCoordinator.AskAgainWhatNoRecordHolds).
    /// </summary>
    [Fact]
    public async Task ARedirectWhoseQuestionNoRecordHolds_AsksAgainInTheSessionThatTakesTheRunUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse(SentBackOverAnAgent(1));
        var (harness, layout, records) = Records(temp, definition: definition);
        var runner = new FakeRunner().On("side1", Red);

        using (records)
        {
            await AskingAsync(TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records));
        }

        var named = Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!).Question;
        Assert.Equal(named, harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions[^1].Id);
        File.Delete(layout.QuestionsFile);
        new OrchestrationStore(harness.FileSystem, harness.Output).WriteFlowQuestions(layout, new FlowQuestionsFile(1, "r1", At, [], null));

        var (_, _, again) = Records(temp, definition: definition);

        using (again)
        {
            var resumed = Resumed(definition, again, harness, layout);
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            var asked = Assert.Single(resumed.OpenQuestions);
            Assert.Equal(("openAgents", (string?)null), (asked.Kind, resumed.Instances["make"].LeftBy));
            Assert.Equal(asked.Id, Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!).Question);
            Assert.True(resumed.TryAnswer(asked.Id, "no", null, out var problem), problem);
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
            Assert.Null(resumed.Instances["make"].LeftBy);
        }
    }

    /// <summary>
    /// A resumed session's first write of the plan updates that the disk refuses holds back the record of a visit whose entry
    /// the disk lacks, and of none whose entry it holds: that step's record is written as ever. Red where every entry is taken
    /// for one the disk refused (FlowRunRecords.UpdatesLeft).
    /// </summary>
    [Fact]
    public void AResumedSessionsFirstRefusedWriteOfTheUpdates_HoldsBackTheNewEntrysVisitAlone()
    {
        using var temp = new TempDirectory();
        var first = new FlowUpdateEntry("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.UnderWay, At, Amendment: "the first change", Through: "front-end", Step: "one");
        var second = new FlowUpdateEntry("u2", FlowUpdateCauses.Amendment, FlowUpdateStates.UnderWay, At, Amendment: "the second change", Through: "front-end");
        var one = StepOf("one", FlowInstanceState.Running) with { RaisedByUpdate = "u1" };
        var (harness, layout, records) = Records(temp);

        using (records)
        {
            IFlowRecords told = records;
            told.Updates(new FlowUpdatesFile(1, "r1", At, [first]));
            told.Write(FlowChangeKind.Step, Snapshot([one]), "one", null, "Running");
        }

        var refused = new Refused(harness.FileSystem, OrchestratorLayout.UpdatesFileName) { On = true };
        var (_, _, again) = Records(temp, refused);

        using (again)
        {
            IFlowRecords told = again;
            Assert.Same(refused.Why, Assert.Throws<IOException>(() => told.Updates(new FlowUpdatesFile(1, "r1", At, [first with { State = FlowUpdateStates.Done }, second]))));

            told.Write(FlowChangeKind.Step, Snapshot([one with { State = FlowInstanceState.Done }]), "one", "Running", "Done");
            Assert.Equal(nameof(FlowInstanceState.Done), Own(harness, layout, "one").State);

            var raised = Snapshot([one with { State = FlowInstanceState.Done }, StepOf("two", FlowInstanceState.NotStarted) with { RaisedByUpdate = "u2" }]);
            Assert.Same(refused.Why, Assert.Throws<IOException>(() => told.Write(FlowChangeKind.Step, raised, "two", null, "NotStarted")));
        }
    }

    /// <summary>
    /// An answer handed over between two drives whose write the disk refuses - taken, or refused as none the question takes -
    /// is never answered recorded while the disk holds nothing of it, so it stays in the inbox, and is once the write made
    /// again is whole, the engine's next drive carrying out one taken (FlowCoordinator.WholeChange); and the next session, whose inbox still holds it, answers it recorded and takes it no more. Red where
    /// the engine answers by what it holds in memory alone (FlowCoordinator.WriteWhatIsOwed, asked of an answer).
    /// </summary>
    /// <param name="answer">The answer: one the question takes, or none of its.</param>
    [Theory]
    [InlineData("go")]
    [InlineData("nowhere")]
    public async Task AnAnswerWhoseWriteWasRefused_IsNeverAnsweredRecorded_AndIsTakenOnce(string answer)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: holding
                type: pause
                question: what now?
                options: [stay, go]
              - name: after
                type: orient
                dependsOn: [holding]
            """);
        var refused = new Refused(new HarnessFactory().FileSystem, OrchestratorLayout.QuestionsFileName, "\"e1\"") { On = true };
        var (harness, layout, records) = Records(temp, refused, definition);
        string asked;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), records: records);
            _ = await coordinator.EndsAsync(Token);
            asked = coordinator.OpenQuestions.Single().Id;

            for (var attempt = 1; attempt <= 2; attempt++)
            {
                Assert.Contains(refused.Why, KnownCauses.EachKept(Assert.ThrowsAny<Exception>(() => Handed(coordinator))));
                Assert.Equal(0, Held());
            }

            refused.On = false;
            Assert.Equal(FlowHandedOver.RecordedAlready, Handed(coordinator));
            Assert.Equal(1, Held());

            // And the same engine's next drive goes on by it: one taken is carried out, one refused leaves the question open.
            Assert.Equal(answer == "go" ? FlowRunStatus.Done : FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        var (_, _, again) = Records(temp, definition: definition);

        using (again)
        {
            Assert.Equal(FlowHandedOver.RecordedAlready, Handed(Resumed(definition, again, harness, layout)));
            Assert.Equal(1, Held());
        }

        FlowHandedOver Handed(FlowCoordinator coordinator) => coordinator.AnswerHandedOver(asked, answer, null, out _, inbox: "e1");

        // How often the disk holds the entry: with the question's answers, or among those refused.
        int Held()
        {
            var held = harness.OrchestrationStore.ReadFlowQuestions(layout)!;
            return held.Questions.SelectMany(question => question.Answers).Count(given => given.By?.Inbox == "e1") + (held.Refused ?? []).Count(given => given.Inbox == "e1");
        }
    }

    /// <summary>
    /// A record written while the state is owed is asked whether its step owes a redirect at the cost of one look, however
    /// many redirects the last state holds. Red where each record looks through them all (FlowRunRecords.SaysMoreOfARedirect).
    /// </summary>
    [Fact]
    public void ARecordWrittenAsTheStateIsOwed_CostsTheSame_HoweverManyRedirectsAreOwed()
        => _ = LinearWork.Grows(
            count =>
            {
                using var temp = new TempDirectory();
                var refused = new Refused(new HarnessFactory().FileSystem, "flow.json");
                var (_, _, records) = Records(temp, refused);
                var steps = RecordEntries<FlowSnapshotStep>.Over(Enumerable.Range(1, count).SelectMany(at => new[] { StepOf($"back{at}", FlowInstanceState.Done), StepOf($"side{at}", FlowInstanceState.Running) }));
                var owing = Snapshot(steps) with { Redirects = FlowRedirectRecord.Held([.. Enumerable.Range(1, count).Select(at => new FlowRedirectRecord($"back{at}", "one", ["one"]))]) };

                using (records)
                {
                    IFlowRecords told = records;
                    told.Write(FlowChangeKind.SessionBegan, owing);
                    refused.On = true;
                    var without = owing with { Redirects = FlowRedirectRecord.Held(owing.Redirects).Without(FlowRedirectRecord.IdOf(count)) };
                    Assert.Same(refused.Why, Assert.Throws<IOException>(() => told.Write(FlowChangeKind.Answer, without)));

                    return DssHarness.Core.Work.Counted(() =>
                    {
                        for (var at = 1; at <= count; at++)
                        {
                            _ = Assert.ThrowsAny<Exception>(() => told.Write(FlowChangeKind.Step, without, $"side{at}", "Running", "Running"));
                        }
                    });
                }
            },
            4,
            "the records written as the state is owed");

    /// <summary>
    /// k redirects decided one after another, each owed as the next is decided, are each said once in the log of the run's steps,
    /// in the line of what its deciding changed, and by the run's facts never, in work linear in k. Red where a change says every
    /// redirect owed again (FlowRedirectsTurn.Since), or where what one resets is named anew at each (FlowCoordinator.RecordOf).
    /// </summary>
    [Fact]
    public async Task RedirectsDecidedOneByOne_AreEachSaidOnce_InWorkLinearInThem()
    {
        var opened = new List<IDisposable>();

        try
        {
            _ = await LinearWork.HoldsMadeAsync(
                async size =>
                {
                    var temp = new TempDirectory();
                    opened.Add(temp);
                    var definition = Parse(SentBackOverAnAgent(size) + "  - name: after\n    type: orient\n    dependsOn: [make]\n");
                    var (harness, layout, records) = Records(temp, definition: definition);
                    opened.Add(records);
                    var runner = new FakeRunner();

                    for (var side = 1; side <= size; side++)
                    {
                        _ = runner.On($"side{side}", Red);
                    }

                    // Each asking of the advisor ends on the loop's own turn, so no pass is made for its advice alone at one size and not at another.
                    var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records, startAsking: asking => asking());
                    Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
                    Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var problem), problem);

                    return async () =>
                    {
                        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

                        _ = DssHarness.Core.Work.Uncounted(() =>
                        {
                            // The session holds the log open: read beside it.
                            using var log = new StreamReader(new FileStream(layout.StepsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                            var turns = log.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!["redirects"]).OfType<JsonNode>().ToList();
                            Assert.Equal(Enumerable.Range(1, size), turns.SelectMany(turn => turn["decided"]?.AsArray() ?? []).Select(redirect => (int)redirect!["n"]!));
                            Assert.All(turns, turn => Assert.True(turn["settled"] is null && turn["asks"] is null));
                            Assert.DoesNotContain("redirects", File.ReadAllText(layout.FlowFile), StringComparison.Ordinal);
                            var owed = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects!;
                            Assert.Equal(size, owed.Count);
                            Assert.All(owed, redirect => Assert.Equal(["make", "after"], redirect.Steps));
                            return true;
                        });
                    };
                },

                // Up to nine of them, so every name is of one length: what is counted of a text is its characters.
                3,
                operations: true);
        }
        finally
        {
            opened.Reverse();
            opened.ForEach(one => one.Dispose());
        }
    }

    /// <summary>
    /// Redirects whose question each was asked again, the process ended before the state named the new one, are read back
    /// beside those questions at a look each. Red where the question each asked is looked for through every question
    /// (FlowCoordinator, the replay's questions asked that no redirect names).
    /// </summary>
    [Fact]
    public async Task RedirectsAskedAgainBeforeTheStateNamedIt_CostALookEach_ToReadBack()
    {
        const int Size = 3;
        var readBack = new Dictionary<int, long>();

        foreach (var owed in new[] { Size, 2 * Size, 3 * Size })
        {
            using var temp = new TempDirectory();

            // One side past the most that fail, so each size has a side after its last that does.
            var definition = Parse(SentBackOverAnAgent(3 * Size + 1));
            var (harness, layout, records) = Records(temp, definition: definition);
            var runner = new FakeRunner();
            IReadOnlyList<FlowRedirectRecord> asked;

            for (var side = 1; side <= owed; side++)
            {
                _ = runner.On($"side{side}", Red);
            }

            using (records)
            {
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);
                await AskingAsync(coordinator);
                asked = harness.OrchestrationStore.ReadFlow(layout)!.Redirects!;

                foreach (var question in coordinator.OpenQuestions.ToList())
                {
                    Assert.True(coordinator.TryAnswer(question.Id, "yes", null, out var problem), problem);
                }

                Assert.Equal(owed, coordinator.OpenQuestions.Count);
            }

            harness.OrchestrationStore.WriteFlow(layout, harness.OrchestrationStore.ReadFlow(layout)! with { Redirects = asked });
            var (_, _, again) = Records(temp, definition: definition);

            using (again)
            {
                FlowCoordinator? resumed = null;
                readBack[owed] = DssHarness.Core.Work.Counted(() => { resumed = Resumed(definition, again, harness, layout); }, operations: true);
                Assert.Equal(owed, resumed!.OpenQuestions.Count);
            }
        }

        _ = LinearWork.Grows(owed => readBack[owed], Size, "the resume that reads the redirects back beside the question each asked again");
    }

    private static FlowStepResult Red => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red");

    /// <summary>Drives a run of <see cref="SentBackOverAnAgent"/> until each redirect it owes asks: its first group done, the pause answered.</summary>
    private static async Task AskingAsync(FlowCoordinator coordinator)
    {
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var problem), problem);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
    }

    /// <summary>A flow whose first group leaves an agent open, and whose steps <c>side1</c> on, one after another, each send the run back to it where they fail.</summary>
    /// <param name="sides">How many there are.</param>
    private static string SentBackOverAnAgent(int sides)
    {
        List<string> lines =
        [
            "name: flow", "steps:",
            "  - name: make", "    steps:", "      - name: worker", "        type: create-agent", "        agent: maker",
            "  - name: side0", "    type: pause", "    question: go on?", "    options: [stay, go]",
        ];

        for (var side = 1; side <= sides; side++)
        {
            lines.AddRange([
                $"  - name: side{side}", "    type: orient", $"    dependsOn: [side{side - 1}]",
                $"  - name: back{side}", "    type: orient", $"    on: {{step: side{side}, outcome: failure}}", "    then: make",
            ]);
        }

        return string.Join('\n', lines) + "\n";
    }

    private static WorkflowDefinition Parse(string flow) => WorkflowFileParser.Parse("workflows/flow/flow.yml", flow);

    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Records(TempDirectory temp, IFileSystem? through = null, WorkflowDefinition? definition = null)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var files = through ?? harness.FileSystem;
        return (harness, layout, new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition ?? Parse("name: flow\nsteps:\n  - name: one\n    type: orient\n"))));
    }

    private static FlowCoordinator Resumed(WorkflowDefinition definition, FlowRunRecords records, HarnessFactory harness, OrchestratorLayout layout)
        => TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), records: records, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

    /// <summary>The own record of the step declared <paramref name="step"/>.</summary>
    private static FlowStepRecord Own(HarnessFactory harness, OrchestratorLayout layout, string step)
        => Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)
            .Select(file => harness.OrchestrationStore.ReadStepRecord(file)!)
            .Single(record => record.Step == step);

    /// <summary>An entry of the affected tests under one key, kept by <paramref name="by"/> at one second whatever its place, a leg of it chosen and another owed.</summary>
    private static FlowAffectedTests Kept(string by, int keptIn)
        => new("kept", [$"Unit{keptIn}"], by, At)
        {
            KeptIn = keptIn,
            Legs = [new AffectedLeg("a", 1, [], [], false), new AffectedLeg("b", 1, [], [], false) { Owed = true }],
        };

    private static FlowQuestionEntry Asked(string id, string by)
        => new(id, "open", "openAgents", At, [], [new FlowQuestionOption("yes", "goes back"), new FlowQuestionOption("no", "stays")], [], RaisedBy: new FlowQuestionRaisedBy("step", by));

    private static FlowSnapshot Snapshot(IReadOnlyList<FlowSnapshotStep> steps)
        => new(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, steps, []) { Ids = OrchestrationKit.Spelt };

    private static FlowSnapshotStep StepOf(string instance, FlowInstanceState state)
        => new(instance, DeclaredSteps.Alone(instance), "orient", false, state, 1, 1, null, null, null, null, null, null, null, null, null, null, null, null, null, FlowValue.Missing, null, null, [], []);

    /// <summary>A visit of the recovery that ended done and has sent the run back to nothing yet.</summary>
    private static FlowSnapshotStep Visit(string instance) => StepOf(instance, FlowInstanceState.Done) with { Group = true, RaisedBy = "one", Reruns = [] };

    /// <summary>
    /// A file system that refuses, while it is told to, every write of the files named <paramref name="file"/> that writes
    /// <paramref name="words"/> - whole, or a line of a log - with nothing written, as a full disk does.
    /// </summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="file">The files' name.</param>
    /// <param name="words">What the writes refused write; nothing for every write.</param>
    private sealed class Refused(IFileSystem inner, string file, string words = "") : PassThroughFileSystem(inner)
    {
        /// <summary>What each write refused threw.</summary>
        public IOException Why { get; } = new("There is not enough space on the disk.");

        /// <summary>Whether it refuses.</summary>
        public bool On { get; set; }

        /// <summary>Told each file as a whole write of it begins; null for nothing.</summary>
        public Action<string>? Coming { get; set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Coming?.Invoke(path);
            (var text, write) = WrittenText(write);
            Refuse(path, text);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override IAppendFile OpenForAppend(string path) => new LinesSeen(base.OpenForAppend(path), line => Refuse(path, line));

        private void Refuse(string path, string text)
        {
            if (On && Path.GetFileName(path) == file && text.Contains(words, StringComparison.Ordinal))
            {
                throw Why;
            }
        }
    }
}
