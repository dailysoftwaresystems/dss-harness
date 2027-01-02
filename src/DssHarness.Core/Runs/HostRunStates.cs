using System.Text.Json.Nodes;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Runs;

/// <summary>What a host answered of a run of its own.</summary>
/// <param name="ExitCode">The code its answer ended in; <see langword="null"/> where it did not answer, or in no shape this build reads.</param>
/// <param name="Document">The document <c>read-run-state</c> wrote there, where it answered with success.</param>
/// <param name="Why">Why it told nothing of the run: its own words where it answered; <see langword="null"/> where it told it.</param>
public sealed record HostRunAnswer(int? ExitCode, JsonObject? Document, string? Why);

/// <summary>
/// Reads the runs the hosts of a run ran its legs under, by the one reader of a run's state, run there
/// (<see cref="RunStateService.CommandName"/>): by the host's own process table, its own clock and its own files. Nothing of a
/// run there is attached to, acknowledged or stopped.
/// </summary>
/// <param name="inspector">Finds the host, and its DssHarness.</param>
/// <param name="hostCommands">Starts it.</param>
/// <param name="output">Where a wait on a host is said.</param>
public sealed class HostRunStates(IHostInspector inspector, IHostCommandRunner hostCommands, IHarnessOutput output)
{
    private readonly HostToolAsk _tool = new(inspector, hostCommands, output, RunStateService.CommandName, ["run", "raw"]);

    /// <summary>What <paramref name="host"/> answers of each run asked, each asked in turn over the one reading of the host.</summary>
    /// <param name="context">The tree the run ran in, whose configuration declares the host.</param>
    /// <param name="host">The host, as the run's record names it.</param>
    /// <param name="asked">The tree of the host's each run is in, and what is asked of it after the command's name.</param>
    /// <param name="cancellationToken">Stops the asking, there as well as here.</param>
    internal async Task<IReadOnlyList<HostRunAnswer>> AskAsync(
        HarnessContext context,
        string host,
        IReadOnlyList<(string Tree, IReadOnlyList<string> Arguments)> asked,
        CancellationToken cancellationToken)
        => [.. (await _tool.AskAsync(context, host, asked, cancellationToken).ConfigureAwait(false))
            .Select(answer => new HostRunAnswer(answer.ExitCode, answer.Why is null ? answer.Document : null, answer.Why))];
}
