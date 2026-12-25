using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// Where a step's records are kept: under its key - '_' and the first 32 hexadecimal digits of the SHA-256 of its instance
/// id - one length however deep the step nests, the instance whole in its record; and a run an earlier release began, which
/// kept its steps under their dotted instance ids, read and gone on with where it kept them.
/// </summary>
public sealed class StepDirectoryKeyTests
{
    /// <summary>
    /// A step nested 10, 1,000 and 100,000 deep is kept under its key, the run's and an agent's steps alike, its sweep's copy
    /// too: one length at every depth, no part of its path past the 255 bytes a file system names, and its record, written
    /// there and read back where the run's layout finds it, holds its instance whole. Red where a step's directory is named by
    /// its dotted id: the name grows with the depth, past what a file system takes.
    /// </summary>
    [Fact]
    public void AStepAnyDepth_IsKeptUnderItsKey_OneLength_ItsRecordHoldingItsInstanceWhole() => LinearWork.AtAnySize(depth =>
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var instance = string.Join('.', Enumerable.Range(0, depth).Select(level => level % 2 == 0 ? $"rounds#{level + 1}" : $"items[{level}]"));
        var key = "_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(instance)))[..32];

        Assert.Null(FlowInstanceId.Problem(instance));
        Assert.Equal((key, 33), (OrchestratorLayout.StepDirectoryName(instance), OrchestratorLayout.StepDirectoryName(instance).Length));
        Assert.Equal(Path.Combine(layout.TempDirectory, SweepStepRunner.CopyPrefix + key), layout.SweepCopy(instance));

        foreach (var (agent, directory) in new[] { ((string?)null, Path.Combine(layout.StepsDirectory, key)), ("a7", Path.Combine(layout.AgentStepsDirectory("a7"), key)) })
        {
            Assert.Equal(directory, layout.InstanceDirectory(harness.FileSystem, instance, agent));
            Assert.All(Path.GetRelativePath(temp.Path, directory).Split(Path.DirectorySeparatorChar), part => Assert.InRange(Encoding.UTF8.GetByteCount(part), 1, 255));

            harness.FileSystem.CreateDirectory(directory);
            store.WriteStepRecord(
                Path.Combine(directory, OrchestratorLayout.StepRecordFileName),
                new FlowStepRecord(instance, OrchestrationKit.Spelt.PathOf(instance), false, nameof(FlowInstanceState.Done), 1, 1, [], []) { Agent = agent });

            var read = store.ReadSpeltStepRecord(layout, Path.Combine(layout.InstanceDirectory(harness.FileSystem, instance, agent), OrchestratorLayout.StepRecordFileName));

            Assert.NotNull(read);
            Assert.Equal((instance, agent), (read.Instance, read.Agent));
        }
    });

    /// <summary>
    /// A step a run an earlier release began keeps under its dotted instance id is found there - its record, its handoff and
    /// its sweep's copy alike - and one the run never kept there under its key, as this build makes it; where both are, the
    /// key's is this build's own. Red where the owner looks under the key alone: the earlier run's handoff is not found and
    /// its records are begun again beside it.
    /// </summary>
    [Fact]
    public void AStepAnEarlierReleaseKeptUnderItsDottedId_IsFoundThere_AndOneItNeverKeptUnderItsKey()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        const string Instance = "rounds#2.items[2].fix#3";
        var keyed = Path.Combine(layout.AgentStepsDirectory("a1"), "_a576e3b865ac6fadbba902f5bbca759c");
        var dotted = Path.Combine(layout.AgentStepsDirectory("a1"), "rounds#2.items@2.fix#3");

        Assert.Equal(keyed, layout.InstanceDirectory(harness.FileSystem, Instance, "a1"));

        Directory.CreateDirectory(dotted);

        Assert.Equal(dotted, layout.InstanceDirectory(harness.FileSystem, Instance, "a1"));
        Assert.Equal(Path.Combine(dotted, OrchestratorLayout.HandoffFileName), layout.InstanceHandoffFile(harness.FileSystem, Instance, "a1"));

        Directory.CreateDirectory(keyed);

        Assert.Equal(keyed, layout.InstanceDirectory(harness.FileSystem, Instance, "a1"));

        var copy = Path.Combine(layout.TempDirectory, "sweep-rounds#2.items@2.fix#3");

        Assert.Equal(
            Path.Combine(layout.TempDirectory, "sweep-_a576e3b865ac6fadbba902f5bbca759c"),
            OrchestratorLayout.InstancePlace(harness.FileSystem, layout.TempDirectory, SweepStepRunner.CopyPrefix, Instance));

        Directory.CreateDirectory(copy);

        Assert.Equal(copy, OrchestratorLayout.InstancePlace(harness.FileSystem, layout.TempDirectory, SweepStepRunner.CopyPrefix, Instance));
    }
}
