using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Space;

/// <summary>Turns what <c>free-disk</c> found and deleted into what it prints.</summary>
public static class FreeDiskReports
{
    /// <summary>The listing as lines (<see cref="SpaceDigest"/>): which repositories were never decided on first, then what may go by its number, then what is in use, each the largest first.</summary>
    /// <param name="listing">The listing.</param>
    /// <param name="bytesOf">What items hold together, one inside another counted once.</param>
    public static IReadOnlyList<string> Lines(FreeDiskListing listing, Func<IEnumerable<SpaceChoice>, long> bytesOf)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(bytesOf);

        var lines = new List<string>();
        var undecided = Undecided(listing);

        if (undecided.Count > 0)
        {
            lines.Add($"You have not said yet whether you keep {(undecided.Count == 1 ? "this repository" : "these repositories")}, so nothing of {(undecided.Count == 1 ? "it" : "them")} is recommended:");
            lines.AddRange(SpaceDigest.Parts(undecided).Select(part => $"  {SaidRepositories(part)}"));
            lines.Add($"  '{ToolPackage.Command} {FreeDiskService.CommandName} --keep <repository>', on the machine it is on, keeps all of one; '--unkeep <repository>' lets what is old of it be recommended.");
            lines.Add(string.Empty);
        }

        var (free, held) = SpaceDigest.Of(listing.Choices(), bytesOf);

        lines.AddRange(free.Select((line, at) => SpaceDigest.Said(line, at + 1)));

        if (held.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("In use, or holding work kept nowhere else, so they cannot be chosen:");
            lines.AddRange(held.Select(line => SpaceDigest.Said(line, number: null)));
        }

        foreach (var machine in listing.Machines)
        {
            lines.Add($"{machine.Host} was {(machine.Why is { } why ? $"not listed, for {why}" : "listed too")}, reached by the settings of '{machine.ReachedBy}'.");
        }

        lines.AddRange(listing.Unread);
        lines.AddRange(listing.Machines.SelectMany(machine => (machine.Listing?.Unread ?? []).Select(line => $"{machine.Host}: {line}")));

        return lines;
    }

    /// <summary>The repositories the person was never asked about, the largest first.</summary>
    /// <param name="listing">The listing.</param>
    public static IReadOnlyList<(string? Host, FreeDiskRepository Repository)> Undecided(FreeDiskListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        return [.. listing.AllRepositories().Where(repository => repository.Repository.Kept is null).OrderByDescending(repository => repository.Repository.Bytes).ThenBy(repository => repository.Repository.Root, StringComparer.Ordinal)];
    }

    /// <summary>One repository, or several together, as a line says them.</summary>
    /// <param name="repositories">One or more.</param>
    public static string SaidRepositories(IReadOnlyList<(string? Host, FreeDiskRepository Repository)> repositories)
    {
        ArgumentNullException.ThrowIfNull(repositories);

        return repositories.Count == 1
            ? $"{DiskSpace.Size(repositories[0].Repository.Bytes),10}  {Placed(repositories[0].Host, repositories[0].Repository.Root)}"
            : $"{DiskSpace.Size(repositories.Sum(repository => repository.Repository.Bytes)),10}  {ReportText.Counted(repositories.Count, "smaller repository")}, the largest {Placed(repositories[0].Host, repositories[0].Repository.Root)}";
    }

    /// <summary>
    /// The listing as an agent reads it: the lines of <see cref="SpaceDigest"/> as a document, a line of several by its kind and count,
    /// whose items <see cref="Page"/> gives.
    /// </summary>
    /// <param name="listing">The listing.</param>
    /// <param name="bytesOf">What items hold together, one inside another counted once.</param>
    internal static string Digest(FreeDiskListing listing, Func<IEnumerable<SpaceChoice>, long> bytesOf)
    {
        var (free, held) = SpaceDigest.Of(listing.Choices(), bytesOf);
        var undecided = Undecided(listing);

        return new JsonObject
        {
            ["summary"] = Summary(listing, bytesOf),
            ["listing"] = listing.Token,
            ["undecided"] = Lines(undecided.Take(SpaceDigest.Largest).Select(repository => Placed(repository.Host, repository.Repository.Root))),
            ["undecidedCount"] = undecided.Count,
            ["mayGo"] = Documents(free),
            ["inUse"] = Documents(held),
            ["machinesNotListed"] = Lines(listing.Machines.Where(machine => machine.Why is not null).Select(machine => $"{machine.Host}: {machine.Why}")),
            ["placesNotLookedAt"] = listing.Unread.Count + listing.Machines.Sum(machine => machine.Listing?.Unread.Count ?? 0),
        }.ToText(ReportJson.Options);

        static JsonArray Lines(IEnumerable<string> lines) => new([.. lines.Select(line => (JsonNode)line!)]);

        static JsonArray Documents(IReadOnlyList<SpaceLine> lines) => new([.. lines.Select(line => (JsonNode)(line.Together
            ? new JsonObject { ["smaller"] = line.Choices.Count, ["kind"] = line.Choices[0].Item.Kind.ToString(), ["standing"] = Standing(line.Choices[0].Item), ["size"] = DiskSpace.Size(line.Bytes) }
            : Brief(line.Choices[0])))]);
    }

    /// <summary>The items of one kind of a listing, the largest first, from the one numbered <paramref name="from"/> on: as many as a listing shows by themselves.</summary>
    /// <param name="listing">The listing.</param>
    /// <param name="kind">The kind.</param>
    /// <param name="from">The first, counted from 1.</param>
    internal static string Page(FreeDiskListing listing, SpaceKind kind, int from)
    {
        var all = listing.Choices().Where(choice => choice.Item.Kind == kind).OrderByDescending(choice => choice.Item.Bytes ?? long.MaxValue).ThenBy(choice => choice.Item.Path, StringComparer.Ordinal).ToList();
        var next = from + SpaceDigest.Largest;

        return new JsonObject
        {
            ["listing"] = listing.Token,
            ["kind"] = kind.ToString(),
            ["count"] = all.Count,
            ["items"] = new JsonArray([.. all.Skip(from - 1).Take(SpaceDigest.Largest).Select(choice => (JsonNode)Brief(choice))]),
            ["next"] = next <= all.Count ? next : null,
        }.ToText(ReportJson.Options);
    }

    private static JsonObject Brief(SpaceChoice choice)
        => new()
        {
            ["id"] = choice.Id,
            ["size"] = SpaceDigest.Size(choice.Item),
            ["lastUsed"] = choice.Item.LastUsedUtc is { } used ? SpaceRules.Day(used) : null,
            ["standing"] = Standing(choice.Item),
            ["path"] = Placed(choice.Host, choice.Item.Path),
            ["what"] = choice.Item.What,
            ["why"] = choice.Item.Why,
        };

    /// <summary>A place as a line says it, the machine first where it is another.</summary>
    /// <param name="host">The other machine; <see langword="null"/> for this one.</param>
    /// <param name="path">The place there.</param>
    public static string Placed(string? host, string path) => host is null ? path : $"{host}: {path}";

    /// <summary>The line a listing ends on.</summary>
    /// <param name="listing">The listing.</param>
    /// <param name="bytesOf">What items hold together, one inside another counted once.</param>
    public static string Summary(FreeDiskListing listing, Func<IEnumerable<SpaceChoice>, long> bytesOf)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(bytesOf);

        var recommended = listing.Choices().Where(choice => choice.Item.Standing == SpaceStanding.Recommended).ToList();
        var free = listing.Choices().Where(choice => choice.Item.Standing != SpaceStanding.InUse).ToList();
        var unread = listing.Unread.Count + listing.Machines.Sum(machine => machine.Listing?.Unread.Count ?? 0);
        var silent = listing.Machines.Where(machine => machine.Listing is null).Select(machine => machine.Host).ToList();

        return $"{DiskSpace.Size(bytesOf(recommended))} in {ReportText.Counted(recommended.Count, "item")} recommended for deletion, of {DiskSpace.Size(bytesOf(free))} in {ReportText.Counted(free.Count, "item")} that may be deleted, in {ReportText.Counted(listing.AllRepositories().Count, "repository")}"
            + (listing.Machines.Count == 0 ? string.Empty : $" on {ReportText.Counted(listing.Machines.Count - silent.Count + 1, "machine")}")
            + (unread == 0 ? string.Empty : $"; {ReportText.Counted(unread, "place")} could not all be looked at")
            + (silent.Count == 0 ? string.Empty : $"; {ReportText.Listed(silent, "and")} not listed");
    }

    /// <summary>A listing's answer, which deletes nothing.</summary>
    /// <param name="listing">The listing.</param>
    /// <param name="bytesOf">What items hold together, one inside another counted once.</param>
    /// <param name="json">Whether it is wanted as a document.</param>
    public static CommandOutcome Render(FreeDiskListing listing, Func<IEnumerable<SpaceChoice>, long> bytesOf, bool json)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var summary = Summary(listing, bytesOf);

        return json
            ? CommandOutcome.Ok(summary) with { Data = [Document(HarnessExit.Success, summary, listing, removed: null).ToText(ReportJson.Options)], Quiet = true }
            : CommandOutcome.Ok(
                $"{summary}. Nothing was deleted: '{ToolPackage.Command} {FreeDiskService.CommandName} --listing {listing.Token} --delete <id>' deletes what you name, by the ids --json gives",
                Lines(listing, bytesOf));
    }

    /// <summary>A deletion's answer: what went, what did not and why, and what the disk has more.</summary>
    /// <param name="removed">What the deletion came to.</param>
    /// <param name="listing">The listing the items were chosen from, which names each by its id.</param>
    /// <param name="json">Whether it is wanted as a document.</param>
    public static CommandOutcome Render(FreeDiskRemoved removed, FreeDiskListing listing, bool json)
    {
        ArgumentNullException.ThrowIfNull(removed);

        var gone = removed.Removals.Count(removal => removal.Gone);
        var left = removed.Removals.Where(removal => !removal.Gone).ToList();
        var summary = $"deleted {ReportText.Counted(gone, "item")}, {(removed.FreedBytes is { } freed ? $"{DiskSpace.Size(freed)} freed" : "how much was freed could not be measured")}"
            + (left.Count == 0 ? string.Empty : $"; {ReportText.Counted(left.Count, "item")} left");
        var exit = left.Count == 0 ? HarnessExit.Success : HarnessExit.Refused;
        var details = removed.Removals.Select(removal => $"{(removal.Gone ? "deleted" : "left")} {removal.Item.What}, '{Placed(removal.Host, removal.Item.Path)}'{(removal.Why is { } why ? $": {why}" : string.Empty)}").ToList();

        var outcome = left.Count == 0 ? CommandOutcome.Ok(summary, details) : CommandOutcome.Failed(exit, summary, details);

        return json
            ? outcome with { Data = [Document(exit, summary, listing: null, (removed, listing)).ToText(ReportJson.Options)], Quiet = true, Details = null }
            : outcome;
    }

    /// <summary>The document of a command that stopped before it had anything to say.</summary>
    /// <param name="exitCode">The code it exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string Stopped(int exitCode, string summary) => Document(exitCode, summary, listing: null, removed: null).ToText(ReportJson.Options);

    private static JsonObject Document(int exitCode, string summary, FreeDiskListing? listing, (FreeDiskRemoved Removed, FreeDiskListing Of)? removed)
        => new()
        {
            ["exitCode"] = exitCode,
            ["summary"] = summary,
            ["listing"] = listing?.Token,
            ["machine"] = listing?.Machine,
            ["madeUtc"] = listing?.MadeUtc,
            ["unusedDays"] = listing?.UnusedDays,
            ["undecided"] = listing is null ? null : new JsonArray([.. listing.AllRepositories().Where(repository => repository.Repository.Kept is null).Select(repository => (JsonNode)Placed(repository.Host, repository.Repository.Root)!)]),
            ["repositories"] = listing is null ? null : new JsonArray([.. listing.AllRepositories().Select(repository => (JsonNode)new JsonObject { ["host"] = repository.Host, ["root"] = repository.Repository.Root, ["kept"] = repository.Repository.Kept, ["bytes"] = repository.Repository.Bytes })]),
            ["hosts"] = listing is null ? null : new JsonArray([.. listing.Machines.Select(machine => (JsonNode)new JsonObject { ["host"] = machine.Host, ["reachedBy"] = machine.ReachedBy, ["listed"] = machine.Listing is not null, ["why"] = machine.Why })]),
            ["items"] = listing is null ? null : new JsonArray([.. listing.Choices().Select(choice => (JsonNode)Item(choice.Host, choice.Item, choice.Id))]),
            ["unread"] = listing is null ? null : new JsonArray([.. listing.Unread.Concat(listing.Machines.SelectMany(machine => (machine.Listing?.Unread ?? []).Select(line => $"{machine.Host}: {line}"))).Select(line => (JsonNode)line!)]),
            ["freedBytes"] = removed?.Removed.FreedBytes,
            ["removals"] = removed is not { } done ? null : Removals(done.Removed, done.Of),
        };

    private static JsonArray Removals(FreeDiskRemoved removed, FreeDiskListing of)
    {
        var ids = of.Choices().ToDictionary(choice => (choice.Host ?? string.Empty, choice.Item.Kind, choice.Item.Repository, choice.Item.Path, choice.Item.Name), choice => choice.Id);

        return new JsonArray([.. removed.Removals.Select(removal =>
        {
            var item = Item(removal.Host, removal.Item, ids[(removal.Host ?? string.Empty, removal.Item.Kind, removal.Item.Repository, removal.Item.Path, removal.Item.Name)]);
            item["gone"] = removal.Gone;
            item["why"] = removal.Why;
            return (JsonNode)item;
        })]);
    }

    private static JsonObject Item(string? host, SpaceItem item, string id)
        => new()
        {
            ["id"] = id,
            ["host"] = host,
            ["repository"] = item.Repository,
            ["kind"] = item.Kind.ToString(),
            ["path"] = item.Path,
            ["what"] = item.What,
            ["name"] = item.Name,
            ["madeFrom"] = item.MadeFrom,
            ["bytes"] = item.Bytes,
            ["lastUsedUtc"] = item.LastUsedUtc,
            ["standing"] = item.Standing.ToString(),
            ["why"] = item.Why,
            ["unread"] = item.Unread,
        };

    /// <summary>The listing a host wrote as its document (<see cref="Render(FreeDiskListing, Func{IEnumerable{SpaceChoice}, long}, bool)"/>); <see langword="null"/> where it holds none this build reads.</summary>
    /// <param name="document">The host's answer.</param>
    internal static FreeDiskListing? ListingIn(JsonObject document)
    {
        if (Text(document, "listing") is not { } token || Text(document, "machine") is not { } machine || Value<DateTimeOffset>(document, "madeUtc") is not { } made
            || Value<int>(document, "unusedDays") is not { } days || document["repositories"] is not JsonArray roots || document["items"] is not JsonArray listed
            || document["unread"] is not JsonArray lines)
        {
            return null;
        }

        var repositories = new List<FreeDiskRepository>();
        var items = new List<SpaceItem>();

        foreach (var entry in roots)
        {
            if (entry is not JsonObject told || Text(told, "root") is not { } root || Value<long>(told, "bytes") is not { } bytes)
            {
                return null;
            }

            repositories.Add(new FreeDiskRepository(root, Value<bool>(told, "kept"), bytes));
        }

        foreach (var entry in listed)
        {
            if (ItemIn(entry) is not { } item)
            {
                return null;
            }

            items.Add(item);
        }

        return new FreeDiskListing(token, machine, made, days, repositories, items, [.. lines.OfType<JsonValue>().Select(line => line.TryGetValue<string>(out var said) ? said : line.ToText())]);
    }

    /// <summary>The item <see cref="Item"/> wrote; <see langword="null"/> where <paramref name="entry"/> is none this build reads.</summary>
    private static SpaceItem? ItemIn(JsonNode? entry)
        => entry is JsonObject told && Text(told, "repository") is { } repository && Text(told, "path") is { } path && Text(told, "what") is { } what
            && Text(told, "why") is { } why && Enum.TryParse<SpaceKind>(Text(told, "kind"), out var kind) && Enum.TryParse<SpaceStanding>(Text(told, "standing"), out var standing)
            ? new SpaceItem(repository, kind, path, what, Value<long>(told, "bytes"), Value<DateTimeOffset>(told, "lastUsedUtc"), standing, why)
            {
                Unread = Text(told, "unread"),
                Name = Text(told, "name"),
                MadeFrom = Text(told, "madeFrom"),
            }
            : null;

    /// <summary>What a host took away of variants nothing names, as the machine that asked reads it (<see cref="UnusedIn"/>).</summary>
    /// <param name="removals">What became of each.</param>
    internal static string UnusedDocument(IReadOnlyList<SpaceRemoval> removals)
    {
        var document = Document(HarnessExit.Success, $"{ReportText.Counted(removals.Count(removal => removal.Gone), "item")} of variants nothing names taken away", listing: null, removed: null);

        document["removals"] = new JsonArray([.. removals.Select(removal =>
        {
            // Its why is what became of it: how it stood before is of no more use.
            var item = Item(null, removal.Item with { Why = string.Empty }, string.Empty);

            item["gone"] = removal.Gone;
            item["left"] = removal.Why;
            item["toBeChosen"] = removal.ToBeChosen;
            return (JsonNode)item;
        })]);
        return document.ToText(ReportJson.Options);
    }

    /// <summary>What <see cref="UnusedDocument"/> wrote; <see langword="null"/> where <paramref name="document"/> holds none this build reads.</summary>
    /// <param name="document">The host's answer.</param>
    internal static IReadOnlyList<SpaceRemoval>? UnusedIn(JsonObject document)
    {
        if (document["removals"] is not JsonArray told)
        {
            return null;
        }

        var removals = told.Select(entry => ItemIn(entry) is { } item ? new SpaceRemoval(item, Value<bool>((JsonObject)entry!, "gone") == true, Text((JsonObject)entry!, "left")) { ToBeChosen = Value<bool>((JsonObject)entry!, "toBeChosen") == true } : null).ToList();

        return removals.Contains(null) ? null : [.. removals.OfType<SpaceRemoval>()];
    }

    /// <summary>What a host says became of each item, by its id there; <see langword="null"/> where it says nothing of any.</summary>
    /// <param name="document">The host's answer.</param>
    internal static (IReadOnlyDictionary<string, HostRemoval> Removals, long? FreedBytes)? RemovalsIn(JsonObject document)
        => document["removals"] is JsonArray removals
            ? (removals.OfType<JsonObject>()
                .Where(removal => Text(removal, "id") is not null)
                .ToDictionary(removal => Text(removal, "id")!, removal => new HostRemoval(Value<bool>(removal, "gone") == true, Text(removal, "why")), StringComparer.Ordinal), Value<long>(document, "freedBytes"))
            : null;

    private static string? Text(JsonObject document, string member) => document[member] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static T? Value<T>(JsonObject document, string member)
        where T : struct
        => document[member] is JsonValue value && value.TryGetValue<T>(out var read) ? read : null;

    /// <summary>What became of one item on a host.</summary>
    /// <param name="Gone">Whether it went.</param>
    /// <param name="Why">What kept it, or what it went with.</param>
    internal sealed record HostRemoval(bool Gone, string? Why);

    /// <summary>How an item stands, as a line says it.</summary>
    /// <param name="item">The item.</param>
    internal static string Standing(SpaceItem item) => item.Standing switch
    {
        SpaceStanding.Recommended => "recommended",
        SpaceStanding.InUse => "in use",
        _ => "listed",
    };
}
