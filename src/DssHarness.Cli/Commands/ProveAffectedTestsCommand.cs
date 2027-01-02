using System.CommandLine;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness prove-affected-tests</c>.</summary>
internal static class ProveAffectedTestsCommand
{
    internal const string Name = AffectedProof.CommandName;

    private static readonly Option<string[]> LegsOption = LegSelectionOption.Create();

    private static readonly Option<string[]> ArmsOption = new("--arms")
    {
        Description = "Only these arms of the registry, by id: --arms a,b or --arms a b. Without it, every arm.",
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Write the per-leg ledger as JSON, each arm's proof beneath its leg.",
    };

    private static readonly Option<bool> ForceLockOption = new("--force-lock")
    {
        Description = "Take a lock another run held as this command began; one taken since is met as without it. Always a human decision.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Prove that the tests a work item's changes select miss none its changes break: for each selected leg and each arm "
            + "of the registry, make the arm's change in the leg's own copy, select its tests as a run selects an item's, run "
            + "them and then every test, and judge whether every test the arm reddened ran in the selection.");

        command.Options.Add(LegsOption);
        command.Options.Add(ArmsOption);
        command.Options.Add(JsonOption);
        command.Options.Add(ForceLockOption);
        command.Options.Add(DispatchOptions.Here);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, run, cancellationToken) =>
        {
            var arguments = context.ParseResult;

            return (await context.Get<IAffectedProofLegs>()
                .RunAsync(
                    new AffectedProofRequest
                    {
                        Directory = context.Directory,
                        LegNames = arguments.GetResult(LegsOption) is { Implicit: false }
                            ? arguments.GetValue(LegsOption) ?? []
                            : null,
                        ArmNames = arguments.GetResult(ArmsOption) is { Implicit: false }
                            ? arguments.GetValue(ArmsOption) ?? []
                            : null,
                        ForceLock = LockForces.Of(arguments.GetValue(ForceLockOption)),
                        Json = context.Json,
                        BringsLeftBack = true,
                        Here = arguments.GetValue(DispatchOptions.Here),
                    },
                    run!,
                    cancellationToken)
                .ConfigureAwait(false))
                .ToOutcome(context.Json, context.Get<IHarnessOutput>().Shown);
        }, JsonAnswer.Ledger(JsonOption));

        return command;
    }
}
