using System.Globalization;
using DssHarness.Core.Agents;
using DssHarness.Core.Application;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Space;

/// <summary>What <c>free-disk</c> was asked.</summary>
/// <param name="Folders">Folders to look for repositories below, beside those recorded.</param>
/// <param name="UnusedDays">The days an item must not have been used to be recommended.</param>
/// <param name="Keep">Repositories to mark as kept.</param>
/// <param name="Unkeep">Repositories to mark as not kept.</param>
/// <param name="Listing">The listing to delete of; <see langword="null"/> to list.</param>
/// <param name="Delete">The items to delete, by their ids in it.</param>
/// <param name="Json">Whether the answer is wanted as a document.</param>
/// <param name="Typed">Reads what the person types, a line a call, null at the end of it; <see langword="null"/> where nobody sits at a terminal.</param>
public sealed record FreeDiskCall(
    IReadOnlyList<string> Folders,
    int UnusedDays,
    IReadOnlyList<string> Keep,
    IReadOnlyList<string> Unkeep,
    string? Listing,
    IReadOnlyList<string> Delete,
    bool Json,
    Func<string?>? Typed)
{
    /// <summary>The other machines to look at beside this one, by their names or <see cref="SpaceMachines.All"/>.</summary>
    public IReadOnlyList<string> Machines { get; init; } = [];

    /// <summary>On a host, the copies it keeps for the machine asking, as <see cref="SpaceCopy.Written"/> wrote them; <see langword="null"/> where none told of any.</summary>
    public string? Copies { get; init; }

    /// <summary>On a host, the variants the machine asking names no more, as <see cref="UnusedInCopy.Written"/> wrote them, to take away; <see langword="null"/> where it asked for none.</summary>
    public string? Unused { get; init; }
}

/// <summary>
/// The conversation of <c>free-disk</c> with a person: the list first, whatever is asked; at a terminal which repositories they
/// keep, where one was never decided on, what to delete, and one yes to it. Without a terminal it lists, and deletes only what
/// is named by its id in a listing.
/// </summary>
/// <param name="service">Finds and deletes.</param>
/// <param name="repositories">Keeps the person's marks.</param>
/// <param name="machines">Marks a repository of another machine there.</param>
/// <param name="unused">Takes away what a machine this one is a host of asks for.</param>
/// <param name="ancestry">Tells a command run under an agent, which deletes nothing and marks nothing.</param>
/// <param name="origin">Who the command runs for: one another machine's asks here was judged there, where its person is.</param>
/// <param name="output">Shows the list, and asks.</param>
/// <param name="environment">Reads this process's environment, where an agent's mark is looked for.</param>
public sealed class FreeDiskCommand(FreeDiskService service, MachineRepositories repositories, SpaceMachines machines, UnusedVariants unused, AgentAncestry ancestry, CommandOrigin origin, IHarnessOutput output, Func<string, string?> environment) : IUseCase
{
    private const string Nothing = "nothing was deleted";

    /// <summary>The document of the command where it stopped before it had anything to say.</summary>
    /// <param name="exitCode">The code it exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string Stopped(int exitCode, string summary) => FreeDiskReports.Stopped(exitCode, summary);

    /// <summary>Runs the command.</summary>
    /// <param name="call">What it was asked.</param>
    /// <param name="cancellationToken">Stops it, between two items where it deletes.</param>
    public async Task<CommandOutcome> RunAsync(FreeDiskCall call, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(call);

        if (Misused(call) is { } misused)
        {
            return CommandOutcome.Usage(misused);
        }

        if (call.Unused is { } asked)
        {
            // The engine's own act on the machine that asks, which found by its records that nothing names them: no person's choice,
            // and so never one somebody types.
            return !origin.ServesAnotherMachine || UnusedInCopy.Read(asked) is not { } copies
                ? CommandOutcome.Usage($"{UnusedVariants.Option} is what another machine asks this one, and this is none it asks")
                : CommandOutcome.Ok("taken away") with { Data = [FreeDiskReports.UnusedDocument(await unused.TakeAskedAsync(copies, cancellationToken).ConfigureAwait(false))], Quiet = true };
        }

        var changes = call.Listing is not null || call.Keep.Count + call.Unkeep.Count > 0 || call.Typed is not null;

        // A person's to decide, never an agent's: neither what goes, nor which repository is kept.
        if (changes && !origin.ServesAnotherMachine && (await ancestry.UnderAnAgentAsync(environment, cancellationToken).ConfigureAwait(false)).Why is { } why)
        {
            return CommandOutcome.Refused($"'{FreeDiskService.CommandName}' deletes and marks for a person alone, and this command is taken for an agent's: {why}. A person runs it from {AgentAncestryAnswer.APersonsShell}. Nothing was changed.");
        }

        if (call.Keep.Count + call.Unkeep.Count > 0)
        {
            return Marked(call);
        }

        if (call.Listing is { } token)
        {
            return await DeletedAsync(token, call.Delete, call.Json, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<SpaceCopy>? kept = null;

        if (call.Copies is { } written && (kept = SpaceCopy.Read(written)) is null)
        {
            return CommandOutcome.Usage($"{SpaceMachines.CopiesOption} is what another machine's '{FreeDiskService.CommandName}' tells this one, and this is none it writes");
        }

        var listing = await service.ListAsync(call.Folders, call.UnusedDays, cancellationToken, call.Machines, kept).ConfigureAwait(false);

        if (call.Typed is not { } typed || call.Json)
        {
            return FreeDiskReports.Render(listing, service.BytesOf, call.Json);
        }

        if (FreeDiskReports.Undecided(listing) is { Count: > 0 } undecided)
        {
            if (!await DecidedAsync(listing, undecided, typed, cancellationToken).ConfigureAwait(false))
            {
                return CommandOutcome.Ok($"{Nothing}: you did not say which repositories you keep");
            }

            listing = await service.ListAsync(call.Folders, call.UnusedDays, cancellationToken, call.Machines, measured: true).ConfigureAwait(false);
        }

        return await ChosenAsync(listing, typed, cancellationToken).ConfigureAwait(false);
    }

    private static string? Misused(FreeDiskCall call)
        => call.UnusedDays < 0 ? $"--older-than is {call.UnusedDays.ToString(CultureInfo.InvariantCulture)}; it is a number of days, 0 or more"
            : call.Listing is null != (call.Delete.Count == 0) ? "--listing and --delete are given together: the listing, and the ids of what to delete of it"
            : (call.Listing is not null || call.Keep.Count + call.Unkeep.Count > 0) && call.Folders.Count + call.Machines.Count > 0 ? "folders and machines are named for a listing alone; its ids name the machine each item is on"
            : call.Machines.Contains(SpaceMachines.All, StringComparer.Ordinal) && call.Machines.Count > 1 ? $"--machines is '{SpaceMachines.All}' or names, never both"
            : call.Listing is not null && call.Keep.Count + call.Unkeep.Count > 0 ? "--keep and --unkeep are given without --listing: a listing made before a mark is none to delete of"
            : null;

    private CommandOutcome Marked(FreeDiskCall call)
    {
        var marks = call.Keep.Select(root => (Root: Path.GetFullPath(root), Kept: true)).Concat(call.Unkeep.Select(root => (Root: Path.GetFullPath(root), Kept: false))).ToList();

        if (marks.FirstOrDefault(mark => !repositories.IsRepository(mark.Root)) is { Root: { } none })
        {
            return CommandOutcome.Usage($"'{none}' is no repository's main checkout. Nothing was changed.");
        }

        marks.ForEach(mark => repositories.Decide(mark.Root, mark.Kept));

        var said = ReportText.Clauses(marks.Select(mark => mark.Kept ? $"'{mark.Root}' is kept: nothing of it is recommended" : $"'{mark.Root}' is not kept: what is old of it is recommended"), "and");

        return call.Json ? CommandOutcome.Ok(said) with { Data = [FreeDiskReports.Stopped(HarnessExit.Success, said)], Quiet = true } : CommandOutcome.Ok(said);
    }

    /// <summary>Asks once which of <paramref name="undecided"/> the person keeps, and records it of each; false, and nothing recorded, where they said nothing.</summary>
    private async Task<bool> DecidedAsync(FreeDiskListing listing, IReadOnlyList<(string? Host, FreeDiskRepository Repository)> undecided, Func<string?> typed, CancellationToken cancellationToken)
    {
        output.Raw("You have not said yet which of these repositories you keep. Nothing of a kept one is ever recommended:");

        var parts = SpaceDigest.Parts(undecided);

        for (var at = 0; at < parts.Count; at++)
        {
            output.Raw($"  {(at + 1).ToString(CultureInfo.InvariantCulture),4}  {FreeDiskReports.SaidRepositories(parts[at])}");
        }

        while (true)
        {
            output.Raw("Which do you keep? Numbers and ranges (1,3-5), 'all' or 'none':");

            if (typed()?.Trim() is not { Length: > 0 } answer)
            {
                return false;
            }

            var problem = string.Empty;
            var kept = answer.ToLowerInvariant() switch
            {
                "all" => [.. Enumerable.Range(1, parts.Count)],
                "none" => [],
                _ => ItemPick.Read(answer, parts.Count, out problem),
            };

            if (kept is null)
            {
                output.Raw($"{problem}.");
                continue;
            }

            var chosen = kept.ToHashSet();

            foreach (var ((host, repository), keeps) in parts.SelectMany((part, at) => part.Select(one => (one, chosen.Contains(at + 1)))))
            {
                if (host is null)
                {
                    repositories.Decide(repository.Root, keeps);
                }
                else if (await machines.MarkAsync(listing.Machines.Single(machine => machine.Host == host), repository.Root, keeps, listing.Repositories, cancellationToken).ConfigureAwait(false) is { } why)
                {
                    output.Raw($"'{FreeDiskReports.Placed(host, repository.Root)}' could not be marked, so nothing of it is recommended: {ReportText.Sentence(why)}");
                }
            }

            return true;
        }
    }

    private async Task<CommandOutcome> ChosenAsync(FreeDiskListing listing, Func<string?> typed, CancellationToken cancellationToken)
    {
        foreach (var line in FreeDiskReports.Lines(listing, service.BytesOf).Append(string.Empty).Append($"{FreeDiskReports.Summary(listing, service.BytesOf)}."))
        {
            output.Raw(line);
        }

        var (lines, _) = SpaceDigest.Of(listing.Choices(), service.BytesOf);

        if (lines.Count == 0)
        {
            return CommandOutcome.Ok($"{Nothing}: there is nothing that may be");
        }

        IReadOnlyList<SpaceChoice> chosen;

        while (true)
        {
            output.Raw($"Which do you want to delete? Numbers and ranges (1,3-7), '{ItemPick.Recommended}', or an empty line for nothing:");

            if (typed()?.Trim() is not { Length: > 0 } answer)
            {
                return CommandOutcome.Ok($"{Nothing}, as you chose nothing");
            }

            if (string.Equals(answer, ItemPick.Recommended, StringComparison.OrdinalIgnoreCase))
            {
                chosen = [.. lines.SelectMany(line => line.Choices).Where(choice => choice.Item.Standing == SpaceStanding.Recommended)];
            }
            else if (ItemPick.Read(answer, lines.Count, out var problem) is { } numbers)
            {
                chosen = [.. numbers.SelectMany(number => lines[number - 1].Choices)];
            }
            else
            {
                output.Raw($"{problem}.");
                continue;
            }

            if (chosen.Count > 0)
            {
                break;
            }

            output.Raw("Nothing is recommended.");
        }

        foreach (var line in SpaceDigest.Of(chosen, service.BytesOf).Free)
        {
            output.Raw($"  {(line.Together ? DiskSpace.Size(line.Bytes) : SpaceDigest.Size(line.Choices[0].Item)),10}  {SpaceDigest.What(line)}");
        }

        output.Raw($"Delete {(chosen.Count == 1 ? "this item" : $"these {chosen.Count.ToString(CultureInfo.InvariantCulture)} items")}, {DiskSpace.Size(service.BytesOf(chosen))}? This cannot be undone. Type 'yes' to delete:");

        return string.Equals(typed()?.Trim(), "yes", StringComparison.OrdinalIgnoreCase)
            ? await DeletedAsync(listing.Token, [.. chosen.Select(choice => choice.Id)], json: false, cancellationToken).ConfigureAwait(false)
            : CommandOutcome.Ok($"{Nothing}, as you did not say yes");
    }

    private async Task<CommandOutcome> DeletedAsync(string token, IReadOnlyList<string> ids, bool json, CancellationToken cancellationToken)
    {
        var removed = await service.RemoveAsync(token, ids, cancellationToken).ConfigureAwait(false);

        return FreeDiskReports.Render(removed, removed.Of!, json);
    }
}
