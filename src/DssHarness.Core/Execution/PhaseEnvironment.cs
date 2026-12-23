using DssHarness.Core.Platform;

namespace DssHarness.Core.Execution;

/// <summary>The environment a process a leg starts is given, built from the layers that declare it.</summary>
public static class PhaseEnvironment
{
    /// <summary>
    /// <paramref name="layers"/> merged in order, each over the ones before it: a name a later layer
    /// sets is the value the process sees.
    /// </summary>
    /// <param name="layers">From the least specific - the machine's own - to the most.</param>
    /// <remarks>
    /// Names compare as every environment the configuration declares compares them
    /// (<see cref="EnvironmentVariables.ConfiguredNames"/>), so a layer that sets PATH replaces a lower layer's Path rather
    /// than setting a second variable beside it - its spelling along with its value, as the more specific layer is the one
    /// that says what the program reads (<see cref="EnvironmentVariables.Started"/>). Read-only: a variable the harness sets
    /// of its own goes in as the last layer (<see cref="WithOwn"/>), never written into the answer, where a write would keep
    /// a configured spelling of another case.
    /// </remarks>
    public static IReadOnlyDictionary<string, string?> Layered(params IEnumerable<KeyValuePair<string, string>>[] layers)
    {
        ArgumentNullException.ThrowIfNull(layers);

        return EnvironmentVariables.Started(layers.SelectMany(layer => layer).Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value)));
    }

    /// <summary>
    /// <paramref name="environment"/> with the harness's own variables <paramref name="own"/> set over it as its last layer,
    /// each spelt as the harness spells it in place of one the environment holds under another case: a program on a system
    /// that tells spellings apart reads the harness's - a Linux leg configured with <c>ccache_basedir</c> still has the
    /// <c>CCACHE_BASEDIR</c> its build is given. A variable without a value is one the process starts without. Read-only, as
    /// <see cref="Layered"/>'s answer is (<see cref="EnvironmentVariables.Started"/>).
    /// </summary>
    /// <param name="environment">What the process would start with.</param>
    /// <param name="own">The harness's own variables, each name with its value.</param>
    public static IReadOnlyDictionary<string, string?> WithOwn(IEnumerable<KeyValuePair<string, string?>> environment, params KeyValuePair<string, string?>[] own)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(own);

        return EnvironmentVariables.Started(environment.Concat(own));
    }
}
