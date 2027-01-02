using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <content>A request its triage judges small, built at once by the agent that judged it.</content>
public sealed partial class ImplementationFlowTests
{
    /// <summary>What the second look before a small mend answers: nothing past the owner, or what a test says keeps it from being one mend.</summary>
    private static JsonObject PastOwner(params string[] beyond)
        => new()
        {
            ["places"] = new JsonArray(),
            ["breaks"] = new JsonArray(),
            ["beyond"] = new JsonArray([.. beyond]),
            ["preExisting"] = new JsonArray(),
        };

    /// <summary>The triage of a request it judges small, with the one item it goes on to build.</summary>
    private static JsonObject SmallTriage()
    {
        var triage = Triage();
        triage["size"] = new JsonObject { ["judged"] = "small", ["why"] = "one line of one owner leaves the date out", ["owner"] = "src/one/report.cs Report.Written", ["hours"] = 1 };
        triage["items"] = new JsonArray(One());

        return triage;
    }

    /// <summary>A request judged small, one judged small that proves larger, and one a person wants to see the plan of.</summary>
    public sealed class SmallRequests
    {
        /// <summary>
        /// A small request is built by the agent that judged it, with no plan, no audit of one and nobody asked: another agent looks first for what it missed, the builder goes on with the triage's work, is
        /// told what that look found, the item goes through its reviews, and the run ends done with its report saying what was judged small and why.
        /// </summary>
        [Fact]
        public async Task ASmallRequest_IsBuiltByItsTriagesAgent_WithNoPlanAndNobodyAsked_AfterAnotherAgentsLook()
        {
            const string Place = "src/one/late.cs";
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("triage", Completed(SmallTriage()));
                    var found = PastOwner();
                    found["breaks"] = new JsonArray(new JsonObject { ["path"] = Place, ["symbol"] = "Late", ["works"] = "a late report is marked", ["how"] = "it reads the date itself" });
                    agents.Queue("place-finder", Completed(found));
                },
                machine: steps => steps.Queue("fold", FlowStepResult.Ended(
                    passed: true,
                    HarnessExit.Success,
                    output: new JsonObject { ["written"] = new JsonArray("src/orders.cs"), ["deleted"] = new JsonArray(), ["merged"] = new JsonArray(), ["registries"] = new JsonArray(), ["rows"] = new JsonArray() })));

            var end = await StartAsync(kit, "request=Ship the orders report.");

            Assert.True(HarnessExit.Success == end.ExitCode, $"{end.Message} | {string.Join(" | ", end.Details ?? [])} | {Shown(kit)}");
            Assert.Empty(kit.Agents.Of("planner"));
            Assert.Empty(kit.Agents.Of("plan-auditor"));
            Assert.Empty(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Questions);

            var builder = Assert.Single(kit.Agents.Of("implementer"));
            Assert.StartsWith("You read this request, found its cause and judged it one small mend at one owner.", builder.Prompt, StringComparison.Ordinal);
            Assert.Contains(Place, builder.Prompt, StringComparison.Ordinal);
            Assert.NotEmpty(kit.Agents.Of("reviewer-correctness"));

            var report = File.ReadAllText(kit.RunOf().ReportFile);
            Assert.Contains("one line of one owner leaves the date out", report, StringComparison.Ordinal);
            Assert.Contains("built by the agent that judged it, with no plan", report, StringComparison.Ordinal);
        }

        /// <summary>Where the second look finds more than one mend at the one owner, nothing is built before a plan, and the planner is told what was found.</summary>
        [Fact]
        public async Task ASmallRequestTheSecondLookFindsLarger_IsPlanned_WithNothingBuiltBefore()
        {
            const string Beyond = "src/two/copy.cs words the date by itself and needs a change of its own";
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("triage", Completed(SmallTriage()));
                    agents.Queue("place-finder", Completed(PastOwner(Beyond)));
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);
            Assert.Empty(kit.Agents.Of("implementer"));
            Assert.Contains(Beyond, Assert.Single(kit.Agents.Of("planner")).Prompt, StringComparison.Ordinal);
            Assert.EndsWith(".approval", Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open).RaisedBy?.Step, StringComparison.Ordinal);
        }

        /// <summary>Where its builder finds it larger, nothing of it is folded and nobody is asked how to go on: a plan is made, its planner told why.</summary>
        [Fact]
        public async Task ASmallRequestItsBuilderFindsLarger_FoldsNothing_AndIsPlanned()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(
                temp,
                agents =>
                {
                    agents.Queue("triage", Completed(SmallTriage()));
                    agents.Queue("implementer", Completed(Implement(blocked: [Blocked()])));
                });

            var paused = await StartAsync(kit, "request=Ship the orders report.");

            Assert.True(FlowExit.Paused == paused.ExitCode, $"{paused.Message} | {Shown(kit)}");
            Assert.Contains("The frame file is a decision nobody made", Assert.Single(kit.Agents.Of("planner")).Prompt, StringComparison.Ordinal);
            Assert.Empty(kit.Agents.Of("reviewer-correctness"));
            Assert.EndsWith(".approval", Assert.Single(kit.Harness.OrchestrationStore.ReadSpeltQuestions(kit.RunOf())!.Open).RaisedBy?.Step, StringComparison.Ordinal);
        }

        /// <summary>A person who said they want to see the plan has one made, however small the triage judges the work.</summary>
        [Fact]
        public async Task ASmallRequestOfAPersonWhoWantsThePlan_IsPlanned()
        {
            using var temp = new TempDirectory();
            var kit = await PrepareAsync(temp, agents => agents.Queue("triage", Completed(SmallTriage())));

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=no");

            Assert.Equal(FlowExit.Paused, paused.ExitCode);
            Assert.Empty(kit.Agents.Of("place-finder"));
            Assert.Empty(kit.Agents.Of("implementer"));
            Assert.Single(kit.Agents.Of("planner"));
        }
    }
}
