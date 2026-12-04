using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The isolation of agents' commands as a test gives it: an answer of the test's for every launch and every execution of
/// the agents' work, kept with what each asked - by default none needed for a launch, as for an agent that runs no
/// command, and none asked for an execution (<see cref="NotAsked"/>), so each runs as it would with no isolation at all.
/// </summary>
/// <param name="answer">The answer for a launch, from the configuration and the ground it asked with; none needed where left out.</param>
/// <param name="execution">The answer for an execution, from the configuration and its ground; none asked where left out.</param>
internal sealed class TestIsolation(
    Func<HarnessConfig, AgentPolicyGround, LaunchIsolation>? answer = null,
    Func<HarnessConfig, ExecutionGround, ExecutionIsolation>? execution = null) : IAgentIsolation
{
    /// <summary>Why an execution a test gives no answer for runs under no isolation, as its record says it.</summary>
    public const string NotAsked = "the test asked none";

    /// <summary>Every launch that asked, in order: its ground and its own directory.</summary>
    public List<(AgentPolicyGround Ground, string LaunchDirectory)> Asked { get; } = [];

    /// <summary>Every execution that asked, in order: its ground.</summary>
    public List<ExecutionGround> Executions { get; } = [];

    /// <summary>The places it hides (<see cref="IAgentIsolation.Hidden"/>): none where left out.</summary>
    public IReadOnlyList<IsolatedPath> HiddenPlaces { get; init; } = [];

    /// <summary>
    /// Holds an isolation that hides <paramref name="hidden"/>, each a file where one is there and a directory otherwise, for
    /// what this flow does until the answer is disposed (<see cref="PhaseIsolation"/>).
    /// </summary>
    /// <param name="hidden">The places.</param>
    public static IDisposable Hiding(params string[] hidden)
        => PhaseIsolation.Enter(new ProcessIsolation(
            new PassThroughMechanism(),
            new IsolationProfile([.. hidden.Select(place => new IsolatedPath(place, Directory: !File.Exists(place)))], [])));

    /// <summary>An execution's answer under a mechanism of the test's: <paramref name="mechanism"/>, and a profile that names each of the ground's writable roots.</summary>
    /// <param name="mechanism">The mechanism.</param>
    /// <param name="after">What it answers once it has run (<see cref="IsolationDecision.AfterwardAsync(CancellationToken)"/>); nothing where left out.</param>
    public static TestIsolation Under(IIsolationMechanism mechanism, Func<string?>? after = null)
        => new(execution: (config, ground) => new ExecutionIsolation(
            ground.Kind,
            AgentIsolationMode.Of(config),
            mechanism,
            new IsolationProfile([], [.. ground.WritableRoots.Select(root => new IsolatedWrite(root, Directory: true, Writable: true))]),
            null,
            null) { After = after is null ? null : (_, _) => Task.FromResult(after()) });

    /// <summary>An execution's answer where this machine has no mechanism: refused under required, run outside under preferred.</summary>
    /// <param name="why">Why there is none.</param>
    /// <param name="remedy">What would give one.</param>
    public static TestIsolation UnavailableToExecutions(string why, string remedy)
        => new(execution: (config, ground) => new ExecutionIsolation(ground.Kind, AgentIsolationMode.Of(config), null, null, why, remedy));

    /// <summary>A launch's answer that refuses under the configuration's mode, or runs without under preferred: this machine has no mechanism.</summary>
    /// <param name="why">Why there is none.</param>
    /// <param name="remedy">What would give one.</param>
    public static TestIsolation Unavailable(string why, string remedy)
        => new((config, _) => new LaunchIsolation(AgentIsolationMode.Of(config), null, null, why, remedy));

    /// <inheritdoc/>
    public Task<LaunchIsolation> ForLaunchAsync(HarnessConfig config, AgentPolicyGround ground, string mainCheckout, string launchDirectory, CancellationToken cancellationToken)
    {
        lock (Asked)
        {
            Asked.Add((ground, launchDirectory));
        }

        return Task.FromResult(answer?.Invoke(config, ground) ?? LaunchIsolation.Unneeded(AgentIsolationMode.Of(config)));
    }

    /// <inheritdoc/>
    public Task<ExecutionIsolation> ForExecutionAsync(HarnessConfig config, ExecutionGround ground, string mainCheckout, CancellationToken cancellationToken)
    {
        lock (Executions)
        {
            Executions.Add(ground);
        }

        return Task.FromResult(execution?.Invoke(config, ground) ?? new ExecutionIsolation(ground.Kind, AgentIsolationMode.Of(config), null, null, NotAsked, null));
    }

    /// <inheritdoc/>
    public IReadOnlyList<IsolatedPath> Hidden(HarnessConfig config, string mainCheckout) => HiddenPlaces;
}

/// <summary>A mechanism of a test's: it hands the program its own command line unchanged, recording each, and its profile.</summary>
/// <param name="name">Its name.</param>
/// <param name="version">Its version.</param>
/// <param name="holdsEveryCase">Whether its rules hold a place under every spelling a file system that ignores case reaches it by.</param>
internal sealed class PassThroughMechanism(string name = "test", string version = "1.0", bool holdsEveryCase = true) : IIsolationMechanism
{
    /// <summary>Every profile it was asked to start a program in, in order.</summary>
    public List<IsolationProfile> Profiles { get; } = [];

    /// <summary>What it was asked to start, its program first, in order.</summary>
    public List<IReadOnlyList<string>> Commands { get; } = [];

    /// <inheritdoc/>
    public string Name => name;

    /// <inheritdoc/>
    public string Version => version;

    /// <inheritdoc/>
    public bool HoldsEveryCase => holdsEveryCase;

    /// <inheritdoc/>
    public bool Scoped => false;

    /// <inheritdoc/>
    public string? Leaves { get; init; }

    /// <summary>Whether it holds a rule at a file that is not there; a test's default holds, as macOS's sandbox and MXC's container do.</summary>
    public bool HoldsAnAbsentFile { get; init; } = true;

    /// <inheritdoc/>
    public string? AnchorCost { get; init; }

    /// <inheritdoc/>
    public bool OwnTemp { get; init; }

    /// <inheritdoc/>
    public bool TakesHandedCommands { get; init; } = true;

    /// <inheritdoc/>
    public string? Unnested { get; init; }

    /// <inheritdoc/>
    public (string Program, IReadOnlyList<string> Arguments) Command(IsolationProfile profile, string program, IReadOnlyList<string> arguments)
    {
        lock (Profiles)
        {
            Profiles.Add(profile);
            Commands.Add([program, .. arguments]);
        }

        return (program, arguments);
    }
}

/// <summary>
/// The machine as it is, but for its home, which is a test's own: what the user's git configuration is read under; and its
/// account's home as the system keeps it, the same one unless a test gives another - what the place locks and the records
/// of what each launch's work writes are kept below.
/// </summary>
/// <param name="home">The home.</param>
/// <param name="account">The account's home as the system keeps it, where it is not <paramref name="home"/>.</param>
internal sealed class HomedPlatform(string home, string? account = null) : IHostPlatform
{
    private readonly HostPlatform _machine = new();

    /// <inheritdoc/>
    public PlatformId Current => _machine.Current;

    /// <inheritdoc/>
    public string PlatformKey => _machine.PlatformKey;

    /// <inheritdoc/>
    public string Processor => _machine.Processor;

    /// <inheritdoc/>
    public string HomeDirectory => home;

    /// <inheritdoc/>
    public string? AccountHome => account ?? home;

    /// <inheritdoc/>
    public bool IsPrivilegedProcess => false;

    /// <inheritdoc/>
    public StringComparison PathComparison => _machine.PathComparison;

    /// <inheritdoc/>
    public int? MaxPathLength => _machine.MaxPathLength;

    /// <inheritdoc/>
    public MachineIdentity MachineId => _machine.MachineId;

    /// <inheritdoc/>
    public string ExecutableName(string command) => _machine.ExecutableName(command);
}

/// <summary>
/// The machine as it is, but said to be another system: what the isolation's probe is asked on, whatever runs the test; its
/// account's home the test process's own (<see cref="TestHost.AccountHome"/>), so nothing is kept in the machine user's.
/// </summary>
/// <param name="current">The system it is said to be.</param>
internal sealed class SaidPlatform(PlatformId current) : IHostPlatform
{
    private readonly HostPlatform _machine = new();

    /// <inheritdoc/>
    public PlatformId Current => current;

    /// <inheritdoc/>
    public string PlatformKey => _machine.PlatformKey;

    /// <inheritdoc/>
    public string Processor => _machine.Processor;

    /// <inheritdoc/>
    public string HomeDirectory => _machine.HomeDirectory;

    /// <inheritdoc/>
    public string? AccountHome => TestHost.AccountHome;

    /// <inheritdoc/>
    public bool IsPrivilegedProcess => false;

    /// <inheritdoc/>
    public StringComparison PathComparison => _machine.PathComparison;

    /// <inheritdoc/>
    public int? MaxPathLength => _machine.MaxPathLength;

    /// <inheritdoc/>
    public MachineIdentity MachineId => _machine.MachineId;

    /// <inheritdoc/>
    public string ExecutableName(string command) => _machine.ExecutableName(command);
}

/// <summary>A platform of a test's: the one answer it gives every probe, and how many times it was asked.</summary>
/// <param name="answer">The answer.</param>
internal sealed class FixedIsolationPlatform(IsolationAvailability answer) : IIsolationPlatform
{
    /// <summary>The trees each probe was asked for.</summary>
    public List<string> Probed { get; } = [];

    /// <inheritdoc/>
    public Task<IsolationAvailability> ProbeAsync(string tree, CancellationToken cancellationToken)
    {
        Probed.Add(tree);
        return Task.FromResult(answer);
    }
}
