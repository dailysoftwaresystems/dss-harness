using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>What another machine of a listing answered.</summary>
/// <param name="Host">The machine, as the settings that reached it name it: <c>ssh vps</c>, <c>wsl Ubuntu</c>.</param>
/// <param name="ReachedBy">The repository whose settings reached it, or were the last to be tried.</param>
/// <param name="Listing">What it found there; <see langword="null"/> where it did not answer.</param>
/// <param name="Why">Why it has none; <see langword="null"/> where it has.</param>
public sealed record SpaceMachine(string Host, string ReachedBy, FreeDiskListing? Listing, string? Why);

/// <summary>A copy of a tree of the asking machine's that a host keeps, as the asking machine tells the host of it.</summary>
/// <param name="Path">Where the host keeps it, as the asking machine's settings or its record spell it.</param>
/// <param name="Kept">Whether the person keeps the repository it is a copy of.</param>
/// <param name="Gone">Whether the tree it is a copy of is gone from the asking machine, so that the copy may go whole.</param>
public sealed record SpaceCopy(string Path, bool? Kept, bool Gone)
{
    /// <summary>The copies as the one argument a host is asked with.</summary>
    /// <param name="copies">The copies.</param>
    public static string Written(IEnumerable<SpaceCopy> copies)
        => new JsonArray([.. copies.Select(copy => (JsonNode)new JsonObject { ["path"] = copy.Path, ["kept"] = copy.Kept, ["gone"] = copy.Gone })]).ToText();

    /// <summary>The copies <see cref="Written"/> wrote; <see langword="null"/> where <paramref name="text"/> is no such text.</summary>
    /// <param name="text">The argument.</param>
    public static IReadOnlyList<SpaceCopy>? Read(string text)
    {
        try
        {
            if (JsonDepth.ParseNode(text) is not JsonArray copies)
            {
                return null;
            }

            var read = new List<SpaceCopy>();

            foreach (var copy in copies)
            {
                if (copy is not JsonObject told || told["path"] is not JsonValue path || !path.TryGetValue<string>(out var place)
                    || told["gone"] is not JsonValue gone || !gone.TryGetValue<bool>(out var isGone))
                {
                    return null;
                }

                read.Add(new SpaceCopy(place, told["kept"] is JsonValue kept && kept.TryGetValue<bool>(out var isKept) ? isKept : null, isGone));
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
/// The other machines of <c>free-disk</c>: each asked by the DssHarness there, which looks, decides what may go and deletes as it
/// does for a person at that machine; what is here is which machines there are, what each is told, and the one deletion only this
/// machine can order - a copy whose tree is gone from here, by the owner of that removal.
/// </summary>
/// <param name="contextLoader">Reads the settings of each repository, which name the machines.</param>
/// <param name="record">This machine's record of the copies hosts keep.</param>
/// <param name="copies">Removes a copy whose tree is gone.</param>
/// <param name="inspector">Finds a host, and its DssHarness.</param>
/// <param name="hostCommands">Starts it.</param>
/// <param name="output">Where a wait on a host is said.</param>
public sealed class SpaceMachines(
    IHarnessContextLoader contextLoader,
    HostCopyRecord record,
    IHostCopyRemover copies,
    IHostInspector inspector,
    IHostCommandRunner hostCommands,
    IHarnessOutput output)
{
    /// <summary>What <c>--machines</c> names every machine configured by.</summary>
    public const string All = "all";

    /// <summary>What <c>--machines</c> names this machine alone by.</summary>
    public const string Here = "here";

    /// <summary>The option a host is told by of the copies it keeps for the machine asking.</summary>
    public const string CopiesOption = "--copies";

    /// <summary>The home directory of whoever a host is reached as, which every host has: a deletion and a look need no other.</summary>
    internal const string Home = "~";

    private readonly HostToolAsk _tool = new(inspector, hostCommands, output, FreeDiskService.CommandName, ["listing", "removals"]);

    /// <summary>What each machine asked for holds, all asked side by side, each once however many repositories declare it.</summary>
    /// <param name="asked">Their names, or <see cref="All"/>; none for this machine alone.</param>
    /// <param name="repositories">The repositories this machine's own look found, whose settings are read.</param>
    /// <param name="here">What tells this machine from every other: a host that is this machine is not listed again.</param>
    /// <param name="unusedDays">The days an item must not have been used to be recommended.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">A name is none any of the repositories' settings declares.</exception>
    public async Task<IReadOnlyList<SpaceMachine>> ListAsync(
        IReadOnlyList<string> asked,
        IReadOnlyList<FreeDiskRepository> repositories,
        string here,
        int unusedDays,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(repositories);

        if (asked.Count == 0)
        {
            return [];
        }

        var settings = await SettingsAsync(repositories, cancellationToken).ConfigureAwait(false);
        var declared = settings
            .SelectMany(repository => Declared(repository.Context))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (asked.Where(name => name != All && !declared.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList() is { Count: > 0 } unknown)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"No repository found declares {ReportText.Listed(unknown.Select(name => $"'{name}'"), "or")}: "
                    + (declared.Count == 0 ? "none declares a host." : $"the machines declared are {ReportText.Listed(declared.Select(name => $"'{name}'"), "and")}."));
        }

        var hosts = asked.Contains(All, StringComparer.Ordinal) ? declared : [.. declared.Where(name => asked.Contains(name, StringComparer.OrdinalIgnoreCase))];
        var answers = await Task.WhenAll(hosts.Select(host => ListedAsync(host, settings, unusedDays, cancellationToken))).ConfigureAwait(false);
        var machines = new List<SpaceMachine>();
        var seen = new Dictionary<string, string>(StringComparer.Ordinal) { [here] = "this machine" };

        foreach (var answer in answers)
        {
            // Two names of one ssh machine are one machine. WSL distributions share their machine's identifier or carry a copied
            // one, and each has files of its own.
            var twice = answer.Listing is { } listing && answer.Host.StartsWith("ssh ", StringComparison.Ordinal) && !seen.TryAdd(listing.Machine, answer.Host)
                ? seen[listing.Machine]
                : null;

            machines.Add(twice is null ? answer : answer with { Listing = null, Why = $"it is {twice}, listed already" });
        }

        return machines;
    }

    /// <summary>Deletes <paramref name="items"/> of <paramref name="machine"/>, there, each looked at again right before it goes.</summary>
    /// <param name="machine">The machine, as the listing holds it.</param>
    /// <param name="items">The items chosen of it.</param>
    /// <param name="repositories">The repositories of the listing, whose settings and records are read.</param>
    /// <param name="cancellationToken">Stops the deletion between two items.</param>
    public async Task<FreeDiskRemoved> RemoveAsync(SpaceMachine machine, IReadOnlyList<SpaceItem> items, IReadOnlyList<FreeDiskRepository> repositories, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(items);

        var listing = machine.Listing!;
        var there = items.Where(item => item.Kind != SpaceKind.HostCopy).ToList();
        var whole = items.Where(item => item.Kind == SpaceKind.HostCopy).ToList();
        var settings = await SettingsAsync(repositories, cancellationToken).ConfigureAwait(false);
        var removals = new List<SpaceRemoval>();
        long? freed = 0;

        if (there.Count > 0)
        {
            var ids = there.ToDictionary(item => item.IdOn(listing.Machine), StringComparer.Ordinal);
            var answer = settings.FirstOrDefault(repository => repository.Root == machine.ReachedBy).Context is { } context
                ? (await _tool.AskAsync(context, machine.Host, [(Home, ["--listing", listing.Token, "--delete", string.Join(',', ids.Keys)])], cancellationToken).ConfigureAwait(false))[0]
                : new HostToolAnswer(null, null, $"the settings of '{machine.ReachedBy}', which reached it, are not there any more");
            var done = answer.Document is { } document ? FreeDiskReports.RemovalsIn(document) : null;

            freed = done?.FreedBytes;
            removals.AddRange(ids.Select(item => done?.Removals.GetValueOrDefault(item.Key) is { } removal
                ? new SpaceRemoval(item.Value, removal.Gone, removal.Why)
                : new SpaceRemoval(item.Value, Gone: false, answer.Why ?? $"{machine.Host} did not say what became of it")));
        }

        foreach (var item in whole)
        {
            var removal = cancellationToken.IsCancellationRequested
                ? new SpaceRemoval(item, Gone: false, "the command was stopped before it")
                : await CopyRemovedAsync(machine.Host, item, settings, cancellationToken).ConfigureAwait(false);

            removals.Add(removal);

            // The host's own count is not asked again for a copy: what it held is what its files were counted as.
            freed = removal.Gone ? freed + item.Bytes : freed;
        }

        return new FreeDiskRemoved([.. removals.Select(removal => removal with { Host = machine.Host })], freed);
    }

    /// <summary>Marks a repository of <paramref name="machine"/> there, as its person would; why not where it could not be.</summary>
    /// <param name="machine">The machine, as the listing holds it.</param>
    /// <param name="root">The repository's main checkout there.</param>
    /// <param name="kept">Whether the person keeps it.</param>
    /// <param name="repositories">The repositories of the listing, whose settings are read.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    public async Task<string?> MarkAsync(SpaceMachine machine, string root, bool kept, IReadOnlyList<FreeDiskRepository> repositories, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(machine);

        var settings = await SettingsAsync(repositories, cancellationToken).ConfigureAwait(false);

        return settings.FirstOrDefault(repository => repository.Root == machine.ReachedBy).Context is { } context
            ? (await _tool.AskAsync(context, machine.Host, [(Home, [kept ? "--keep" : "--unkeep", root])], cancellationToken).ConfigureAwait(false))[0].Why
            : $"the settings of '{machine.ReachedBy}', which reached it, are not there any more";
    }

    private async Task<IReadOnlyList<(string Root, bool? Kept, HarnessContext Context)>> SettingsAsync(IReadOnlyList<FreeDiskRepository> repositories, CancellationToken cancellationToken)
    {
        var settings = new List<(string, bool?, HarnessContext)>();

        foreach (var repository in repositories)
        {
            try
            {
                settings.Add((repository.Root, repository.Kept, await contextLoader.LoadAsync(repository.Root, cancellationToken).ConfigureAwait(false)));
            }
            catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is ConfigException or Processes.ProgramStartException)
            {
                // One never set up declares no host; one whose settings do not read was said by this machine's own look.
            }
        }

        return settings;
    }

    private static IEnumerable<string> Declared(HarnessContext context)
        => context.Config.Hosts.Ssh.Keys.Select(HostId.Ssh).Concat(context.Config.Hosts.Wsl.Keys.Select(HostId.Wsl)).Select(host => host.ToString());

    /// <summary>What <paramref name="host"/> found, asked by the settings of each repository that declares it until one reaches it.</summary>
    private async Task<SpaceMachine> ListedAsync(string host, IReadOnlyList<(string Root, bool? Kept, HarnessContext Context)> settings, int unusedDays, CancellationToken cancellationToken)
    {
        SpaceMachine? last = null;
        IReadOnlyList<string> arguments = ["--older-than", unusedDays.ToString(CultureInfo.InvariantCulture), CopiesOption, SpaceCopy.Written(CopiesOn(host, settings))];

        foreach (var (root, _, context) in settings.Where(repository => Declared(repository.Context).Contains(host, StringComparer.OrdinalIgnoreCase)))
        {
            var answer = (await _tool.AskAsync(context, host, [(Home, arguments)], cancellationToken).ConfigureAwait(false))[0];
            var listing = answer is { Why: null, Document: { } document } ? FreeDiskReports.ListingIn(document) : null;

            last = new SpaceMachine(host, root, listing, listing is null ? answer.Why ?? $"{host} gave no listing this build reads" : null);

            if (listing is not null)
            {
                break;
            }
        }

        return last!;
    }

    /// <summary>Each copy <paramref name="host"/> keeps for a repository of this machine: where its settings keep the main checkout's, and every one recorded.</summary>
    private List<SpaceCopy> CopiesOn(string host, IReadOnlyList<(string Root, bool? Kept, HarnessContext Context)> settings)
    {
        var there = new List<SpaceCopy>();
        _ = HostId.TryParse(host, out var id);

        foreach (var (_, kept, context) in settings.Where(repository => Declared(repository.Context).Contains(host, StringComparer.OrdinalIgnoreCase)))
        {
            try
            {
                there.Add(new SpaceCopy(HostCopies.RepositoryPathOf(context, id!), kept, Gone: false));
                there.AddRange(RecordedOn(context, host).Select(entry => new SpaceCopy(entry.Path, kept, record.Look(entry).Presence == TreePresence.Gone)));
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                output.Warn(FreeDiskService.CommandName, $"which copies {host} keeps for '{context.Layout.MainCheckoutRoot}' is not known: {ReportText.Sentence(ex.Message)}");
            }
        }

        return there;
    }

    private IEnumerable<HostCopyEntry> RecordedOn(HarnessContext context, string host) => record.All(context.Layout).Where(entry => string.Equals(entry.Host, host, StringComparison.OrdinalIgnoreCase));

    private async Task<SpaceRemoval> CopyRemovedAsync(string host, SpaceItem item, IReadOnlyList<(string Root, bool? Kept, HarnessContext Context)> settings, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var (_, _, context) in settings)
            {
                if (RecordedOn(context, host).FirstOrDefault(entry => string.Equals(entry.Path, item.Name, StringComparison.Ordinal)) is not { } entry)
                {
                    continue;
                }

                if (record.Look(entry).Presence != TreePresence.Gone)
                {
                    return new SpaceRemoval(item, Gone: false, "the tree it is a copy of is there again");
                }

                var removal = await copies.RemoveGoneCopyAsync(context, entry, cancellationToken).ConfigureAwait(false);

                return removal.ExitCode == HarnessExit.Success
                    ? new SpaceRemoval(item, Gone: true, Why: null)
                    : new SpaceRemoval(item, Gone: false, string.Join("; ", removal.Lines.Select(line => line.TrimEnd('.'))));
            }

            return new SpaceRemoval(item, Gone: false, "this machine records no such copy any more");
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return new SpaceRemoval(item, Gone: false, ex.Message.TrimEnd('.'));
        }
    }
}
