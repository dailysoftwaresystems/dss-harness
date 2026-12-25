namespace DssHarness.Core.Platform;

/// <summary>
/// What a leg's host gives every process the leg starts, beneath its command's own, held as the two layers it is made of
/// and nothing else: what its host declares under <c>env</c> (<see cref="Configured"/>), and what the developer
/// environment its toolchain names set up over that, on the machine that runs it (<see cref="Developer"/>). Every other
/// view is derived from those two, here alone: the environment itself (<see cref="Whole"/>), and what of it is still as
/// configured (<see cref="HeldAsConfigured"/>), which a leg tool's run in the tree hands through the commit. Made by the
/// leg as it was placed alone (<see cref="Runs.PlacedLeg.LegEnvironment"/>), and carried whole by its build's, its tests'
/// and its runner's requests, so none pairs one view with another by hand.
/// </summary>
public sealed class LegEnvironment
{
    private readonly EnvironmentVariables _configured;
    private readonly EnvironmentVariables _developer;
    private readonly EnvironmentVariables _whole;
    private readonly EnvironmentVariables _held;

    /// <summary>A leg's environment of these two layers.</summary>
    /// <param name="configured">What its host declares under <c>env</c>.</param>
    /// <param name="developer">What the developer environment its toolchain names set up; empty where none was.</param>
    internal LegEnvironment(IEnumerable<KeyValuePair<string, string>> configured, IEnumerable<KeyValuePair<string, string>> developer)
    {
        ArgumentNullException.ThrowIfNull(configured);
        ArgumentNullException.ThrowIfNull(developer);

        _configured = new(configured);
        _developer = new(developer);

        // The developer environment over the host's rather than beneath it, because it was set up under the host's: a PATH
        // it put Visual Studio's directories ahead of already holds the one the host declares, and ranked beneath it that
        // PATH would lose them.
        _whole = new([.. _configured, .. _developer]);
        _held = _whole.Holding(_configured);
    }

    /// <summary>The environment of a leg its host gives nothing: what a request carries where none is said.</summary>
    public static LegEnvironment None { get; } = new([], []);

    /// <summary>What its host declares under <c>env</c>, as configured: what a build records it was given.</summary>
    public IReadOnlyDictionary<string, string> Configured => _configured;

    /// <summary>What the developer environment its toolchain names set up on the machine that runs it; empty where none was.</summary>
    public IReadOnlyDictionary<string, string> Developer => _developer;

    /// <summary>The environment every process the leg starts is given beneath its command's own: <see cref="Configured"/>, with <see cref="Developer"/> over it.</summary>
    public IReadOnlyDictionary<string, string> Whole => _whole;

    /// <summary>
    /// What of <see cref="Whole"/> is still as configured: each variable its host declares that it holds as declared - none
    /// the developer environment set otherwise - by its name and its value as configured (<see cref="EnvironmentVariables.Holding"/>).
    /// What a leg tool's run in the tree hands a step, a test runner and a build through the commit, laid over
    /// <see cref="Whole"/> (<see cref="Repository.CommittedHarness.HandedVariables"/>); a value the developer environment
    /// set is the machine's, handed as it is - so a Visual Studio leg's PATH keeps the compiler it found.
    /// </summary>
    public IReadOnlyDictionary<string, string> HeldAsConfigured => _held;
}
