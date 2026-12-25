using System.Globalization;
using DssHarness.Core.Build;
using DssHarness.Core.Commands;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>A leg whose tests something runs in shards.</summary>
/// <param name="Leg">The leg.</param>
/// <param name="Shards">How many it runs them in.</param>
public sealed record LegAsked(string Leg, int Shards);

/// <summary>
/// Legs one way of splitting tests is for: they take the same test settings, and run the same program with the same
/// arguments where they say to start it.
/// </summary>
/// <param name="Legs">
/// Each leg that a way for those asked for would be used by: those asked for, in the order they were, and then each other
/// one on a system one of those is on, as they are declared.
/// </param>
/// <param name="Invocation">Their test invocation, as the first of them merges it.</param>
/// <param name="Shards">The largest count any of them was asked for.</param>
/// <param name="Serving">The strategies of this build that would split their tests (<see cref="TestShardStrategies.Serving"/>).</param>
public sealed record LegsAlike(
    IReadOnlyList<SelectedLeg> Legs,
    ResolvedTestInvocation Invocation,
    int Shards,
    IReadOnlyList<ITestShardStrategy> Serving)
{
    /// <summary>The first of them, which was asked for and names them all.</summary>
    public string Leg => Legs[0].Name;

    /// <summary>Whether nothing says how their tests are split: no strategy would, or more than one might.</summary>
    public bool Unsharded => Serving.Count != 1;
}

/// <summary>
/// The legs whose tests are asked to run in shards that nothing says how to split, and how a way is built for them. The one
/// owner of which they are: a run's <c>orient</c> step, the check of a workflow, the step that writes a way and the
/// refusal of a run asked to split them each ask here.
/// </summary>
/// <remarks>
/// Read from the configuration and the tree, with nothing built and no host asked, so it is known before a run begins. What
/// each strategy is told its runner by (<see cref="ITestShardStrategy.Matches"/>) is known there: the program, its
/// arguments as they are written, and the files where it starts.
/// </remarks>
public static class UnshardedLegs
{
    /// <summary>The shipped workflow that builds a way to split a leg's tests.</summary>
    public const string Workflow = "shard-tests";

    /// <summary>The input of it that names the leg.</summary>
    public const string LegInput = "leg";

    /// <summary>The input of it that says how many shards its tests are to run as.</summary>
    public const string ShardsInput = "shards";

    /// <summary>How a way to run <paramref name="leg"/>'s tests as <paramref name="shards"/> shards is built, as a sentence of its own.</summary>
    /// <param name="leg">The leg.</param>
    /// <param name="shards">How many shards.</param>
    public static string Way(string leg, int shards)
        => $"To build a way, declare the workflow '{Workflow}' in config.json's workflows and have '{ToolPackage.Command} {InitService.CommandName}' "
            + $"write its files, unless both are done, then run '{ToolPackage.Command} {FlowService.RunCommand} {Workflow} --input {LegInput}={leg} "
            + $"--input {ShardsInput}={shards.ToString(CultureInfo.InvariantCulture)}'.";

    /// <summary>
    /// The legs of <paramref name="asked"/> that nothing says how to split, those one way would serve together, in the
    /// order they were first asked for.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the legs are read against.</param>
    /// <param name="files">Reads the tree.</param>
    /// <param name="asked">The legs asked for, and how many shards each time.</param>
    public static IReadOnlyList<LegsAlike> Of(HarnessConfig config, string tree, IFileSystem files, IEnumerable<LegAsked> asked)
        => [.. Alike(config, tree, files, asked).Where(legs => legs.Unsharded)];

    /// <summary>
    /// Every leg of <paramref name="asked"/> that runs tests, whatever splits them, those alike together, in the order they
    /// were first asked for, each with the others its way would be used by: a way is kept in the settings they take, for
    /// the systems of the legs asked for, so every leg that takes them there runs its tests by it. A leg the configuration
    /// does not declare, and one with no tests to run, is passed over: what runs it refuses it.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the legs are read against.</param>
    /// <param name="files">Reads the tree.</param>
    /// <param name="asked">The legs asked for, and how many shards each time.</param>
    public static IReadOnlyList<LegsAlike> Alike(HarnessConfig config, string tree, IFileSystem files, IEnumerable<LegAsked> asked)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(asked);

        var wanted = asked
            .GroupBy(one => one.Leg, StringComparer.OrdinalIgnoreCase)
            .Select((one, at) => (Leg: one.Key, Wanted: new Wanted(at, one.Max(asking => asking.Shards))))
            .ToDictionary(one => one.Leg, one => one.Wanted, StringComparer.OrdinalIgnoreCase);
        var tested = new List<Tested>();

        foreach (var (name, leg) in config.Legs)
        {
            if (TestInvocationResolver.SettingsFor(config, leg, VariantKey.ProjectFor(config, leg)) is { } settings
                && TestInvocationResolver.InvocationFor(settings, leg.Os) is { Runner.Length: > 0 } invocation)
            {
                tested.Add(new Tested(new SelectedLeg(name, leg), settings, invocation, wanted.GetValueOrDefault(name)));
            }
        }

        return
        [
            .. tested
                .GroupBy(leg => (leg.Settings, leg.Invocation.Runner, Arguments: string.Join('\n', leg.Invocation.Args), leg.Invocation.WorkingDirectory, Form: ShardForms.Written(leg.Invocation.Shard)))
                .Select(alike => (All: alike, Asked: alike.Where(leg => leg.Wanted is not null).OrderBy(leg => leg.Wanted!.At).ToList()))
                .Where(alike => alike.Asked.Count > 0)
                .OrderBy(alike => alike.Asked[0].Wanted!.At)
                .Select(alike => Together(config, tree, files, alike.All, alike.Asked)),
        ];
    }

    private static LegsAlike Together(HarnessConfig config, string tree, IFileSystem files, IEnumerable<Tested> all, IReadOnlyList<Tested> asked)
    {
        var first = asked[0];
        var systems = asked.Select(leg => leg.Leg.Leg.Os).ToHashSet(PlatformNames.Comparer);

        return new LegsAlike(
            [.. asked.Concat(all.Where(leg => leg.Wanted is null && systems.Contains(leg.Leg.Leg.Os))).Select(leg => leg.Leg)],
            first.Invocation,
            asked.Max(leg => leg.Wanted!.Shards),
            TestShardStrategies.Serving(TestShardStrategies.All, TestsOf(config, tree, files, first.Leg.Leg, first.Invocation)));
    }

    /// <summary>
    /// The strategies of this build that serve the runner of <paramref name="leg"/>'s tests
    /// (<see cref="TestShardStrategies.Serving"/>), as far as is known before it is placed and built;
    /// <see langword="null"/> where it has no tests to run.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the leg is read against.</param>
    /// <param name="files">Reads the tree.</param>
    /// <param name="leg">The leg.</param>
    public static IReadOnlyList<ITestShardStrategy>? ServingOf(HarnessConfig config, string tree, IFileSystem files, LegConfig leg)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(leg);

        return TestInvocationResolver.SettingsFor(config, leg, VariantKey.ProjectFor(config, leg)) is { } settings
            && TestInvocationResolver.InvocationFor(settings, leg.Os) is { Runner.Length: > 0 } invocation
            ? TestShardStrategies.Serving(TestShardStrategies.All, TestsOf(config, tree, files, leg, invocation))
            : null;
    }

    /// <summary>The leg's tests, as far as they are known before it is placed and built.</summary>
    private static SplitTests TestsOf(HarnessConfig config, string tree, IFileSystem files, LegConfig leg, ResolvedTestInvocation invocation)
        => new()
        {
            Invocation = invocation,
            Command = new TestCommand(invocation.Runner, invocation.Args, invocation.Env, WorkingDirectory: null),
            Results = tree,
            Start = TestInvocationResolver.StartDirectory(WorkingDirectoryOf(config, tree, leg, invocation), tree),

            // Before the build nothing says where dotnet test starts the leg's test applications.
            ApplicationsStart = null,
            Tree = tree,
            Platform = leg.Os,
            Files = files,
            Variable = name => invocation.Env.TryGetValue(name, out var set) ? set : null,
            Variables = () => invocation.Env.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value)),
        };

    /// <summary>
    /// Where the leg's tests start; null, for the tree's root, where they say none, or name what only a placed leg has.
    /// </summary>
    private static string? WorkingDirectoryOf(HarnessConfig config, string tree, LegConfig leg, ResolvedTestInvocation invocation)
    {
        try
        {
            return TestInvocationResolver.WorkingDirectoryFor(invocation, new LegPaths(tree, VariantKey.For(config, leg, leg.Os).DirectoryUnder(tree)));
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught))
        {
            return null;
        }
    }

    /// <summary>That a leg was asked for.</summary>
    /// <param name="At">Where it stands among those asked for.</param>
    /// <param name="Shards">The largest count it was asked for.</param>
    private sealed record Wanted(int At, int Shards);

    /// <summary>A leg that runs tests.</summary>
    /// <param name="Leg">The leg.</param>
    /// <param name="Settings">The settings it takes.</param>
    /// <param name="Invocation">What they come to on its system.</param>
    /// <param name="Wanted">That it was asked for; <see langword="null"/> where it was not.</param>
    private sealed record Tested(SelectedLeg Leg, TestConfig Settings, ResolvedTestInvocation Invocation, Wanted? Wanted);
}
