using DssHarness.Core.Results;

namespace DssHarness.Core.Configuration;

/// <summary>
/// Whether a runner is declared, and which: the one question the command, its run checks and an agent's
/// <c>run_runner</c> call ask alike.
/// </summary>
public static class RunnerSelection
{
    /// <summary>
    /// The name of the runner <paramref name="runnerName"/> names, as the configuration declares it - its case as declared.
    /// </summary>
    /// <param name="config">The configuration.</param>
    /// <param name="runnerName">The name as it was given, blank included: a runner nobody declared, refused as one.</param>
    /// <exception cref="HarnessException">No runner of that name is declared (<see cref="HarnessExit.UsageError"/>).</exception>
    public static string NameOf(HarnessConfig config, string runnerName)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(runnerName);

        return DeclaredName.In(config.PredefinedRunners.Keys, runnerName)
            ?? throw new HarnessException(
                HarnessExit.UsageError,
                DeclaredName.NotDeclared(runnerName, "predefinedRunners", config.PredefinedRunners.Keys));
    }

    /// <summary>The runner <paramref name="runnerName"/> names, as the configuration declares it.</summary>
    /// <param name="config">The configuration.</param>
    /// <param name="runnerName">The name as it was given, blank included: a runner nobody declared, refused as one.</param>
    /// <exception cref="HarnessException">No runner of that name is declared (<see cref="HarnessExit.UsageError"/>).</exception>
    public static RunnerConfig Resolve(HarnessConfig config, string runnerName)
    {
        var name = NameOf(config, runnerName);

        return config.PredefinedRunners[name];
    }
}
