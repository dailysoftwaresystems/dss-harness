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
    /// Where the run's work items run together, a host that runs a leg is given what they kept on it, carried as the bytes it
    /// is kept as - its units never as a filter, which a runner reads in another language - and reads back exactly that;
    /// otherwise a host is given a work item's ask the same way, or nothing more. What cannot be read back is refused,
    /// saying why.
    /// </summary>
    [Fact]
    public void AHost_IsCarriedWhatTheRunsWorkItemsKeptOnItsLeg_NeverAFilter()
    {
        var kept = new AffectedTogether(["src/cart.test.js", "Parse (empty)"], ["cart adds"], null);
        var whole = new AffectedTogether([], [], "work item 'a' (items[0]) ran it whole: why");
        var together = new TestLegsRequest { Directory = "tree", Together = leg => leg == "native" ? kept : whole };
        var named = new TestLegsRequest { Directory = "tree", Filters = ["Named.1"] };
        var ask = AffectedAsk.NoGraph("items[0]", "a", [], "the run graphs no codebase");

        Assert.Equal([HostArgument.Of(AffectedTogether.Option), HostArgument.Carrying(kept.Carried())], TestLegs.HostArgumentsFor(together, "native"));
        Assert.Equal([HostArgument.Of(AffectedTogether.Option), HostArgument.Carrying(whole.Carried())], TestLegs.HostArgumentsFor(together, "wsl"));
        Assert.Empty(TestLegs.HostArgumentsFor(named, "native"));
        Assert.Equal([HostArgument.Of(AffectedAsk.Option), HostArgument.Carrying(ask.Carried())], TestLegs.HostArgumentsFor(named with { Affected = ask }, "native"));

        var read = AffectedTogether.OfCarried(Convert.ToBase64String(kept.Carried()));

        Assert.Equal(["src/cart.test.js", "Parse (empty)"], read.Units);
        Assert.Equal(["cart adds"], read.Named);
        Assert.Null(read.WholeBecause);
        Assert.Equal("work item 'a' (items[0]) ran it whole: why", AffectedTogether.OfCarried(Convert.ToBase64String(whole.Carried())).WholeBecause);

        var refused = Assert.Throws<HarnessException>(() => AffectedTogether.OfCarried(Convert.ToBase64String("""{"units":[" "],"named":[]}"""u8.ToArray())));

        Assert.Equal(
            (HarnessExit.UsageError, "--together carries nothing this build reads as what the run's work items kept on a leg, so no test was run: it gives a unit that is empty, or spaces alone."),
            (refused.ExitCode, refused.Message));
    }
}
