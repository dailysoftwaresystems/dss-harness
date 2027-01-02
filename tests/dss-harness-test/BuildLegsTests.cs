using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DssHarness.Tests;

/// <summary>
/// build's use case, in process: what it refuses before any leg is placed, and before any configuration is read where
/// the command line alone makes the request one it cannot do.
/// </summary>
public sealed class BuildLegsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// --local-copy with --in-place says two opposite things, refused as a usage error before any configuration is read -
    /// in a directory no repository holds, which a read would refuse first - with nothing said and no run kept.
    /// </summary>
    [Fact]
    public async Task LocalCopyAndInPlaceTogether_AreAUsageError_BeforeAnyConfigurationIsRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await using var services = LegUseCases.Of(harness, BuildService.CommandName);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => services.GetRequiredService<IBuildLegs>()
            .RunAsync(new BuildLegsRequest { Directory = temp.Path, LocalCopy = true, InPlace = true }, RunId.New(), Token));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal("--local-copy and --in-place say opposite things about where this run's own legs work. Give one.", refused.Message);
        Assert.Equal(string.Empty, harness.StandardOutput.ToString());
        Assert.Equal(string.Empty, harness.StandardError.ToString());
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    /// <summary>Either alone is no refusal of its own: the build goes on to read its configuration, which is what refuses it here.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task EitherAlone_IsNoRefusal_TheConfigurationIsReadThen(bool localCopy, bool inPlace)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await using var services = LegUseCases.Of(harness, BuildService.CommandName);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => services.GetRequiredService<IBuildLegs>()
            .RunAsync(new BuildLegsRequest { Directory = temp.Path, LocalCopy = localCopy, InPlace = inPlace }, RunId.New(), Token));

        LegUseCases.IsTheConfigurationsRead(refused, temp);
    }

    /// <summary>
    /// A build's request carries nothing its use case would let pass without a word: a build's work names no set-up to
    /// bring up, so its request has no member for one, and none can be given; the run's priority it carries is the one
    /// its legs ask the dispatch queue at, what its caller holds of the tree is what its legs hold once admitted, and the
    /// commit a leg tool's call reads the configuration at is the one its legs read it at.
    /// </summary>
    [Fact]
    public void ABuildsRequest_CarriesNothingItsUseCaseWouldIgnore()
    {
        Assert.Equal(
            ["BringsLeftBack", "Committed", "Directory", "ForceLock", "Here", "InPlace", "Isolation", "Json", "KeepGoing", "LegNames", "LocalCopy", "Priority", "Time", "TreeHold", "UseStaged", "WaitsForLocks", "Watch"],
            typeof(BuildLegsRequest).GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Every request for legs a step of an orchestrator run or an agent's leg tool makes says it waits for a held lock, and no
    /// command line's does: read from the sources, for one left out would be refused where nobody can run it again, and one
    /// too many would hold a person's command for as long as another run stands.
    /// </summary>
    [Fact]
    public void WhoWaitsForAHeldLock_IsARunsStepAndAnAgentsTool_AndNoCommandLine()
    {
        var asked = ArchitectureTests.SourcesUnderSrc()
            .Select(source => (source.Relative, Text: string.Join('\n', source.Lines)))
            .Select(source => (
                Runners: source.Relative.StartsWith(@"DssHarness.Core\Orchestration\Flow\Runners\", StringComparison.Ordinal),
                Made: Count(source.Text, "new BuildLegsRequest") + Count(source.Text, "new TestLegsRequest") + Count(source.Text, "new RunnerLegsRequest") + Count(source.Text, "new MutationLegsRequest"),
                Waits: Count(source.Text, "WaitsForLocks = true")))
            .ToList();

        Assert.True(asked.Where(source => source.Runners).Sum(source => source.Made) > 0);
        Assert.All(asked.Where(source => source.Runners), source => Assert.Equal(source.Made, source.Waits));
        Assert.Equal(0, asked.Where(source => !source.Runners).Sum(source => source.Waits));

    }

    /// <summary>
    /// Every request for legs a command line makes says that a stopped run brings back what it left on its hosts, and none that a
    /// step of an orchestrator run or an agent's leg tool makes does: one left out would lose a person how far the leg had come,
    /// and one too many would keep a stopped step past the bound its run waits for it.
    /// </summary>
    [Fact]
    public void WhoBringsBackWhatAStopLeft_IsEveryCommandLine_AndNoRunsStepOrAgentsTool()
    {
        var asked = ArchitectureTests.SourcesUnderSrc()
            .Select(source => (source.Relative, Text: string.Join('\n', source.Lines)))
            .Select(source => (
                Commands: source.Relative.StartsWith(@"DssHarness.Cli\Commands\", StringComparison.Ordinal),
                Made: Count(source.Text, "new BuildLegsRequest") + Count(source.Text, "new TestLegsRequest") + Count(source.Text, "new RunnerLegsRequest") + Count(source.Text, "new MutationLegsRequest") + Count(source.Text, "new AffectedProofRequest"),
                Brings: Count(source.Text, "BringsLeftBack = true")))
            .ToList();

        Assert.Equal(5, asked.Where(source => source.Commands).Sum(source => source.Made));
        Assert.All(asked.Where(source => source.Commands), source => Assert.Equal(source.Made, source.Brings));
        Assert.Equal(0, asked.Where(source => !source.Commands).Sum(source => source.Brings));
    }

    private static int Count(string text, string word) => text.Split(word).Length - 1;
}
