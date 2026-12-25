using DssHarness.Core.Platform;

namespace DssHarness.Core.Configuration;

/// <summary>
/// How a test invocation's tests are run in shards, in its own runner's terms, where the harness knows no way to split
/// them: how the runner lists them, and how it is given the ones a shard runs. The shard builder finds it and the engine
/// writes it, once its shards were shown to run what the whole command runs; nobody needs to write one by hand. An
/// invocation that has one is split by it and by nothing else, whatever its runner is
/// (<see cref="Testing.Shards.ConfiguredShardStrategy"/>).
/// </summary>
public sealed class ShardForm
{
    /// <summary>
    /// What follows the invocation's whole command, its filters, exclusions and labels among it, to have the runner print
    /// each test that command chooses, run none of them, and exit 0. Required, and no name is filled in here. Each line
    /// that is not blank is one test, by the name its report gives it, or the unit it can be run in, a tab and that name,
    /// and then may be a tab and the test's file from where the tests start, which says which unit holds a test a change
    /// reaches (<see cref="Testing.Shards.TestUnit.Sources"/>) where every line names one. A line's tabs part its columns, so
    /// a name holds none.
    /// </summary>
    /// <remarks>
    /// It is the runner that lists them, never a file somebody keeps: nothing in an ordinary run shows that the list names
    /// every test there is, and one it leaves out runs in no shard.
    /// </remarks>
    public List<string>? List { get; init; }

    /// <summary>
    /// What follows the invocation's command in each shard, after <see cref="Report"/>. May name <c>{units}</c>, the whole
    /// path of a file that holds the shard's units, one to a line, as the list names them; <c>{shard}</c>, which shard it
    /// is, from 1; and <c>{shards}</c>, how many there are.
    /// </summary>
    public List<string>? Run { get; init; }

    /// <summary>
    /// Variables set over the invocation's own, for a runner that reads them. A value may name what <see cref="Run"/>'s
    /// may, and <c>{resultsDir}</c>, the directory the process's own report goes under; one of the two names
    /// <c>{units}</c>. One that does not is set for the whole command too, where the shards are shown to run what it does.
    /// </summary>
    public EnvironmentVariables? Env { get; init; }

    /// <summary>
    /// What follows the invocation's command to have the runner write its report, where neither its args nor
    /// <see cref="Env"/> do: in each shard, and for the whole command where the shards are shown to run what it does. May
    /// name <c>{resultsDir}</c> alone.
    /// </summary>
    public List<string>? Report { get; init; }
}
