using System.Globalization;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Legs;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Worktrees;

/// <summary>What the longest path a variant's build makes below its build directory is counted by.</summary>
public enum ReserveSource
{
    /// <summary><c>worktrees.pathBudgetReserve</c>, as <c>config.json</c> declares it.</summary>
    Declared,

    /// <summary>What the last build of the variant in one of the repository's trees here left.</summary>
    Measured,

    /// <summary>What is known of a build that was never made here.</summary>
    Guessed,

    /// <summary>What the build system itself makes in every build and removes again (<see cref="IBuildAdapter.LongestRemoved"/>): longer than what was declared, left or guessed.</summary>
    Removed,
}

/// <summary>The longest path a variant's build is counted to make below its build directory.</summary>
/// <param name="Length">Its length.</param>
/// <param name="Source">What it is counted by.</param>
/// <param name="Variant">The variant, by its directory's name.</param>
/// <param name="Said">Of a measured one, the tree it was measured in; of a guessed one, what the guess is made of; of one removed again, the build system; empty of a declared one.</param>
/// <param name="Shorter">The other of the declared and the measured one, the shorter of the two; null where only one of them is known.</param>
public sealed record CountedReserve(int Length, ReserveSource Source, string Variant, string Said, int? Shorter = null);

/// <summary>What of a build that was never made is known: the longest path it would make below its build directory, and what that is made of.</summary>
/// <param name="Length">The longest path.</param>
/// <param name="Of">What it is made of, as a sentence goes on with it after "a guess, ".</param>
public sealed record UnbuiltReserve(int Length, string Of);

/// <summary>What of a tree a build that was never made there is reckoned from.</summary>
/// <param name="Files">The files the repository tracks, by their paths with forward slashes.</param>
/// <param name="Read">Reads one of them; null where it cannot be.</param>
public sealed record UnbuiltTree(IReadOnlyList<string> Files, Func<string, string?> Read);

/// <summary>
/// The one owner of how long a path below its build directory each variant's build is counted to make, which every check of a path against this machine's limit asks: a worktree's, a run's
/// start and a plan's item, a leg's copy, a sweep's worker, and what <c>init</c> says of the repository where it stands.
/// </summary>
/// <remarks>
/// Never less than what the build system makes in every build and removes again, which no build left shows (<see cref="IBuildAdapter.LongestRemoved"/>), and else the longer of what <c>worktrees.pathBudgetReserve</c> declares and what the last build of that variant left in any of the repository's trees on this machine, which each build records
/// (<see cref="BuildRecord.Deepest"/>): a build known to go deeper than was declared fails there all the same. Where neither is known, what the project's build system says of a build never made
/// (<see cref="IBuildAdapter.Unbuilt"/>), and a refusal says that it is a guess. Never another variant's: one toolchain's paths say nothing of another's. A leg that builds nothing has none.
/// </remarks>
public sealed class PathReserves
{
    private readonly int? _declared;
    private readonly IReadOnlyDictionary<string, (int Length, string Tree)> _measured;
    private readonly IReadOnlyDictionary<string, UnbuiltReserve> _unbuilt;

    /// <summary>What the build system of each variant makes and removes again, with its name.</summary>
    private readonly IReadOnlyDictionary<string, (int Length, string System)> _removed;

    /// <summary>What a declared and a guessed reserve is counted as in place of itself, where a check asks what another would come to.</summary>
    private readonly int? _instead;

    private PathReserves(int? declared, IReadOnlyDictionary<string, (int Length, string Tree)> measured, IReadOnlyDictionary<string, UnbuiltReserve> unbuilt, IReadOnlyDictionary<string, (int Length, string System)>? removed = null, int? instead = null)
        => (_declared, _measured, _unbuilt, _removed, _instead) = (declared, measured, unbuilt, removed ?? new Dictionary<string, (int, string)>(), instead);

    /// <summary>No reserve at all: for a machine that holds no path to a limit, where nothing is read for one.</summary>
    public static PathReserves None { get; } = new(null, new Dictionary<string, (int, string)>(), new Dictionary<string, UnbuiltReserve>());

    /// <summary>The reserves of <paramref name="builds"/>, as what is declared, what was built here and the tree itself say them.</summary>
    /// <param name="settings">The repository's worktree settings.</param>
    /// <param name="builds">Each variant a path is asked for, with the project it builds: null where it builds none.</param>
    /// <param name="config">The whole configuration.</param>
    /// <param name="fileSystem">Reads what each build recorded.</param>
    /// <param name="trees">The repository's trees on this machine, and the copies in them.</param>
    /// <param name="tree">What a build never made here is reckoned from.</param>
    public static PathReserves Of(
        WorktreeSettings settings,
        IEnumerable<(VariantKey Variant, ProjectConfig? Project)> builds,
        HarnessConfig config,
        IFileSystem fileSystem,
        IReadOnlyList<RepositoryTree> trees,
        UnbuiltTree tree)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(builds);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(trees);
        ArgumentNullException.ThrowIfNull(tree);

        var measured = new Dictionary<string, (int Length, string Tree)>(StringComparer.Ordinal);
        var unbuilt = new Dictionary<string, UnbuiltReserve>(StringComparer.Ordinal);
        var removed = new Dictionary<string, (int Length, string System)>(StringComparer.Ordinal);

        foreach (var variant in builds.Where(build => build.Variant.Buildable && build.Project is not null).GroupBy(build => build.Variant.DirectoryName, StringComparer.Ordinal))
        {
            foreach (var type in variant.Select(build => build.Project!.Type))
            {
                if (BuildAdapters.Find(type) is { LongestRemoved: > 0 } system && (!removed.TryGetValue(variant.Key, out var longest) || system.LongestRemoved > longest.Length))
                {
                    removed[variant.Key] = (system.LongestRemoved, system.Program);
                }
            }

            foreach (var one in trees)
            {
                if (BuildRecord.DeepestIn(fileSystem, variant.First().Variant.DirectoryUnder(one.Root)) is { } deepest
                    && (!measured.TryGetValue(variant.Key, out var known) || deepest > known.Length))
                {
                    measured[variant.Key] = (deepest, one.Name);
                }
            }

            if (settings.PathBudgetReserve is null && !measured.ContainsKey(variant.Key))
            {
                foreach (var (key, project) in variant)
                {
                    if (BuildAdapters.Find(project!.Type)?.Unbuilt(config, project, key, tree) is { } guess && (!unbuilt.TryGetValue(variant.Key, out var other) || guess.Length > other.Length))
                    {
                        unbuilt[variant.Key] = guess;
                    }
                }
            }
        }

        return new PathReserves(settings.PathBudgetReserve, measured, unbuilt, removed);
    }

    /// <summary>The reserves of every leg this machine builds, read of the repository's trees here.</summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="gitClient">Lists the worktrees, and the files of a build never made.</param>
    /// <param name="fileSystem">Reads what each build recorded.</param>
    /// <param name="platform">This machine.</param>
    /// <param name="unlisted">Told, in a line, that not every tree could be listed, so a build in one of them measures nothing, and why.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static async Task<PathReserves> ReadAsync(HarnessContext context, IGitClient gitClient, IFileSystem fileSystem, IHostPlatform platform, Action<string> unlisted, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(platform);

        var here = context.Config.Legs.Values.Where(leg => LegTrees.BuildsHere(leg, platform.PlatformKey))
            .Select(leg => (VariantKey.For(context.Config, leg, platform.PlatformKey), VariantKey.ProjectFor(context.Config, leg)))
            .ToList();

        return await ReadAsync(
            context,
            here,
            token => RepositoryTrees.OfThisMachineAsync(context, gitClient, fileSystem, platform, token),
            gitClient,
            fileSystem,
            unlisted,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The reserves of <paramref name="builds"/>, read of the trees <paramref name="trees"/> lists; nothing is listed where none of them builds.</summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="builds">Each variant a path is asked for, with the project it builds.</param>
    /// <param name="trees">Lists the repository's trees on this machine.</param>
    /// <param name="gitClient">Lists the files a build never made is reckoned from.</param>
    /// <param name="fileSystem">Reads what each build recorded.</param>
    /// <param name="unlisted">Told, in a line, that not every tree could be listed, so a build in one of them measures nothing, and why; null where the caller said it already.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static async Task<PathReserves> ReadAsync(
        HarnessContext context,
        IReadOnlyList<(VariantKey Variant, ProjectConfig? Project)> builds,
        Func<CancellationToken, Task<RepositoryTreesFound>> trees,
        IGitClient gitClient,
        IFileSystem fileSystem,
        Action<string>? unlisted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(builds);
        ArgumentNullException.ThrowIfNull(trees);
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentNullException.ThrowIfNull(fileSystem);

        var (config, settings) = (context.Config, context.Config.Worktrees);

        if (!builds.Any(build => build.Variant.Buildable && build.Project is not null))
        {
            return new PathReserves(settings.PathBudgetReserve, new Dictionary<string, (int, string)>(), new Dictionary<string, UnbuiltReserve>());
        }

        var found = await trees(cancellationToken).ConfigureAwait(false);

        if (found.Unlisted is { } why)
        {
            var by = found.Trees.Count(tree => !tree.LegCopy) > 1 ? "in the trees that were listed" : "in the main checkout";

            unlisted?.Invoke($"not every worktree of the repository here could be listed, so how long the paths of a build are is measured by the builds {by} alone: {why.TrimEnd('.')}.");
        }

        var root = context.Layout.MainCheckoutRoot;
        var none = new UnbuiltTree([], _ => null);
        var known = Of(settings, builds, config, fileSystem, found.Trees, none);

        // The files are listed only where a build was never made and nothing is declared: the one case they answer for.
        if (known._unbuilt.Count == 0 || await gitClient.ResolveCommitAsync(root, "HEAD", cancellationToken).ConfigureAwait(false) is not { } head)
        {
            return known;
        }

        var files = await gitClient.ListFilesAtCommitAsync(root, head, cancellationToken).ConfigureAwait(false);

        return Of(settings, builds, config, fileSystem, found.Trees, new UnbuiltTree([.. files.Select(file => file.Text)], Read));

        string? Read(string file)
        {
            var path = Path.Combine(root, file);

            try
            {
                return fileSystem.IsFileOrUnlooked(path) ? fileSystem.ReadAllText(path) : null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // The guess is made of the others: it is said to be one.
                return null;
            }
        }
    }

    /// <summary>These, each declared and each guessed one counted as <paramref name="reserve"/>: what declaring that would come to, for a measured one that is longer still counts.</summary>
    /// <param name="reserve">The reserve asked about.</param>
    public PathReserves With(int reserve) => new(_declared, _measured, _unbuilt, _removed, reserve);

    /// <summary>What <paramref name="variant"/>'s build is counted to make; null where its leg builds nothing.</summary>
    /// <param name="variant">The variant.</param>
    public CountedReserve? For(VariantKey variant)
    {
        ArgumentNullException.ThrowIfNull(variant);

        var name = variant.DirectoryName;
        var guess = _unbuilt.GetValueOrDefault(name);
        (int Length, string Tree)? measured = _measured.TryGetValue(name, out var made) ? made : null;
        var declared = variant.Buildable ? _instead ?? _declared : null;

        var counted = (declared, measured) switch
        {
            ({ } said, { } came) when came.Length > said => new CountedReserve(came.Length, ReserveSource.Measured, name, came.Tree, said),
            ({ } said, { } came) => new(said, ReserveSource.Declared, name, string.Empty, came.Length),
            ({ } said, null) => new(said, ReserveSource.Declared, name, string.Empty),
            (null, { } came) => new(came.Length, ReserveSource.Measured, name, came.Tree),
            _ => guess is null ? null : new CountedReserve(guess.Length, ReserveSource.Guessed, name, guess.Of),
        };

        return _removed.TryGetValue(name, out var always) && always.Length > (counted?.Length ?? 0)
            ? new(always.Length, ReserveSource.Removed, name, always.System, counted?.Length)
            : counted;
    }

    /// <summary>The longest path <paramref name="variant"/>'s build system makes in every build and removes again; 0 where none is known.</summary>
    /// <param name="variant">The variant.</param>
    public int Removed(VariantKey variant)
    {
        ArgumentNullException.ThrowIfNull(variant);

        return _removed.TryGetValue(variant.DirectoryName, out var always) ? always.Length : 0;
    }

    /// <summary>
    /// What a refusal of a path too long says of the reserve <paramref name="counted"/> that made it so, led by a space: how much of it that is, what it was counted by, and what would let the path
    /// fit; empty where no build made it so - a file the tree holds is too deep of itself.
    /// </summary>
    /// <param name="over">What the check answered.</param>
    /// <param name="counted">The reserve the longest path was counted by; null where none was.</param>
    /// <param name="with">The same check with every declared and guessed reserve another: what says that a shorter one mends it.</param>
    public static string Mend(PathBudgetResult over, CountedReserve? counted, Func<int, PathBudgetResult> with)
    {
        ArgumentNullException.ThrowIfNull(over);

        if (counted is null || over.IsWithinBudget)
        {
            return string.Empty;
        }

        var fits = Fits(over, counted, with);
        var length = counted.Length.ToString(CultureInfo.InvariantCulture);

        return counted.Source switch
        {
            ReserveSource.Measured => $" {length} of those characters are the longest path the last build of '{counted.Variant}' made below its build directory, in {counted.Said}"
                + (counted.Shorter is { } less ? $", longer than the {less.ToString(CultureInfo.InvariantCulture)} worktrees.pathBudgetReserve declares" : string.Empty)
                + ": where its names are shorter by now, a build from clean there measures it again.",
            ReserveSource.Removed => $" {length} of those characters are the longest path {counted.Said} itself makes below a build directory in every build and removes again, so no shorter name and no setting of the reserve mends it.",
            ReserveSource.Guessed => $" {length} of those characters are a guess, for no build of '{counted.Variant}' was made on this machine yet: {counted.Said}. Build it once in the main checkout, which measures it"
                + (fits is { } guessed ? $"; or, where no build of yours makes a path longer than {guessed} below its build directory, set worktrees.pathBudgetReserve to {guessed} in config.json, and this fits." : "."),
            _ => (fits is { } shorter
                    ? $" {length} of those characters are worktrees.pathBudgetReserve, the longest path a build makes below its build directory: where no build of yours makes one longer than {shorter}, "
                        + $"set it to {shorter} in config.json, and this fits."
                    : string.Empty)
                + (counted.Shorter is { } came ? $" The longest path the last build of '{counted.Variant}' here made there has {came.ToString(CultureInfo.InvariantCulture)}, where worktrees.pathBudgetReserve declares {length}." : string.Empty),
        };
    }

    /// <summary>The longest reserve declared the path would fit with; null where none lets it fit, and where it fits as it is.</summary>
    /// <param name="over">What the check answered.</param>
    /// <param name="counted">The reserve the longest path was counted by.</param>
    /// <param name="with">The same check with another reserve.</param>
    public static int? Fits(PathBudgetResult over, CountedReserve counted, Func<int, PathBudgetResult> with)
    {
        ArgumentNullException.ThrowIfNull(over);
        ArgumentNullException.ThrowIfNull(counted);
        ArgumentNullException.ThrowIfNull(with);

        if (over.IsWithinBudget || over.Limit is not { } limit)
        {
            return null;
        }

        // The longest path stays under the limit, never at it, as the check itself holds it.
        var fits = counted.Length - (over.RequiredLength - (limit - 1));

        return fits > 0 && with(fits).IsWithinBudget ? fits : null;
    }
}
