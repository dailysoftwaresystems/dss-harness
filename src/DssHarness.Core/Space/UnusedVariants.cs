using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>Variants no leg names any more, as the machine whose settings they were of asks a host to remove what a copy there keeps of them.</summary>
/// <param name="Path">Where the host keeps the copy, as the asking machine recorded it.</param>
/// <param name="Variants">The variants, by their directories' names (<see cref="VariantKey.DirectoryName"/>).</param>
public sealed record UnusedInCopy(string Path, IReadOnlyList<string> Variants)
{
    /// <summary>The copies as the one argument a host is asked with.</summary>
    /// <param name="copies">The copies.</param>
    public static string Written(IEnumerable<UnusedInCopy> copies)
        => new JsonArray([.. copies.Select(copy => (JsonNode)new JsonObject { ["path"] = copy.Path, ["variants"] = new JsonArray([.. copy.Variants.Select(variant => JsonValue.Create(variant))]) })]).ToText();

    /// <summary>The copies <see cref="Written"/> wrote; <see langword="null"/> where <paramref name="text"/> is no such text.</summary>
    /// <param name="text">The argument.</param>
    public static IReadOnlyList<UnusedInCopy>? Read(string text)
    {
        try
        {
            if (JsonDepth.ParseNode(text) is not JsonArray copies)
            {
                return null;
            }

            var read = new List<UnusedInCopy>();

            foreach (var copy in copies)
            {
                if (copy is not JsonObject told || told["path"] is not JsonValue path || !path.TryGetValue<string>(out var place) || told["variants"] is not JsonArray named)
                {
                    return null;
                }

                var variants = named.Select(one => one is JsonValue value && value.TryGetValue<string>(out var name) ? name : null).ToList();

                if (variants.Contains(null))
                {
                    return null;
                }

                read.Add(new UnusedInCopy(place, [.. variants.OfType<string>()]));
            }

            return read;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Takes away what builds of variants no leg names any more left in copies this tool made: the copies legs worked in, the workers of
/// sweeps, and the builds in a copy a sync made on a host. A build in any other tree is told and left, for a person may have put a file
/// of their own beside what the build wrote, and nothing says which is whose: it goes only as they choose it (<c>free-disk</c>).
/// Each is told by a record of this tool's own - the record its build keeps in it, the marker of a synced copy, or this machine's
/// record of what it had built on a host - never by a search, and each by its one owner, which looks again whether anything holds it.
/// A variant any leg names, of whatever machine, in the settings of the main checkout or of the tree itself, stays: the next run
/// builds in what it left. So does one used within a day, for the settings may be of a branch the person leaves again; and of a tree
/// whose settings do not read, or name no leg at all, nothing is taken. Nor is anything of an agent's tree, here or on a host: a run that is
/// not done keeps all it holds, and what an agent's tree holds goes with the agent.
/// </summary>
/// <param name="contextLoader">Reads each tree's settings.</param>
/// <param name="trees">Lists the repository's trees here.</param>
/// <param name="builds">Finds and removes the build directories.</param>
/// <param name="copies">Finds and removes the copies of legs and sweeps.</param>
/// <param name="variants">What this machine had built on hosts.</param>
/// <param name="record">Which copies hosts keep.</param>
/// <param name="synced">Tells a copy a sync made on this machine from any other folder.</param>
/// <param name="places">Tells a place of this machine as another spelt it.</param>
/// <param name="fileSystem">Looks for a copy.</param>
/// <param name="inspector">Finds a host, and its DssHarness.</param>
/// <param name="hostCommands">Starts it.</param>
/// <param name="output">Where a wait on a host is said.</param>
/// <param name="clock">When it is now.</param>
public sealed class UnusedVariants(
    IHarnessContextLoader contextLoader,
    IRepositoryTrees trees,
    BuildsSpace builds,
    KeptCopiesSpace copies,
    HostVariantRecord variants,
    HostCopyRecord record,
    SyncedCopiesSpace synced,
    HostPlaces places,
    IFileSystem fileSystem,
    IHostInspector inspector,
    IHostCommandRunner hostCommands,
    IHarnessOutput output,
    TimeProvider clock)
{
    /// <summary>The option a host is asked by.</summary>
    public const string Option = "--unused";

    /// <summary>How long a variant must not have been used.</summary>
    public static readonly TimeSpan Unused = TimeSpan.FromDays(1);

    /// <summary>Why a build in a tree that is no copy of this tool's is left.</summary>
    internal static readonly string InAPersonsTree = $"no leg names its variant any more, and a file of yours may lie in it: it goes only where you choose it in '{ToolPackage.Command} {FreeDiskService.CommandName}'";

    private readonly HostToolAsk _tool = new(inspector, hostCommands, output, FreeDiskService.CommandName, ["removals"]);

    /// <summary>Takes away what the repository's trees on this machine keep of such variants in copies of the tool's, and tells each build of one in the trees themselves.</summary>
    /// <param name="context">The repository.</param>
    /// <param name="only">The trees to look in; every one of the repository's where left out.</param>
    /// <param name="cancellationToken">Stops it between two of them.</param>
    public async Task<IReadOnlyList<SpaceRemoval>> TakeHereAsync(HarnessContext context, IReadOnlyList<RepositoryTree>? only, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var taken = new List<SpaceRemoval>();

        foreach (var tree in (only ?? (await trees.HereAsync(context, here: null, cancellationToken).ConfigureAwait(false)).Trees).Where(tree => !tree.LegCopy && !IsAgents(context, tree.Root)))
        {
            if (await NamedAsync(context, tree.Root, cancellationToken).ConfigureAwait(false) is not { } named)
            {
                continue;
            }

            var keys = named.Select(VariantKey.CopyKeyOf).ToHashSet(StringComparer.Ordinal);

            taken.AddRange(await TakenAsync(context.Layout, tree, variant => !named.Contains(variant), key => !keys.Contains(key), ours: false, cancellationToken).ConfigureAwait(false));
        }

        return taken;
    }

    /// <summary>On a host: takes away what <paramref name="asked"/> names, of the copies that are here; a build goes only from a copy a sync made, never from a folder somebody had before.</summary>
    /// <param name="asked">The copies and the variants, as another machine wrote them.</param>
    /// <param name="cancellationToken">Stops it between two of them.</param>
    public async Task<IReadOnlyList<SpaceRemoval>> TakeAskedAsync(IReadOnlyList<UnusedInCopy> asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);

        var taken = new List<SpaceRemoval>();

        foreach (var copy in asked)
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(places.Of(copy.Path)));

            if (!fileSystem.IsDirectoryOrUnlooked(root))
            {
                continue;
            }

            var gone = copy.Variants.ToHashSet(StringComparer.Ordinal);
            var keys = gone.Select(VariantKey.CopyKeyOf).ToHashSet(StringComparer.Ordinal);

            taken.AddRange(await TakenAsync(new HarnessLayout(root, root), new RepositoryTree(root, $"the copy '{root}'"), gone.Contains, keys.Contains, ours: synced.OriginOf(root) is not null, cancellationToken).ConfigureAwait(false));
        }

        return taken;
    }

    /// <summary>
    /// Asks each host this machine recorded such a variant on to take away what is left of it, all side by side, each once: one that does
    /// not answer is said, and asked again the next time.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <param name="only">The hosts that may be asked; every one where left out.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">The record of the copies hosts keep could not be read.</exception>
    public async Task<IReadOnlyList<SpaceRemoval>> TakeOnHostsAsync(HarnessContext context, IReadOnlySet<string>? only, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var layout = context.Layout;
        var sent = variants.All(layout).Where(one => only?.Contains(one.Variant.Host) != false).ToList();

        if (sent.Count == 0)
        {
            return [];
        }

        var recorded = record.All(layout);
        var unused = new List<HostVariant>();

        foreach (var ofTree in sent.GroupBy(one => one.Variant.Tree, StringComparer.Ordinal))
        {
            // Of a tree that is gone its copy goes whole, or went; the record of it is then of nothing.
            if (record.Look(ofTree.Key, place: null, Path.GetFileName(ofTree.Key)).Presence == TreePresence.Gone)
            {
                foreach (var (variant, _) in ofTree.Where(one => !recorded.Any(entry => entry.Host == one.Variant.Host && entry.Path == one.Variant.Path)))
                {
                    variants.Forget(layout, variant);
                }

                continue;
            }

            if (!IsAgents(context, ofTree.Key) && await NamedAsync(context, ofTree.Key, cancellationToken).ConfigureAwait(false) is { } named)
            {
                unused.AddRange(ofTree.Where(one => !named.Contains(one.Variant.Variant) && clock.GetUtcNow() - one.LastSent >= Unused).Select(one => one.Variant));
            }
        }

        var answers = await Task.WhenAll(unused.GroupBy(variant => variant.Host, StringComparer.Ordinal).Select(host => AskedAsync(context, host.Key, [.. host], cancellationToken))).ConfigureAwait(false);

        return [.. answers.SelectMany(answer => answer)];
    }

    /// <summary>Whether <paramref name="tree"/> is an agent's, by its place in its run's folder below the worktrees.</summary>
    private static bool IsAgents(HarnessContext context, string tree)
        => HostCopies.AddressOf(context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root), tree, PathCase.Compared) is { IsNested: true };

    private async Task<IReadOnlyList<SpaceRemoval>> AskedAsync(HarnessContext context, string host, IReadOnlyList<HostVariant> unused, CancellationToken cancellationToken)
    {
        var asked = unused.GroupBy(variant => variant.Path, StringComparer.Ordinal).Select(copy => new UnusedInCopy(copy.Key, [.. copy.Select(variant => variant.Variant)])).ToList();
        var answer = (await _tool.AskAsync(context, host, [(SpaceMachines.Home, [Option, UnusedInCopy.Written(asked)])], cancellationToken).ConfigureAwait(false))[0];

        if (answer.Document is not { } document || answer.Why is not null || FreeDiskReports.UnusedIn(document) is not { } removals)
        {
            return
            [
                .. asked.Select(copy => new SpaceRemoval(
                    new SpaceItem(context.Layout.MainCheckoutRoot, SpaceKind.Build, copy.Path, $"what is left of {ReportText.Listed(copy.Variants.Select(variant => $"'{variant}'"), "and")}", null, null, SpaceStanding.Listed, string.Empty),
                    Gone: false,
                    answer.Why ?? $"{host} gave no answer this build reads") { Host = host }),
            ];
        }

        // One of which something stayed is asked of again; of every other nothing is left there.
        if (removals.All(removal => removal.Gone))
        {
            foreach (var variant in unused)
            {
                variants.Forget(context.Layout, variant);
            }
        }

        return [.. removals.Select(removal => removal with { Host = host })];
    }

    /// <summary>The variants the legs name, in the main checkout's settings and in those of <paramref name="tree"/>; <see langword="null"/> where that is not known, or neither names any.</summary>
    private async Task<IReadOnlySet<string>?> NamedAsync(HarnessContext context, string tree, CancellationToken cancellationToken)
    {
        try
        {
            // Both read as they are now: the caller's were read as it began, and a fold may have changed them since.
            var main = await contextLoader.LoadAsync(context.Layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false);
            var own = await contextLoader.LoadAsync(tree, cancellationToken).ConfigureAwait(false);
            var named = new[] { context.Config, main.Config, own.Config }
                .SelectMany(config => config.Legs.Values.Select(leg => VariantKey.For(config, leg, leg.Os).DirectoryName))
                .ToHashSet(StringComparer.Ordinal);

            return main.Config.Legs.Count == 0 || own.Config.Legs.Count == 0 ? null : named;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex) || ex is ConfigException or ProgramStartException)
        {
            return null;
        }
    }

    /// <param name="layout">The repository.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="variant">Which variants' builds are of such a variant, by their directories' names.</param>
    /// <param name="key">Which copies' keys are.</param>
    /// <param name="ours">Whether the tree is a copy a sync made, all of which is this tool's: in any other a build is told and left.</param>
    /// <param name="cancellationToken">Stops it between two of them.</param>
    private async Task<IReadOnlyList<SpaceRemoval>> TakenAsync(HarnessLayout layout, RepositoryTree tree, Func<string, bool> variant, Func<string, bool> key, bool ours, CancellationToken cancellationToken)
    {
        var rules = new SpaceRules(clock.GetUtcNow(), Unused, Kept: false);
        var taken = new List<SpaceRemoval>();

        taken.AddRange(builds.FinishCutOff(layout.MainCheckoutRoot, tree));

        if (!ours)
        {
            taken.AddRange(builds.Recorded(layout.MainCheckoutRoot, tree, variant, rules.Now - Unused, InAPersonsTree).Select(build => new SpaceRemoval(build, Gone: false, build.Why) { ToBeChosen = true }));
        }
        else
        {
            foreach (var build in await builds.FindAsync(layout, layout.MainCheckoutRoot, tree, rules, cancellationToken, variant).ConfigureAwait(false))
            {
                taken.Add(MayGo(build) ? await builds.RemoveAsync(layout, tree.Root, build, "for no leg named its variant any more", cancellationToken).ConfigureAwait(false) : new SpaceRemoval(build, Gone: false, build.Why));
            }
        }

        foreach (var copy in await copies.FindAsync(layout, layout.MainCheckoutRoot, tree, rules, cancellationToken, key).ConfigureAwait(false))
        {
            taken.Add(MayGo(copy) ? await copies.RemoveAsync(layout, tree.Root, copy, cancellationToken).ConfigureAwait(false) : new SpaceRemoval(copy, Gone: false, copy.Why));
        }

        return taken;

        static bool MayGo(SpaceItem item) => item.Standing == SpaceStanding.Recommended;
    }
}
