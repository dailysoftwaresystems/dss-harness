using DssHarness.Core.Application.Legs;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace DssHarness.Tests;

/// <summary>What <c>test --affected</c> gives each leg, and what it refuses before anything is read.</summary>
public sealed class AffectedByLegTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each leg is given what the tree it acts on changed: the checkout's for a leg that names no worktree, the worktree's own
    /// for one that names it, each tree asked once however many legs act on it - and a host is carried the same bytes.
    /// </summary>
    [Fact]
    public async Task EachLeg_IsGivenWhatItsOwnTreeChanged_EachTreeAskedOnce()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var affected = Substitute.For<ICheckoutAffected>();
        affected.AskAsync(Arg.Any<string>(), Arg.Any<AffectedSince>(), Arg.Any<bool>(), Token).Returns(call => Asked(call.Arg<string>()));

        var request = await ByLeg(temp, harness, affected).AskedAsync(new TestLegsRequest { Directory = temp.Path }, new AffectedSince("main"), Token);

        var worktree = Path.Combine(temp.Path, "trees", "ann");
        Assert.Equal((temp.Path, temp.Path, worktree), (request.AskOn("here")!.Name, request.AskOn("arm")!.Name, request.AskOn("there")!.Name));
        Assert.Null(request.Since);
        Assert.Equal([HostArgument(AffectedAsk.Option), Core.Hosts.HostArgument.Carrying(request.AskOn("arm")!.Carried())], TestLegs.HostArgumentsFor(request, "arm"));
        await affected.Received(1).AskAsync(temp.Path, new AffectedSince("main"), false, Token);
        await affected.Received(1).AskAsync(worktree, new AffectedSince("main"), false, Token);
        Assert.Contains("test: 1 file(s) changed since 'main' (c0): 0 test(s) reached", harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether the files of a program are asked for is told by the legs the ask is made for, of the configuration that selected
    /// them: a worktree whose own holds no leg of ctest's is asked for them where a leg that names it is one, and a tree none
    /// of whose selected legs is, though another of the configuration's is, is not.
    /// </summary>
    [Fact]
    public async Task WhetherProgramsAreAsked_IsToldByTheLegsSelected_NeverByTheWorktreesOwnConfiguration()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var worktree = Path.Combine(temp.Path, "trees", "ann");
        var affected = Substitute.For<ICheckoutAffected>();
        affected.AskAsync(Arg.Any<string>(), Arg.Any<AffectedSince>(), Arg.Any<bool>(), Token).Returns(call => Asked(call.Arg<string>()));

        await ByLeg(temp, harness, affected, there: "ctest").AskedAsync(new TestLegsRequest { Directory = temp.Path }, new AffectedSince("main"), Token);

        await affected.Received(1).AskAsync(temp.Path, new AffectedSince("main"), false, Token);
        await affected.Received(1).AskAsync(worktree, new AffectedSince("main"), true, Token);
    }

    /// <summary>
    /// A worktree a leg names whose changes cannot be told leaves that leg whole, saying why, and the others choose; the
    /// checkout the command was typed in is refused as it was.
    /// </summary>
    [Fact]
    public async Task AWorktreeThatCannotBeTold_LeavesItsLegsWhole_AndTheCheckoutItselfIsRefused()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var worktree = Path.Combine(temp.Path, "trees", "ann");
        var affected = Substitute.For<ICheckoutAffected>();
        affected.AskAsync(temp.Path, Arg.Any<AffectedSince>(), Arg.Any<bool>(), Token).Returns(Asked(temp.Path));
        affected.AskAsync(worktree, Arg.Any<AffectedSince>(), Arg.Any<bool>(), Token).ThrowsAsync(new HarnessException(HarnessExit.Refused, "it is not there."));

        var request = await ByLeg(temp, harness, affected).AskedAsync(new TestLegsRequest { Directory = temp.Path }, new AffectedSince("main"), Token);

        Assert.True(request.AskOn("here")!.SelectsNothing);
        var doubt = Assert.Single(request.AskOn("there")!.Answer.Unbounded);
        Assert.Equal($"what the worktree '{worktree}' changed could not be told: it is not there", doubt.Why);

        affected.AskAsync(temp.Path, Arg.Any<AffectedSince>(), Arg.Any<bool>(), Token).ThrowsAsync(new HarnessException(HarnessExit.Refused, "no branch."));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => ByLeg(temp, harness, affected).AskedAsync(new TestLegsRequest { Directory = temp.Path }, new AffectedSince(null), Token));
        Assert.Equal((HarnessExit.Refused, "no branch."), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// What asks two things of one choice is a usage error before any configuration is read, in a directory no repository holds:
    /// a filter, a proof of shards, a host's copy as it was left, and an empty commit.
    /// </summary>
    [Fact]
    public async Task WhatCannotBeAskedBesideTheChanges_IsAUsageError_BeforeAnyConfigurationIsRead()
    {
        using var temp = new TempDirectory();
        var asked = new TestLegsRequest { Directory = temp.Path, Since = new AffectedSince(null) };

        foreach (var (request, said) in (IReadOnlyList<(TestLegsRequest, string)>)
        [
            (asked with { Filters = ["Shop"] }, "--affected and --filter cannot be given together, so nothing was run: the changes choose the tests, and nothing says whether a filter adds to them or takes from them; --exclude and --label leave tests out of the choice. Give one or the other."),
            (asked with { Split = new ShardSplit(2) { Proves = true } }, "--affected and --prove-shards cannot be given together, so nothing was run: it holds a leg's shards to what its whole command runs, and the leg runs what its changes choose. Give one or the other."),
            (asked with { UseStaged = true }, "--affected and --use-staged cannot be given together, so nothing was run: a host's copy as it was left need not hold the changes the tests are chosen by. Give one or the other."),
            (asked with { Since = new AffectedSince(" ") }, "--affected was given an empty commit, so nothing was run: name one, or leave it out to compare with the repository's default branch."),
        ])
        {
            var harness = new HarnessFactory();
            await using var services = LegUseCases.Of(harness, TestService.CommandName);

            var refused = await Assert.ThrowsAsync<HarnessException>(() => services.GetRequiredService<ITestLegs>().RunAsync(request, RunId.New(), Token));

            Assert.Equal((HarnessExit.UsageError, said), (refused.ExitCode, refused.Message));
        }

        // Shards, exclusions and labels are no second choice: the configuration is read then, which is what refuses here.
        var other = new HarnessFactory();
        await using var reading = LegUseCases.Of(other, TestService.CommandName);
        var read = await Assert.ThrowsAsync<HarnessException>(() => reading.GetRequiredService<ITestLegs>()
            .RunAsync(asked with { Split = new ShardSplit(2), Excludes = ["Slow"], Labels = ["fast"] }, RunId.New(), Token));
        LegUseCases.IsTheConfigurationsRead(read, temp);
    }

    /// <summary>Three legs: one here, one on an ssh host, and one that names a worktree.</summary>
    private static AffectedByLeg ByLeg(TempDirectory temp, HarnessFactory harness, ICheckoutAffected affected, string? there = null)
    {
        var config = new HarnessConfig
        {
            Worktrees = new WorktreeSettings { Root = "trees" },
            Legs =
            {
                ["here"] = new LegConfig { Os = "linux", Processor = "x64", Config = "debug" },
                ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "arm" },
                ["there"] = new LegConfig { Os = "linux", Processor = "x64", Config = "debug", Worktree = "ann", Test = there is null ? null : new TestConfig { All = new TestInvocation { Runner = there } } },
            },
        };

        return new AffectedByLeg(HostDoubles.Loader(config, temp.Path), affected, harness.FileSystem, harness.Platform, harness.Output);
    }

    private static Core.Hosts.HostArgument HostArgument(string text) => Core.Hosts.HostArgument.Of(text);

    /// <summary>What a tree changed, named by the tree: one file that reaches nothing.</summary>
    private static CheckoutAsk Asked(string tree) => new(new AffectedAsk(CheckoutAffected.Item, tree, [], AffectedAnswer.None), "main", "c0", 1);
}
