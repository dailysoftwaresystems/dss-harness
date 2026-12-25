using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// How one conversation is handed the red entries its prompt and its continuation record say - the one owner of it, whatever
/// brings an entry there: the log of each named as the step may reach it, by the one decision of that
/// (<see cref="FileReaches"/>), as a leg tool's answer names one (<see cref="HandedPlaces.Named"/>), what an entry says where
/// the log is named by nothing made as a leg tool's is made then, and its digest kept whole where the conversation's
/// <c>read_result</c> reads an item of it by the entry's id.
/// </summary>
/// <param name="fileSystem">The file system the records are read and kept through.</param>
/// <param name="platform">Compares paths as this system does.</param>
/// <param name="layout">The run's layout, whose records hold each entry's digest.</param>
/// <param name="conversation">The directory of the step's conversation.</param>
/// <param name="ground">What the step reaches and what its policy refuses.</param>
internal sealed class RedHands(IFileSystem fileSystem, IHostPlatform platform, OrchestratorLayout layout, string conversation, AgentPolicyGround ground)
{
    /// <summary>
    /// The step's roots and policy, which decide how it reaches a file handed to it (<see cref="FileReaches.Of"/>): made for the
    /// first log asked about, for most steps are handed none, and making it asks the file system of each of their roots.
    /// </summary>
    private readonly Lazy<DecidedPlaces> _reach = new(() => DecidedPlaces.On(fileSystem, platform, ground));
    private readonly HandedPlaces _places = HandedPlaces.Of(ground, fileSystem, conversation);

    /// <summary>The ledgers read, by the instance of the step each is of: each read once however many of its legs are asked for.</summary>
    private readonly Dictionary<string, LedgerDigests> _ledgers = new(StringComparer.Ordinal);

    /// <summary>What was read of each entry, by its id.</summary>
    private readonly Dictionary<string, RedKept> _kept = new(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="run"/> with each prompt that names a red entry's log, or reads a value carried on from one
    /// (<see cref="FlowPromptFill.Retold"/>), filled again with each entry as this conversation is told it (<see cref="RedLogs.Said"/>), so no prompt names a log the step's policy keeps it from, nor holds that log's
    /// text, whatever it reads of an entry and however the run carried it there (<see cref="FlowOrigin"/>) - and told of the
    /// entries the prompts so told hand, by the ids they say, and of each they read lines of that cannot be given, for
    /// <see cref="Keep"/>: never of one whose step a prompt reads some other fact of.
    /// </summary>
    /// <param name="run">The step as the engine asks it.</param>
    public FlowStepRun Told(FlowStepRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        if (run.PromptFills.Count == 0 || run.Prompts is null || run.PromptValues is null)
        {
            return run;
        }

        var told = Told(run.PromptFills, run.PromptValues, run.RedReads);
        var prompts = new Dictionary<string, IReadOnlyList<FlowTemplate.Piece>>(run.Prompts, StringComparer.Ordinal);

        foreach (var (key, pieces) in told.Prompts)
        {
            prompts[key] = pieces;
        }

        return run with { Prompts = prompts, PromptValues = told.Values, PromptUntold = told.Untold, RedReads = told.Reds };
    }

    /// <summary>The prompts <paramref name="fills"/> fills, each filled again with each entry as this conversation is told it (<see cref="Told(FlowStepRun)"/>).</summary>
    /// <param name="fills">Each prompt to fill again (<see cref="FlowPromptFill.Retold"/>), by its key.</param>
    /// <param name="filled">What each prompt of the conversation was filled with, by its key, one that names no log among them.</param>
    /// <param name="read">The entries the prompts may hand by their ids.</param>
    public RedTold Told(IReadOnlyDictionary<string, FlowPromptFilled> fills, IReadOnlyDictionary<string, IReadOnlyList<string>> filled, IReadOnlyList<RedRead> read)
    {
        ArgumentNullException.ThrowIfNull(fills);
        ArgumentNullException.ThrowIfNull(filled);
        ArgumentNullException.ThrowIfNull(read);

        var reds = fills.Values.SelectMany(fill => fill.Reds).DistinctBy(red => red.Id, StringComparer.Ordinal).ToList();
        var logs = new RedLogs(reds);
        var prompts = new Dictionary<string, IReadOnlyList<FlowTemplate.Piece>>(StringComparer.Ordinal);
        var values = new Dictionary<string, IReadOnlyList<string>>(filled, StringComparer.Ordinal);
        var untold = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        foreach (var (key, fill) in fills)
        {
            (prompts[key], values[key], untold[key]) = fill.Over(value => logs.Said(value, NamedOf, KeptOf));
        }

        // An entry of raw lines alone that its step's records give no more says no line and no id. Where a prompt reads those
        // lines, the prompt filled with the id in their place says it, and nothing else tells it from one that reads a fact.
        var unsaid = reds.Where(red => !red.Rooted && red.Log is { } log && NamedOf(log, red) is null && KeptOf(red).Logless is null).Select(red => red.Id).ToHashSet(StringComparer.Ordinal);
        var handing = new Dictionary<string, IReadOnlyList<string>>(values, StringComparer.Ordinal);

        if (unsaid.Count > 0)
        {
            foreach (var (key, fill) in fills)
            {
                handing[key] = fill.Over(value => logs.Said(value, NamedOf, red => unsaid.Contains(red.Id) ? KeptOf(red) with { Logless = new HandedToAModel(null, [red.Id]) } : KeptOf(red))).Values;
            }
        }

        var known = reds.Concat(read).DistinctBy(red => red.Id, StringComparer.Ordinal).ToDictionary(red => red.Id, StringComparer.Ordinal);

        return new(prompts, values, untold, [.. handing.Values.SelectMany(said => said).SelectMany(KeptResults.IdsIn).Distinct(StringComparer.Ordinal).Select(id => known.GetValueOrDefault(id)).OfType<RedRead>()]);
    }

    /// <summary>
    /// Keeps whole, among the conversation's records, the digest of each red entry of <paramref name="reds"/>, under the id
    /// the prompt gives the entry's items by, with the log the entry names where the step may be handed it, by the one keeper of a
    /// handed digest (<see cref="KeptResults.HandEntry"/>): each as the records of the step that made the entry hold it. What the
    /// prompt says of each whose digest is not read there, in the prompt's order, none where every one is: the id it gives, why,
    /// and whether the log is still read by it; and of a CI check whose log is kept from the step, the page where its job failed
    /// given neither by the entry nor by those records, that it is not given and why - a line for each, so two of a check that
    /// loses both, but one where the entry holds no root and no digest is there, the page's reason the one known (<see cref="Beside"/>).
    /// </summary>
    /// <param name="reds">The entries the prompt hands.</param>
    public IReadOnlyList<string> Keep(IReadOnlyList<RedRead> reds)
    {
        ArgumentNullException.ThrowIfNull(reds);

        var unread = new List<string>();

        foreach (var red in reds)
        {
            var log = Handable(red.Log);

            // An entry that holds its log's lines alone hands no root: a step that reads the log reads them there, and its digest
            // is asked for only where it stands in the log's place.
            var kept = red.Rooted || log is null ? KeptOf(red) : null;

            KeptResults.HandEntry(fileSystem, conversation, red.Id, log, kept?.Found.Digest);

            var who = red.Leg is { } leg ? $"leg '{leg}'" : "a red check";

            if (kept?.Found.Why is { } why)
            {
                if (red.Rooted || kept.Logless?.Digest is not null)
                {
                    unread.Add($"No item of the digest '{red.Id}' names can be given: {why}{(log is not null && fileSystem.IsFileOrUnlooked(log) ? "; its log is read by that id" : string.Empty)}.");
                }
                else if (kept.Logless is null)
                {
                    unread.Add($"What {who} printed cannot be given: {why}.");
                }
            }

            // Only a check's records keep its lines apart from its digest (Beside): what they are is the page where its job failed.
            if (kept?.Unlined is { } unlined)
            {
                unread.Add($"The page where a red check's job failed cannot be given: {unlined}.");
            }
        }

        return unread;
    }

    /// <summary>
    /// <paramref name="prompt"/> as its conversation is sent it: its words, then, after a blank line, a line for each of
    /// <paramref name="unsaid"/> - what <see cref="Keep"/> said of the entries it hands, then why each value it reads is told as
    /// null (<see cref="RedTold.Untold"/>) - each said as the step's warning too: the one place a reason step's prompt and an
    /// advisor's say what they are not told.
    /// </summary>
    /// <param name="prompt">The prompt's words.</param>
    /// <param name="unsaid">What is not told of it, in order.</param>
    /// <param name="warn">Says one line as the step's warning.</param>
    public static string Said(string prompt, IReadOnlyList<string> unsaid, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(unsaid);
        ArgumentNullException.ThrowIfNull(warn);

        foreach (var why in unsaid)
        {
            warn(why);
        }

        return unsaid.Count == 0 ? prompt : $"{prompt}\n\n{string.Join('\n', unsaid)}";
    }

    /// <summary>
    /// The red legs <paramref name="legs"/> of <paramref name="agent"/>'s newest red build or test, for a continuation record:
    /// each with its digest whole as the step that ran it keeps it in its ledger, to keep where the conversation reads its
    /// items, or why it is not read there, for the record to say, and its log where the step may be handed it - where it may
    /// not, its root and its last lines as an entry with no log hands them. In the record of the attempt's own work, the digest
    /// the conversation was handed already stands where the ledger gives none now, held, not read (<see cref="AgentRedLeg.Held"/>):
    /// only one that was read replaces it, and the last lines the ledger gives no more, of an entry that holds none of its own,
    /// are said not given with the ledger's reason (<see cref="AgentRedLeg.Unlined"/>).
    /// </summary>
    /// <param name="legs">The legs, as their step's output says them.</param>
    /// <param name="agent">The agent whose worktree they ran in.</param>
    /// <param name="own">Whether the record is of the attempt's own work.</param>
    public IReadOnlyList<AgentRedLeg> Legs(IReadOnlyList<AgentRedLeg> legs, string agent, bool own)
    {
        ArgumentNullException.ThrowIfNull(legs);

        return
        [
            .. legs.Select(leg =>
            {
                var kept = OfLedger(leg.Step, agent, leg.Leg);
                string? unlined = null;
                var held = own && kept.Found.Digest is null ? Held(leg.Id) : null;

                if (held is not null)
                {
                    // The ledger's reason stands for the last lines it gives no more, where the entry holds none of its own: an
                    // entry that hands no root is told by the one its digest comes to, and by no line.
                    unlined = kept.Logless is null && (leg.Digest is null || leg.Tail is not { Count: > 0 }) ? kept.Found.Why : null;
                    kept = new(DigestFound.Of(held), kept.Logless ?? (leg.Digest is null ? ResultDigest.Handed(held, [], PhaseParsers.AsRead, log: null) : null));
                }

                var told = leg with { Log = Handable(leg.Log), Found = kept.Found, Own = own, Held = held is not null };

                if (leg.Log is null || told.Log is not null)
                {
                    return told;
                }

                // A log not handed leaves none of its text in the record but its last lines, as a prompt says the entry.
                var handed = LegRedEntry.Withheld(kept, leg.Digest is { } root ? JsonDepth.ParseNode(root) as JsonObject : null, leg.Tail ?? []);

                return told with { Digest = handed?.Digest?.ToJsonString(AgentEnvelope.Written), Tail = handed?.Lines, Unlined = unlined };
            }),
        ];
    }

    /// <summary>The digest the conversation was handed under <paramref name="id"/>, as it is kept there; null where none is, or it does not read.</summary>
    private ResultDigest? Held(string id)
    {
        try
        {
            return KeptResults.Of(fileSystem, conversation).DigestOf(id)?.Digest;
        }
        catch (Exception failed) when (KnownCauses.FileFailure(failed) || failed is JsonException)
        {
            return null;
        }
    }

    /// <summary>What <paramref name="log"/>, a log <paramref name="red"/> names, is named by to the step: its path, an id - the entry's own for its own log - or nothing.</summary>
    private string? NamedOf(string log, RedRead red)
        => _places.Named(log, ReachOf(log), string.Equals(log, red.Log, StringComparison.Ordinal) ? red.Id : null);

    /// <summary>The log where the step's policy does not keep it from it - one gone since is said so as it is read - else null.</summary>
    private string? Handable(string? log) => log is not null && ReachOf(log) != FileReach.Denied ? log : null;

    /// <summary>How the step may reach <paramref name="log"/>, by the one decision of it.</summary>
    private FileReach ReachOf(string log) => FileReaches.Of(log, _reach.Value);

    /// <summary>What the records of the step that made <paramref name="red"/> keep of it: in its ledger, or beside the entry's id where that step keeps none (<see cref="RedRead.Leg"/>). Read once.</summary>
    private RedKept KeptOf(RedRead red)
    {
        if (!_kept.TryGetValue(red.Id, out var kept))
        {
            _kept[red.Id] = kept = red.Leg is { } leg ? OfLedger(red.Instance, red.WorksIn, leg) : Beside(red);
        }

        return kept;
    }

    /// <summary>
    /// What is kept of <paramref name="red"/>, a CI check's, beside its id (<see cref="LegRedEntry.KeptBeside"/>): its digest
    /// and, where the step's policy keeps it from the entry's log, what is told in that log's place - the root and the page where
    /// the check's job failed - each file read by itself, so one that does not read leaves what the other gives, and says its
    /// own reason. That page not read where the entry holds no line of its own is said (<see cref="RedKept.Unlined"/>), the
    /// digest's root standing with none where the entry holds its log's text alone; and a digest that is not there is said to be
    /// of a check that digested nothing only where the page reads with no root and the entry holds none - where the page does
    /// not read either, of an entry that holds no root, why it does not is the one reason said.
    /// </summary>
    private RedKept Beside(RedRead red)
    {
        const string Gone = "what its step kept of it is there no more";
        var place = LegRedEntry.KeptBeside(layout.InstanceDirectory(fileSystem, red.Instance, red.WorksIn), red.Id);
        var (digest, why) = Read(() => DigestKept.Read(fileSystem, place));
        var unread = why is null ? null : $"what its step kept of it does not read: {why}";

        // A step that may read the log is told the entry as it was made: the page is asked for nowhere.
        if (red.Log is null || Handable(red.Log) is not null)
        {
            return new(digest is not null ? DigestFound.Of(digest) : DigestFound.Unread(unread ?? Gone), null);
        }

        var (logless, torn) = Read(() => LegRedEntry.ReadLogless(fileSystem, place));
        var unlined = logless is not null ? null : torn is not null ? $"what its step kept of it does not read: {torn}" : Gone;

        if (digest is null && unread is null && !red.Rooted && unlined is not null)
        {
            // Neither file gives anything, and no digest is there to say a reason of its own: the page's is the one.
            return new(DigestFound.Unread(unlined), null);
        }

        var found = digest is not null ? DigestFound.Of(digest)
            : DigestFound.Unread(unread ?? (logless is { Digest: null } && !red.Rooted ? "its step digested nothing of it" : Gone));

        return logless is not null ? new(found, logless)
            : red.Rooted ? new(found, null) { Unlined = red.Lined ? null : unlined }
            : new(found, digest is null ? null : ResultDigest.Handed(digest, [], PhaseParsers.AsRead, log: null)) { Unlined = unlined };

        // What a kept file reads as, or why it does not; neither where none is there.
        static (T? Read, string? Why) Read<T>(Func<T?> read)
            where T : class
        {
            try
            {
                return (read(), null);
            }
            catch (Exception failed) when (KnownCauses.FileFailure(failed) || failed is JsonException)
            {
                return (null, DigestKept.WhyUnread(failed));
            }
        }
    }

    /// <summary>What the ledger of the leg step <paramref name="instance"/> keeps of <paramref name="leg"/>.</summary>
    private RedKept OfLedger(string instance, string? worksIn, string leg)
    {
        if (!_ledgers.TryGetValue(instance, out var digests))
        {
            _ledgers[instance] = digests = LegStepRunner.DigestsOf(fileSystem, layout, instance, worksIn);
        }

        var (found, lines) = digests.Of(leg);

        return new(found, lines is null ? null : ResultDigest.Handed(found.Digest, lines, PhaseParsers.AsRead, log: null));
    }
}

/// <summary>A conversation's prompts as it is told them (<see cref="RedHands"/>).</summary>
/// <param name="Prompts">Each prompt filled again, in its pieces, by its key.</param>
/// <param name="Values">What each prompt of the conversation is filled with, by its key.</param>
/// <param name="Untold">Of each prompt filled again, why a value is told as null, a sentence each.</param>
/// <param name="Reds">The entries the prompts hand, for <see cref="RedHands.Keep"/>.</param>
internal sealed record RedTold(
    IReadOnlyDictionary<string, IReadOnlyList<FlowTemplate.Piece>> Prompts,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Values,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Untold,
    IReadOnlyList<RedRead> Reds);
