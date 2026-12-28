using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// What an ask comes to on a leg before it is built, read from the configuration and the tree by what serves the leg's
/// runner (<see cref="UnshardedLegs.ServingOf"/>): the one owner of it for a flow's test step and the command.
/// </summary>
public static class AffectedRunners
{
    /// <summary>
    /// Whether one of <paramref name="legs"/> has its tests run by a runner whose units start programs
    /// (<see cref="ITestShardStrategy.StartsPrograms"/>), or by a program a build of CMake's makes (<see cref="AsksItsBuild(string?, IReadOnlyList{ITestShardStrategy})"/>): the files such a program is made of are asked of the graph then
    /// (<see cref="AffectedAnswer.Files"/>), and never else.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the legs are read against.</param>
    /// <param name="files">Reads the tree.</param>
    /// <param name="legs">The legs the ask is made for, of <paramref name="config"/>, the configuration that selected them; every one of its legs where none is said.</param>
    public static bool StartPrograms(HarnessConfig config, string tree, IFileSystem files, IEnumerable<LegConfig>? legs = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        return (legs ?? config.Legs.Values).Any(leg => UnshardedLegs.ServingOf(config, tree, files, leg) is { } serving && (serving is [{ StartsPrograms: true }] || AsksItsBuild(config, leg, serving)));
    }

    /// <summary>
    /// Whether the tests of <paramref name="leg"/> are a program's own that a build of CMake's makes (<see cref="IOwnOptions"/>), so what a command of that build takes in, or how it is made, may
    /// have them run where no test the graph knows is reached: which it does, that build says.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="serving">The strategies that serve its runner.</param>
    private static bool AsksItsBuild(HarnessConfig config, LegConfig leg, IReadOnlyList<ITestShardStrategy> serving)
        => VariantKey.ProjectFor(config, leg) is { } project && AsksItsBuild(project.Type, serving);

    /// <summary>Whether the tests of a leg of a project of <paramref name="type"/>, whose runner <paramref name="serving"/> serve, are a program's own that a build of CMake's makes.</summary>
    /// <param name="type">The project's type.</param>
    /// <param name="serving">The strategies that serve the leg's runner.</param>
    internal static bool AsksItsBuild(string? type, IReadOnlyList<ITestShardStrategy> serving) => type == "cmake" && serving is [IOwnOptions];

    /// <summary>
    /// <paramref name="ask"/> as <paramref name="leg"/> is given it: where changed files of a language whose tool was lacking are in
    /// no project the graph reads (<see cref="AffectedAnswer.Unstated"/>), whole on a leg whose project's adapter builds the language, or,
    /// where the adapter says no language, whose project's folder holds one of them; on any other it is said and chooses nothing, whatever other legs the configuration has.
    /// </summary>
    /// <param name="ask">The ask.</param>
    /// <param name="config">The whole configuration.</param>
    /// <param name="leg">The leg.</param>
    public static AffectedAsk OnLeg(AffectedAsk ask, HarnessConfig config, LegConfig leg)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(leg);

        var whole = ask.Answer.Unstated.Where(unstated => MayBuild(config, leg, unstated)).Select(unstated => unstated.Doubt).ToHashSet();

        return whole.Count == 0 ? ask
            : ask with { Answer = ask.Answer with { Doubts = [.. ask.Answer.Doubts.Select((doubt, at) => whole.Contains(at) ? doubt with { Unbounded = true } : doubt)] } };
    }

    private static bool MayBuild(HarnessConfig config, LegConfig leg, AffectedUnstated unstated)
    {
        if (VariantKey.ProjectFor(config, leg) is not { } project)
        {
            return false;
        }

        if (LanguagesOf(project.Type) is { Count: > 0 } languages)
        {
            return unstated.Languages.Intersect(languages, StringComparer.Ordinal).Any();
        }

        var folder = CodeGraphIds.Clean(CodeGraphIds.Slashed(project.Path)!);
        return unstated.Files.Any(file => folder is "." or "" || file.StartsWith(folder + "/", StringComparison.Ordinal));
    }

    /// <summary>The languages a project of <paramref name="type"/> builds, by their implementations' names in the codebase graph; none where its type does not say.</summary>
    private static IReadOnlyList<string> LanguagesOf(string type) => type switch
    {
        "cmake" => ["c", "cpp"],
        "dotnet" => ["csharp", "razor"],
        "dart" => ["dart"],
        _ => [],
    };

    /// <summary>
    /// Whether <paramref name="ask"/> selects nothing on <paramref name="leg"/>, so it is not built
    /// (<see cref="AffectedAsk.SelectsNothingOf"/>). A leg with no tests to run selects nothing of any. One whose tests are a program its build makes is asked first (<see cref="AsksItsBuild(AffectedAsk, HarnessConfig, string, IFileSystem, LegConfig)"/>).
    /// </summary>
    /// <param name="ask">The ask.</param>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the leg runs in.</param>
    /// <param name="files">Reads the tree.</param>
    /// <param name="leg">The leg.</param>
    public static bool SelectsNothing(AffectedAsk ask, HarnessConfig config, string tree, IFileSystem files, LegConfig leg)
        => Selecting(ask, config, tree, files, leg) == Selected.Nothing;

    /// <summary>
    /// Whether <paramref name="ask"/> selects nothing on <paramref name="leg"/> but for what the leg's own build may say: its tests are a program that build makes, and a changed file may make it otherwise by
    /// more than a compile (<see cref="IBuildService.MayMakeOtherwiseAsync"/>). Where that is not so, the leg is not built.
    /// </summary>
    /// <param name="ask">The ask.</param>
    /// <param name="config">The whole configuration.</param>
    /// <param name="tree">The tree the leg runs in.</param>
    /// <param name="files">Reads the tree.</param>
    /// <param name="leg">The leg.</param>
    public static bool AsksItsBuild(AffectedAsk ask, HarnessConfig config, string tree, IFileSystem files, LegConfig leg)
        => Selecting(ask, config, tree, files, leg) == Selected.ItsBuildSays;

    private enum Selected
    {
        Something,
        Nothing,
        ItsBuildSays,
    }

    private static Selected Selecting(AffectedAsk ask, HarnessConfig config, string tree, IFileSystem files, LegConfig leg)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ask = OnLeg(ask, config, leg);

        // What the graph selects something of, and what changed nothing, is told without a look at the leg.
        if (!ask.SelectsNothing)
        {
            return Selected.Something;
        }

        if (ask.Answer.Changes.Count == 0 || UnshardedLegs.ServingOf(config, tree, files, leg) is not { } serving)
        {
            return Selected.Nothing;
        }

        return !ask.SelectsNothingOf(serving) ? Selected.Something
            : ask.Before.Count > 0 && AsksItsBuild(config, leg, serving) ? Selected.ItsBuildSays : Selected.Nothing;
    }
}
