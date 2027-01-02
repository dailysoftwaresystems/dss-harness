using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// Work items of a plan that name tests red before them, drawn from seeds: of the items that meet one, the one that met it first has it
/// mended, by its own builder, and the others wait for its work, take it in and run their tests again on it, whatever ends first,
/// whether an item leaves the run, and wherever the process ends. Red where two builders are asked of one test, where one is asked over a
/// tree that lacks the work it waited for, where tests run beside the take-in, or where an item waits for ever.
/// </summary>
public static class FlowSharedRedTestsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>How many classes share the drawn runs, side by side: the rows of one class run one after another.</summary>
    private const int Shares = 8;

    /// <summary>The first eighth of the drawn runs (<see cref="DrawnAsync"/>).</summary>
    public sealed class FirstEighth
    {
        /// <summary>Each run of this share, whole and cut at one write.</summary>
        [Fact]
        public Task ATestItemsShare_IsMendedOnce_ByTheOneThatMetItFirst_InEveryDrawnRun() => DrawnAsync(0);
    }

    /// <summary>The second eighth of the drawn runs (<see cref="DrawnAsync"/>).</summary>
    public sealed class SecondEighth
    {
        /// <summary>Each run of this share, whole and cut at one write.</summary>
        [Fact]
        public Task ATestItemsShare_IsMendedOnce_ByTheOneThatMetItFirst_InEveryDrawnRun() => DrawnAsync(1);
    }

    /// <summary>The third eighth of the drawn runs (<see cref="DrawnAsync"/>).</summary>
    public sealed class ThirdEighth
    {
        /// <summary>Each run of this share, whole and cut at one write.</summary>
        [Fact]
        public Task ATestItemsShare_IsMendedOnce_ByTheOneThatMetItFirst_InEveryDrawnRun() => DrawnAsync(2);
    }

    /// <summary>The fourth eighth of the drawn runs (<see cref="DrawnAsync"/>).</summary>
    public sealed class FourthEighth
    {
        /// <summary>Each run of this share, whole and cut at one write.</summary>
        [Fact]
        public Task ATestItemsShare_IsMendedOnce_ByTheOneThatMetItFirst_InEveryDrawnRun() => DrawnAsync(3);
    }

    /// <summary>The fifth eighth of the drawn runs (<see cref="DrawnAsync"/>).</summary>
    public sealed class FifthEighth
    {
        /// <summary>Each run of this share, whole and cut at one write.</summary>
        [Fact]
        public Task ATestItemsShare_IsMendedOnce_ByTheOneThatMetItFirst_InEveryDrawnRun() => DrawnAsync(4);
    }

    /// <summary>The sixth eighth of the drawn runs (<see cref="DrawnAsync"/>).</summary>
    public sealed class SixthEighth
    {
        /// <summary>Each run of this share, whole and cut at one write.</summary>
        [Fact]
        public Task ATestItemsShare_IsMendedOnce_ByTheOneThatMetItFirst_InEveryDrawnRun() => DrawnAsync(5);
    }

    /// <summary>The seventh eighth of the drawn runs (<see cref="DrawnAsync"/>).</summary>
    public sealed class SeventhEighth
    {
        /// <summary>Each run of this share, whole and cut at one write.</summary>
        [Fact]
        public Task ATestItemsShare_IsMendedOnce_ByTheOneThatMetItFirst_InEveryDrawnRun() => DrawnAsync(6);
    }

    /// <summary>The eighth eighth of the drawn runs (<see cref="DrawnAsync"/>).</summary>
    public sealed class EighthEighth
    {
        /// <summary>Each run of this share, whole and cut at one write.</summary>
        [Fact]
        public Task ATestItemsShare_IsMendedOnce_ByTheOneThatMetItFirst_InEveryDrawnRun() => DrawnAsync(7);
    }

    /// <summary>
    /// One share of forty drawn runs, or of as many as <c>OLDER_FAILURE_SEEDS</c> says from <c>OLDER_FAILURE_SEED</c> on, each whole and cut at one write: the
    /// shares part the range, so each seed is drawn once however many are told, and a share of a range of fewer seeds than shares may be skipped, having none.
    /// </summary>
    /// <param name="share">Which share, from nought.</param>
    private static async Task DrawnAsync(int share)
    {
        var (from, count) = (Told("OLDER_FAILURE_SEED") ?? 1000, Told("OLDER_FAILURE_SEEDS") ?? 40);
        var (first, end) = (Before(share), Before(share + 1));

        Assert.SkipWhen(first == end, $"{Number(count)} seeds are fewer than the {Number(Shares)} shares, and this one has none");

        List<string> wrong = [];

        foreach (var seed in Enumerable.Range(from + first, end - first).TakeWhile(_ => wrong.Count < 4))
        {
            foreach (var cut in new[] { false, true })
            {
                try
                {
                    await new World(seed).DriveAsync(cut);
                }
                catch (Exception failed) when (!Token.IsCancellationRequested)
                {
                    wrong.Add($"seed {Number(seed)}{(cut ? ", cut at a write" : string.Empty)}: {failed.Message}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n\n", wrong));

        int Before(int shares) => (int)((long)count * shares / Shares);
    }

    private static int? Told(string name) => int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.None, CultureInfo.InvariantCulture, out var told) ? told : null;

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>One drawn run: its items, the red tests they name, and what each item's tree holds of the mends.</summary>
    private sealed class World(int seed) : IFlowStepRunner, IFlowRunnerFacts
    {
        private const int Sessions = 40;
        private const int Idle = 2000;

        /// <summary>More steps than any of these runs starts.</summary>
        private const int MostRuns = 400;

        private static readonly string Text = """
            name: flow
            maxOpenAgents: 12
            maxReasoningAgents: SEATS
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: repair
                  type: orient
            steps:
              - name: plan
                type: orient
              - name: replan
                type: orient
              - name: items
                dependsOn: [plan]
                forEach: 'plan.items'
                steps:
                  - name: own
                    type: create-agent
                    agent: worker.md
                  - name: build
                    type: reason
                    in: own
                    dependsOn: [own]
                    prompt: work.md
                    outputs: work.json
                    onPreExisting: triage
                  - name: verify
                    type: test
                    in: own
                    dependsOn: [build]
                  - name: mend
                    type: reason
                    resume: build
                    on: {step: verify, outcome: failure, codes: [20]}
                    then: verify
                    maxVisits: 20
                    onFailure: pause
                    prompt: work.md
                    outputs: work.json
                    onPreExisting: triage
                  - name: mend-taken-in
                    type: refresh
                    of: own
                    all: true
                    on: {step: mend, outcome: success}
                    when: "!empty(source.mendedBy)"
                    maxVisits: 20
                    answers:
                      foldConflicts: fail
                    onFailure: continue
                  - name: fold
                    type: fold
                    of: own
                    dependsOn: [verify, mend]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """;

        private readonly int _items = 2 + Of(seed, "items", 3);
        private readonly int _tests = 1 + Of(seed, "tests", 2);
        private readonly List<(FlowStepRun Run, TaskCompletionSource<FlowStepResult> Ending)> _asked = [];
        private readonly List<string> _ran = [];
        private readonly List<string> _wrong = [];
        private readonly TimerClock _clock = new();

        /// <summary>How far each test is mended in the main tree, and in each agent's.</summary>
        private readonly int[] _main = new int[2];
        private readonly Dictionary<string, int[]> _trees = new(StringComparer.Ordinal);
        private readonly Dictionary<int, string> _agents = [];

        /// <summary>The items whose tests were red by each test, in the order those tests ended.</summary>
        private readonly Dictionary<int, List<int>> _met = [];
        private readonly HashSet<int> _folded = [];
        private readonly HashSet<int> _mendedOwn = [];

        /// <summary>The items folded as an item's builder ended, for the tests that follow it: where its tree's take-in is decided, which no fold after it can turn.</summary>
        private readonly Dictionary<int, HashSet<int>> _foldedAsMended = [];
        private readonly HashSet<int> _broke = [];

        private WorkflowDefinition? _definition;
        private FlowCoordinator _engine = null!;
        private CrashingRecords? _crashing;
        private CancellationTokenSource? _process;
        private bool _mayRunAgain;
        private bool _inSession;
        private int _writes;
        private int _idle;

        private WorkflowDefinition Definition => _definition ??= WorkflowFileParser.Parse("workflows/flow/flow.yml", Text.ReplaceLineEndings("\n").Replace("SEATS", Number(1 + Of(seed, "seats", 3)), StringComparison.Ordinal)) with
        {
            Amend = new FlowAmend("request", 5, null, "replan", null, "replan.scope", "items.build", "items.build", "items.build", null),
        };

        /// <summary>Whether an item's tests name a test: the first is every item's, so it is shared in every run.</summary>
        private bool Names(int item, int test) => test == 0 || Of(seed, $"{Number(item)} names {Number(test)}", 3) != 0;

        /// <summary>How many repairs a test takes.</summary>
        private int Needs(int test) => Of(seed, $"needs {Number(test)}", 3) == 0 ? 2 : 1;

        private bool OwnRed(int item) => Of(seed, $"{Number(item)} own", 4) == 0;

        /// <summary>Whether the first repair of an item breaks off, and a person has it tried again.</summary>
        private bool Breaks(int item) => Of(seed, $"{Number(item)} breaks", 5) == 0;

        /// <summary>A number from 0 below <paramref name="below"/>, drawn from the seed and <paramref name="what"/>.</summary>
        private static int Of(int seed, string what, int below)
        {
            var mixed = 2_166_136_261u;

            foreach (var letter in $"{Number(seed)}|{what}")
            {
                mixed = unchecked((mixed ^ letter) * 16_777_619u);
            }

            mixed ^= mixed >> 15;
            mixed = unchecked(mixed * 2_246_822_519u);
            return (int)((mixed ^ (mixed >> 13)) % (uint)below);
        }

        public async Task DriveAsync(bool cut)
        {
            _mayRunAgain = cut;
            using var temp = new TempDirectory();
            var harness = new HarnessFactory();
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var records = Kept();

            try
            {
                _engine = Engine(records, null, cut);

                for (var session = 1; ; session++)
                {
                    Assert.True(session <= Sessions, $"the run goes round: {Said()}");
                    var last = await SessionAsync();
                    var ended = last?.Status ?? FlowRunStatus.Stopped;
                    var wasCut = _crashing is { Ended: true };

                    if (ended == FlowRunStatus.Done && !wasCut)
                    {
                        break;
                    }

                    Assert.True(wasCut || ended == FlowRunStatus.Paused, $"the run ended {ended} ({last?.Summary}): {Said()}");

                    // Another process takes the run up, whichever way this session ended.
                    _asked.Clear();
                    records.Dispose();
                    records = Kept();
                    _engine = Engine(records, new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(Definition, harness.OrchestrationStore.ReadDefinition(layout)!), cut: false);

                    if (_engine.OpenQuestions is [var open, ..])
                    {
                        Assert.True(open.Kind == "failure" && _engine.TryAnswer(open.Id, "retry", null, out _), $"a person is asked '{open.Problem}': {Said()}");
                    }
                }
            }
            finally
            {
                records.Dispose();
            }

            Assert.True(_wrong.Count == 0, $"{string.Join("; ", _wrong)}\n{Said()}");
            Assert.Equal(Enumerable.Range(0, _items), _folded.Order());
            Assert.DoesNotContain(_ran, step => step.StartsWith("triage", StringComparison.Ordinal) || step.StartsWith("recover", StringComparison.Ordinal));

            FlowRunRecords Kept() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", Definition));
        }

        private string Said() => $"{string.Join(", ", _ran)}\n{OlderIssueRules.Standing(_engine)}";

        private FlowCoordinator Engine(FlowRunRecords records, FlowResumeState? resume, bool cut)
        {
            var at = 1 + Of(seed, "cut at", 45 * _items);
            _crashing = cut ? new CrashingRecords(records, _ => false, lands: Of(seed, "the cut lands", 2) == 0, picksStep: (_, _) => ++_writes == at) : null;
            return TestAdvice.Coordinator(Definition, this, this, _clock, records: new PassEnds(_crashing ?? (IFlowRecords)records, APassEnds), resume: resume, runName: "r1", deleteAgent: (_, _, _) => Task.FromResult(new CommandOutcome(HarnessExit.Success, string.Empty)), startAsking: asking => asking());
        }

        private async Task<FlowSessionEnd?> SessionAsync()
        {
            using var process = CancellationTokenSource.CreateLinkedTokenSource(Token);
            (_process, _idle, _inSession) = (process, 0, true);

            try
            {
                return await Task.Run(() => _engine.RunAsync(process.Token), Token).WaitAsync(TestBound.Hang, Token);
            }
            catch (Exception) when (_crashing is { Ended: true } && process.IsCancellationRequested && !Token.IsCancellationRequested)
            {
                return null;
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                throw new InvalidOperationException($"the run stands still, or goes round: {Said()}");
            }
            finally
            {
                _inSession = false;
            }
        }

        /// <summary>As a pass of the engine ends, one step at work ends: which is the seed's to say.</summary>
        private void APassEnds()
        {
            if (!_inSession)
            {
                return;
            }

            if (_crashing is { Ended: true } || (_asked.Count == 0 && ++_idle > Idle) || _ran.Count > MostRuns)
            {
                _ = _process!.CancelAsync();
                return;
            }

            if (_asked.Count == 0)
            {
                _clock.Advance(TimeSpan.FromHours(1));
                return;
            }

            _idle = 0;
            var next = _asked.OrderBy(asked => Of(seed, $"ends {asked.Run.Spelling}", 1000)).ThenBy(asked => asked.Run.Spelling, StringComparer.Ordinal).First();
            _ = _asked.Remove(next);
            next.Ending.SetResult(EndOf(next.Run));
        }

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            var ending = new TaskCompletionSource<FlowStepResult>();
            _ = cancellationToken.Register(() => ending.TrySetCanceled(cancellationToken));

            if (_crashing is not { Ended: true })
            {
                _ran.Add(run.Spelling);
                Begins(run);
                _asked.Add((run, ending));
            }

            return ending.Task;
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;

        private static int ItemOf(FlowStepRun run)
            => run.Spelling.StartsWith("items[", StringComparison.Ordinal) ? int.Parse(run.Spelling.AsSpan(6, run.Spelling.IndexOf(']', StringComparison.Ordinal) - 6), CultureInfo.InvariantCulture) : -1;

        private IEnumerable<int> RedOf(int item) => Enumerable.Range(0, _tests).Where(test => Names(item, test) && _trees[_agents[item]][test] < Needs(test));

        /// <summary>Whether no item that met a test before this one may mend it for both.</summary>
        private bool IsItsToMend(int item, int test) => _met[test].TakeWhile(other => other != item).All(_folded.Contains);

        private bool HasOwnRed(int item) => OwnRed(item) && !_mendedOwn.Contains(item);

        /// <summary>Holds a step to the rules as it begins.</summary>
        private void Begins(FlowStepRun run)
        {
            var item = ItemOf(run);

            switch (run.Step.Name)
            {
                case "verify":
                    Wrong(_asked.Any(other => other.Run.Step.Name == "mend-taken-in" && ItemOf(other.Run) == item), $"{run.Spelling} began beside the take-in of its tree");

                    // What it waited for is folded, and is in its tree before its tests run again: all that was as its builder ended, where that ran.
                    var folded = _foldedAsMended.Remove(item, out var asMended) ? asMended : _folded;
                    var first = Enumerable.Range(0, _tests).Where(test => Names(item, test) && _met.TryGetValue(test, out var met) && met[0] != item && met.Contains(item) && folded.Contains(met[0]) && _trees[_agents[item]][test] < _main[test]);
                    Wrong(!_mayRunAgain && first.Any() && !HasOwnRed(item), $"{run.Spelling} began over a tree without the work it waited for");
                    break;
                case "mend":
                    // A red of its own is its builder's to mend, whatever else is red there.
                    Wrong(!_mayRunAgain && !HasOwnRed(item) && !RedOf(item).Any(test => IsItsToMend(item, test)), $"{run.Spelling} was asked of an agent, and an item that met the test first is to mend it");
                    break;
                case "fold":
                    Wrong(RedOf(item).Any() || HasOwnRed(item), $"{run.Spelling} began, and its tests are red");
                    break;
            }
        }

        private void Wrong(bool wrong, string what)
        {
            if (wrong)
            {
                _wrong.Add(what);
            }
        }

        /// <summary>What a step did, as it ends.</summary>
        private FlowStepResult EndOf(FlowStepRun run)
        {
            var item = ItemOf(run);

            switch (run.Step.Name)
            {
                case "plan":
                    return Passed(new JsonObject { ["items"] = new JsonArray([.. Enumerable.Range(0, _items).Select(at => (JsonNode)new JsonObject { ["name"] = $"item{Number(at)}" })]), ["scope"] = new JsonArray() });
                case "own":
                    _agents[item] = run.Made!.Name;
                    _trees[run.Made.Name] = [.. _main];
                    return Passed(new JsonObject { ["agent"] = run.Made.Name });
                case "verify":
                    return Tested(run, item);
                case "mend" when Breaks(item) && _broke.Add(item):
                    return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the session broke off");
                case "mend":
                    foreach (var test in RedOf(item).Where(test => _mayRunAgain || IsItsToMend(item, test)).ToList())
                    {
                        _trees[_agents[item]][test]++;
                    }

                    _ = _mendedOwn.Add(item);
                    _foldedAsMended[item] = [.. _folded];
                    return Passed(new JsonObject { ["summary"] = "mended" });
                case "mend-taken-in":
                    _trees[_agents[item]] = [.. _trees[_agents[item]].Zip(_main, Math.Max)];
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                case "fold":
                    _trees[_agents[item]].Zip(_main, Math.Max).ToArray().CopyTo(_main, 0);
                    _ = _folded.Add(item);
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                default:
                    return Passed(new JsonObject { ["summary"] = "done" });
            }
        }

        private static FlowStepResult Passed(JsonObject output) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output);

        /// <summary>The item's tests on its tree as it stands: red by each test it names that is not mended there, proved red before the item, and by its own.</summary>
        private FlowStepResult Tested(FlowStepRun run, int item)
        {
            List<FlowProofLeg> red = [];

            foreach (var test in RedOf(item))
            {
                if (!_met.TryGetValue(test, out var met))
                {
                    _met[test] = met = [];
                }

                if (!met.Contains(item))
                {
                    met.Add(item);
                }

                red.Add(Leg($"tests{Number(test)}", new($"T{Number(test)}.Holds", $"T{Number(test)}", FlowProofVerdicts.Before, null, "it was red without them, twice", new FlowProofRuns("red", "red", "red", "red")) { Named = true }));
            }

            if (HasOwnRed(item))
            {
                red.Add(Leg("own", new("Own.Holds", "Own", FlowProofVerdicts.Own, null, "it passed without them, twice", new FlowProofRuns("red", "red", "passed", "passed"))));
            }

            string[] legs = ["tests0", "tests1", "own"];
            var output = new JsonObject
            {
                ["passed"] = red.Count == 0,
                ["verdicts"] = new JsonArray([.. legs.Select(leg => (JsonNode)new JsonObject { ["leg"] = leg, ["verdict"] = Verdicts.Display(VerdictOf(leg)) })]),
            };

            if (red.Count == 0)
            {
                return new() { Asked = null, Passed = true, Exit = HarnessExit.Success, Legs = [.. legs.Select(leg => new FlowLeg(leg, LegVerdict.Passed))], Output = output };
            }

            var proof = new FlowProof(FlowProof.CurrentSchema, run.Spelling, run.Attempt, $"item{Number(item)}", red) { Ended = true, ItemSaid = $"work item 'item{Number(item)}'" };
            output["red"] = new JsonArray([.. red.Select(leg => (JsonNode)new JsonObject { ["leg"] = leg.Leg })]);
            RedProof.Tell(output, proof, "proof.json", new FlowInstanceTree(keyed: false));
            return new() { Asked = null, Passed = false, Exit = HarnessExit.CommandFailed, Legs = [.. legs.Select(leg => new FlowLeg(leg, VerdictOf(leg)))], Proof = proof, Output = output };

            LegVerdict VerdictOf(string leg) => red.Any(each => each.Leg == leg) ? LegVerdict.Failed : LegVerdict.Passed;

            static FlowProofLeg Leg(string leg, FlowProofTest test) => new(leg, [test], null) { Told = true };
        }
    }
}
