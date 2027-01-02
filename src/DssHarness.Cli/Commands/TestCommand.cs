using System.CommandLine;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness test</c>.</summary>
internal static class TestCommand
{
    internal const string Name = TestService.CommandName;

    private static readonly Option<string[]> LegsOption = LegSelectionOption.Create();

    private static readonly Option<string[]> FilterOption = new("--filter")
    {
        Description = "Run only tests the invocation's filterArg selects with these units: the tests any of them names, joined by its filterJoin - by '|' for ctest, dotnet test, dart test and each other runner 'help config' names, and ':' for GoogleTest, where it declares none - each after a filterArg of its own where nothing joins them.",
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<string?> AffectedOption = new(AffectedSince.Option)
    {
        Description = "Run only the tests what this checkout changed affects - what is committed since its branch left the commit named, the repository's default branch where none is, and what is not committed - as the codebase graph's references reach them; each leg chooses among what its own runner lists. See 'dssharness help affected'.",
        Arity = ArgumentArity.ZeroOrOne,
        HelpName = "ref",
    };

    private static readonly Option<string[]> ExcludeOption = new("--exclude")
    {
        Description = "Skip tests the invocation's excludeArg excludes with these values.",
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<string[]> LabelOption = new("--label")
    {
        Description = "Run only tests the invocation's labelArg selects with these values, such as a ctest label.",
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Write the per-leg ledger as JSON.",
    };

    private static readonly Option<bool> TimeOption = new("--time")
    {
        Description = "Report the profile timing, taken from testTimingRegex where it is configured and measured here where it is not.",
    };

    private static readonly Option<bool> ForceLockOption = new("--force-lock")
    {
        Description = "Take a lock another run held as this command began, on this host or another; one taken since is met as without it. Always a human decision.",
    };

    private static readonly Option<bool> UseStagedOption = DispatchOptions.UseStaged("Test");

    private static readonly Option<bool> SkipBuildOption = new("--no-build")
    {
        Description = "Test what is already built, without building first.",
    };

    private static readonly Option<int?> ShardsOption = new(ShardSplit.ShardsOption)
    {
        Description = $"Split each leg's tests into this many shards, {ShardSplit.CountAllowed}, each a process of its own beside the others over the leg's one build. A leg whose tests make fewer units runs one for each. See 'dssharness help shards'.",
    };

    private static readonly Option<int?> ShardOption = new(ShardSplit.ShardOption)
    {
        Description = $"Run only this one of the {ShardSplit.ShardsOption}, from 1, as each job of a CI matrix runs its own: its tests are dealt by counts alone, so every job deals them alike.",
    };

    private static readonly Option<bool> ProveShardsOption = new(ShardSplit.ProveOption)
    {
        Description = $"Once every one of the {ShardSplit.ShardsOption} passed, run each leg's whole command as well, and fail the leg unless the shards ran the same tests between them. Only for a leg whose test invocation has a {ConfiguredShardStrategy.Key} form of its own.",
    };

    private static readonly Option<bool> IsolatedShardsOption = new(ShardSplit.IsolatedOption)
    {
        Description = $"Reserved, beside {ShardSplit.ShardsOption} alone, and refused: it {ShardSplit.IsolatedUnsupported}.",
    };

    private static readonly Option<bool> LocalCopyOption = DispatchOptions.LocalCopy;

    private static readonly Option<bool> InPlaceOption = DispatchOptions.InPlace;

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Build and test every selected leg, with a witness for each verdict: a zero exit code with no match, a tree that moved, or another run in the build directory each report as themselves.");

        command.Options.Add(LegsOption);
        command.Options.Add(FilterOption);
        command.Options.Add(AffectedOption);
        command.Options.Add(ExcludeOption);
        command.Options.Add(LabelOption);
        command.Options.Add(JsonOption);
        command.Options.Add(TimeOption);
        command.Options.Add(ForceLockOption);
        command.Options.Add(UseStagedOption);
        command.Options.Add(SkipBuildOption);
        command.Options.Add(ShardsOption);
        command.Options.Add(ShardOption);
        command.Options.Add(ProveShardsOption);
        command.Options.Add(IsolatedShardsOption);
        command.Options.Add(LocalCopyOption);
        command.Options.Add(InPlaceOption);
        command.Options.Add(DispatchOptions.KeepGoing);
        command.Options.Add(DispatchOptions.Here);
        command.Options.Add(DispatchOptions.SetUp);
        HostTestAsks.AddTo(command);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, run, cancellationToken) =>
        {
            var arguments = context.ParseResult;

            return (await context.Get<ITestLegs>()
                .RunAsync(
                    HostTestAsks.Into(arguments, new TestLegsRequest
                    {
                        Directory = context.Directory,
                        LegNames = arguments.GetResult(LegsOption) is { Implicit: false }
                            ? arguments.GetValue(LegsOption) ?? []
                            : null,
                        ForceLock = LockForces.Of(arguments.GetValue(ForceLockOption)),
                        Json = context.Json,
                        BringsLeftBack = true,
                        UseStaged = arguments.GetValue(UseStagedOption),
                        Time = arguments.GetValue(TimeOption),
                        Here = arguments.GetValue(DispatchOptions.Here),
                        SetUp = arguments.GetValue(DispatchOptions.SetUp),
                        LocalCopy = arguments.GetValue(DispatchOptions.LocalCopy),
                        InPlace = arguments.GetValue(DispatchOptions.InPlace),
                        KeepGoing = arguments.GetValue(DispatchOptions.KeepGoing),

                        // Read once, for the legs run here and the hosts given theirs alike: which tests run is one
                        // choice, and a host told something else would report another suite under the same leg.
                        Filters = arguments.GetValue(FilterOption) ?? [],
                        Since = arguments.GetResult(AffectedOption) is { Implicit: false } ? new AffectedSince(arguments.GetValue(AffectedOption)) : null,
                        Excludes = arguments.GetValue(ExcludeOption) ?? [],
                        Labels = arguments.GetValue(LabelOption) ?? [],
                        SkipBuild = arguments.GetValue(SkipBuildOption),
                        Split = ShardSplit.Of(
                            arguments.GetValue(ShardsOption),
                            arguments.GetValue(ShardOption),
                            arguments.GetValue(IsolatedShardsOption),
                            arguments.GetValue(ProveShardsOption)),
                    }),
                    run!,
                    cancellationToken)
                .ConfigureAwait(false))
                .ToOutcome(context.Json, context.Get<IHarnessOutput>().Shown);
        }, JsonAnswer.Ledger(JsonOption));

        return command;
    }
}
