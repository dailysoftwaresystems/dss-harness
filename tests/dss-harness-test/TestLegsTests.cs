using DssHarness.Core.Application.Legs;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using Microsoft.Extensions.DependencyInjection;

namespace DssHarness.Tests;

/// <summary>
/// test's use case, in process: what it refuses before any leg is placed, and before any configuration is read where the
/// command line alone makes the request one it cannot do.
/// </summary>
public sealed class TestLegsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// --local-copy with --in-place says two opposite things, refused as a usage error before any configuration is read -
    /// in a directory no repository holds, which a read would refuse first - with nothing said and no run kept, whatever
    /// else the test was asked.
    /// </summary>
    [Fact]
    public async Task LocalCopyAndInPlaceTogether_AreAUsageError_BeforeAnyConfigurationIsRead()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await using var services = LegUseCases.Of(harness, TestService.CommandName);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => services.GetRequiredService<ITestLegs>()
            .RunAsync(
                new TestLegsRequest { Directory = temp.Path, LocalCopy = true, InPlace = true, SkipBuild = true, SetUp = true, Filters = ["Suite.*"] },
                RunId.New(),
                Token));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal("--local-copy and --in-place say opposite things about where this run's own legs work. Give one.", refused.Message);
        Assert.Equal(string.Empty, harness.StandardOutput.ToString());
        Assert.Equal(string.Empty, harness.StandardError.ToString());
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    /// <summary>Either alone is no refusal of its own: the test goes on to read its configuration, which is what refuses it here.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task EitherAlone_IsNoRefusal_TheConfigurationIsReadThen(bool localCopy, bool inPlace)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await using var services = LegUseCases.Of(harness, TestService.CommandName);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => services.GetRequiredService<ITestLegs>()
            .RunAsync(new TestLegsRequest { Directory = temp.Path, LocalCopy = localCopy, InPlace = inPlace }, RunId.New(), Token));

        LegUseCases.IsTheConfigurationsRead(refused, temp);
    }

    /// <summary>
    /// Where the run's work items run together, each leg is given its own units as its filter - none where it runs whole -
    /// and a host that runs it the same, as its own arguments; otherwise every leg is given the request's filters, and a
    /// host is given a work item's ask as the bytes it is kept as, or nothing more.
    /// </summary>
    [Fact]
    public void EachLeg_IsGivenItsOwnUnits_WhereTheRunsWorkItemsRunTogether()
    {
        var together = new TestLegsRequest
        {
            Directory = "tree",
            Together = leg => leg == "native" ? new AffectedTogether(["A.1", "B.2"], null) : new AffectedTogether([], "work item 'a' (items[0]) ran it whole: why"),
        };
        var named = new TestLegsRequest { Directory = "tree", Filters = ["Named.1"] };
        var ask = AffectedAsk.NoGraph("items[0]", "a", [], "the run graphs no codebase");

        Assert.Equal(["A.1", "B.2"], TestLegs.FiltersOf(together, "native"));
        Assert.Empty(TestLegs.FiltersOf(together, "wsl"));
        Assert.Equal(["Named.1"], TestLegs.FiltersOf(named, "native"));
        Assert.Equal([HostArgument.Of("--filter"), HostArgument.Of("A.1"), HostArgument.Of("--filter"), HostArgument.Of("B.2")], TestLegs.HostArgumentsFor(together, "native"));
        Assert.Empty(TestLegs.HostArgumentsFor(together, "wsl"));
        Assert.Empty(TestLegs.HostArgumentsFor(named, "native"));
        Assert.Equal([HostArgument.Of(AffectedAsk.Option), HostArgument.Carrying(ask.Carried())], TestLegs.HostArgumentsFor(named with { Affected = ask }, "native"));
    }
}
