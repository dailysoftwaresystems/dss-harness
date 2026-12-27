using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Text;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a red leg's line comes to in an answer of the engine's: the one owner of a red entry, which a leg step's output
/// (<see cref="LegStepRunner.Output"/>) and the agents' leg tools - <c>measure</c>, <c>list_tests</c>, <c>build_leg</c>, <c>run_runner</c> -
/// read alike, so what a step is handed of a red leg and what an agent's call is answered with are one document. Each
/// entry holds the leg, its verdict, the phase that did not pass, the ledger's line for it, the digest of what the phase
/// printed with the raw lines beside it the digest does not hold, and the log that phase wrote, whose lines the digest's
/// ranges number; a sweep's entries each name their arm, and a sharded leg's names each shard that did not pass. What a
/// leg that neither passed nor is red shows (<see cref="Unpassed"/>) is the same entry, by the same builder, so what a
/// leg's failure shows is decided once.
/// </summary>
public static class LegRedEntry
{
    /// <summary>
    /// The red entries the output of a step that ran legs holds (its <c>red</c>), each as a record of the agent's work says it
    /// (<see cref="Agents.AgentRedLeg"/>): the leg, its phase, the ledger's line for it, what the phase printed digested, the raw
    /// lines the entry carries beside it, and the log it names. Empty where the output holds none.
    /// </summary>
    /// <param name="output">The step's output; null where it has none.</param>
    /// <param name="step">The instance of the step whose output it is, which each red leg names (<see cref="Agents.AgentRedLeg.Step"/>).</param>
    public static IReadOnlyList<Agents.AgentRedLeg> In(JsonNode? output, string step)
    {
        if (output is not JsonObject answered || answered["red"] is not JsonArray { Count: > 0 } entries)
        {
            return [];
        }

        var legs = new List<Agents.AgentRedLeg>();

        foreach (var red in entries.OfType<JsonObject>())
        {
            if (TextOf(red["leg"]) is { } leg && TextOf(red["detail"]) is { } detail)
            {
                // What a red result printed, typed and said for a model, so the step that goes on starts from the first
                // error - written as every JSON an agent reads is (AgentEnvelope.Written), so what the tool printed reads as
                // it printed it; the raw lines beside it, so a leg no parser read is never said by its line alone.
                var digest = red["digest"] is { } typed && typed.GetValueKind() == JsonValueKind.Object ? typed.ToText(Agents.AgentEnvelope.Written) : null;
                IReadOnlyList<string> tail = red["tail"] is JsonArray lines ? [.. lines.Select(TextOf).OfType<string>()] : [];

                // Its log, whose lines the digest's ranges number, as the entry names it - the copy the step kept beside its
                // ledger in an agent's worktree; the record copies it, so it points into no run's records.
                legs.Add(new Agents.AgentRedLeg(leg, TextOf(red["phase"]) ?? string.Empty, detail, digest, tail, TextOf(red["log"])) { Step = step });
            }
        }

        return legs;
    }

    /// <summary>
    /// Each entry of the <c>red</c> of <paramref name="output"/>, a step's whose runner digested what was red, that hands a
    /// root or names a log, as what the engine keeps of it: the id its items are read by - the entry's <c>read</c>, which its
    /// maker wrote, or the one it would have (<see cref="IdOf"/>) - whose digest that is, and each log it names, so an entry is
    /// known wherever a copy of it goes (<see cref="RedReads"/>). The one reader of it, of every step type's.
    /// </summary>
    /// <param name="output">The step's output; null where it has none.</param>
    /// <param name="instance">The step's instance.</param>
    /// <param name="worksIn">The agent it works in; null where it names none.</param>
    public static IEnumerable<RedRead> ReadsIn(JsonNode? output, string instance, string? worksIn)
        => ((output as JsonObject)?["red"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(entry =>
            {
                var rooted = entry["digest"] is JsonObject && TextOf(entry["read"]) is not null;
                var log = TextOf(entry["log"]);

                IReadOnlyList<string> beside = [.. (entry["shards"] as JsonArray ?? []).Append(entry[LegWhole.Name]).Select(part => TextOf((part as JsonObject)?["log"])).OfType<string>()];

                return (rooted || log is not null || beside.Count > 0) && (TextOf(entry["read"]) ?? IdOf(entry, instance)) is { } id
                    ? new RedRead(id, instance, worksIn, TextOf(entry["name"]) is null ? TextOf(entry["leg"]) : null, log)
                    {
                        Rooted = rooted,
                        Lined = rooted && entry[LinesOf(entry)] is JsonArray { Count: > 0 },
                        Beside = beside,
                    }
                    : null;
            })
            .OfType<RedRead>();

    /// <summary>
    /// The id the red entry <paramref name="entry"/> of the step <paramref name="instance"/> is handed by
    /// (<see cref="Agents.Runtime.KeptResults.EntryId"/>): of a check of CI's its name and address, for two checks may share a
    /// name; of every other its leg's. Null where it names neither.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="instance">The step's instance.</param>
    public static string? IdOf(JsonObject entry, string instance)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return (TextOf(entry["name"]) is { } check ? $"{check}\n{TextOf(entry["url"])}" : TextOf(entry["leg"])) is { Length: > 0 } told
            ? Agents.Runtime.KeptResults.EntryId(instance, told)
            : null;
    }

    /// <summary>Whether <paramref name="value"/> is an entry that names a log, whose members are told with it.</summary>
    internal static bool Is(FlowValue value) => Is(value.Held);

    /// <summary>Whether <paramref name="node"/>, as the run holds it, is an entry that names a log (<see cref="Is(FlowValue)"/>).</summary>
    internal static bool Is(JsonNode? node) => node is JsonObject entry && entry["log"] is not null;

    /// <summary>
    /// What a red entry hands a reader its log is kept from, a prompt's and a continuation record's alike: the root and the
    /// phase's last lines, or of a CI check the page where its job failed, beside it as its step's records keep them, or - those giving it no more - the root it holds with the lines it
    /// holds; null where it holds none, for nothing tells a log's last lines from the whole of it.
    /// </summary>
    /// <param name="kept">What the records of the entry's step keep of it.</param>
    /// <param name="root">The root the entry holds; null where it holds lines alone.</param>
    /// <param name="lines">The lines it holds.</param>
    internal static HandedToAModel? Withheld(RedKept kept, JsonObject? root, IReadOnlyList<string> lines)
        => kept.Logless ?? (root is null ? null : new HandedToAModel(root, lines));

    /// <summary>
    /// Says the red entry <paramref name="entry"/> to a reader its log is named to as <paramref name="named"/>, where its maker
    /// named it by its path: as it was made where that path is what it is named by; by the id alone where an id is, which
    /// <c>read_result</c> takes an item by as it stands; and where it is named by nothing, as an entry whose log is nowhere its
    /// reader may read is made - the phase's last lines, or of a CI check the page where its job failed, beside the root, never the whole log in their place, an item of the root read
    /// by the entry's id (<see cref="Withheld"/>).
    /// </summary>
    /// <param name="entry">The entry, changed in its place.</param>
    /// <param name="named">What the log is named by; null where it is named by nothing.</param>
    /// <param name="id">The entry's id.</param>
    /// <param name="kept">What the records of the entry's step keep of it, asked only where the log is named by nothing.</param>
    internal static void Say(JsonObject entry, string? named, string id, Func<RedKept> kept)
    {
        if (string.Equals(named, TextOf(entry["log"]), StringComparison.Ordinal))
        {
            return;
        }

        entry["log"] = named;

        if (named is not null)
        {
            if (string.Equals(TextOf(entry["read"]), named, StringComparison.Ordinal))
            {
                entry.Remove("read");
            }

            return;
        }

        var lines = LinesOf(entry);
        var handed = Withheld(kept(), entry["digest"] as JsonObject, [.. (entry[lines] as JsonArray ?? []).Select(TextOf).OfType<string>()]);

        entry[lines] = new JsonArray([.. (handed?.Lines ?? []).Select(line => (JsonNode?)line)]);
        entry["digest"] = handed?.Digest?.Copy();

        if (handed?.Digest is not null)
        {
            Read(entry, id);
        }
    }

    /// <summary>The member that holds the raw lines beside a leg's digest.</summary>
    private const string LegLines = "tail";

    /// <summary>The member that holds the raw lines beside a red check's digest.</summary>
    internal const string CheckLines = "failing";

    /// <summary>The member of <paramref name="entry"/> that holds the raw lines beside its digest: a red check's <see cref="CheckLines"/>, every other's <see cref="LegLines"/>.</summary>
    private static string LinesOf(JsonObject entry) => entry.ContainsKey(CheckLines) ? CheckLines : LegLines;

    /// <summary>What follows the place a step that keeps no ledger keeps a red entry by in the name of the file that holds what the entry hands a reader its log is kept from.</summary>
    internal const string LoglessExtension = ".logless.json";

    /// <summary>
    /// Keeps what a red entry hands a reader its log is kept from - <paramref name="handed"/>, the root and the raw lines beside
    /// it - by <paramref name="place"/>, for a step that keeps no ledger to make it of again (<see cref="KeptBeside"/>).
    /// </summary>
    internal static void KeepLogless(IFileSystem fileSystem, string place, HandedToAModel handed)
        => fileSystem.WriteAllTextAtomic(
            place + LoglessExtension,
            new JsonObject { ["lines"] = new JsonArray([.. handed.Lines.Select(line => (JsonNode?)line)]), ["digest"] = handed.Digest?.Copy() }.ToText(Agents.AgentEnvelope.Written),
            CancellationToken.None);

    /// <summary>What <see cref="KeepLogless"/> kept by <paramref name="place"/>; null where nothing is kept there.</summary>
    /// <exception cref="JsonException">The file holds no such thing.</exception>
    internal static HandedToAModel? ReadLogless(IFileSystem fileSystem, string place)
        => !LoglessKept(fileSystem, place) ? null
            : JsonDepth.ParseNode(fileSystem.ReadAllText(place + LoglessExtension)) is JsonObject kept && kept["lines"] is JsonArray lines
                ? new HandedToAModel(kept["digest"]?.Copy() as JsonObject, [.. lines.Select(TextOf).OfType<string>()])
                : throw new JsonException("'lines' is no list");

    /// <summary>Whether what an entry says where its log is named by nothing is kept beside <paramref name="place"/> (<see cref="KeepLogless"/>).</summary>
    internal static bool LoglessKept(IFileSystem fileSystem, string place) => fileSystem.IsFileOrUnlooked(place + LoglessExtension);

    /// <summary>
    /// What a step that keeps no ledger keeps the digest of its red entry <paramref name="id"/> whole beside
    /// (<see cref="DigestKept"/>): among the logs of its records, named for the id.
    /// </summary>
    /// <param name="directory">The step's directory.</param>
    /// <param name="id">The entry's id.</param>
    public static string KeptBeside(string directory, string id) => Path.Combine(directory, OrchestratorLayout.StepLogsDirectoryName, id);

    /// <summary>
    /// The entries <paramref name="line"/>, a red leg's, comes to: of a sweep, one for each arm that is not as its registry
    /// says, then the leg's own where its verdict is its own - it failed outside every arm; of every other step, the leg's own.
    /// </summary>
    /// <param name="line">The red leg's line of the ledger.</param>
    /// <param name="arms">Whether the leg was swept, whose entries each name their arm.</param>
    /// <param name="logOf">The leg's log of a phase it did not pass, as its reader may open it; null where it is nowhere it may. None where not given.</param>
    public static IReadOnlyList<JsonObject> Of(LedgerLine line, bool arms, Func<LedgerLine, string?, RedLog?>? logOf)
        => [.. Digested(line, arms, logOf).Select(red => red.Entry)];

    /// <summary>
    /// The entries <see cref="Of"/> gives, each with the typed digest it was made from - null for an arm's, whose verdict is
    /// its detail, and for a leg no digest was read of - so the engine reads what was digested whatever the entry hands its
    /// reader (<see cref="FlowStepResult.RedDigests"/>).
    /// </summary>
    /// <param name="line">The red leg's line of the ledger.</param>
    /// <param name="arms">Whether the leg was swept, whose entries each name their arm.</param>
    /// <param name="logOf">The leg's log of a phase it did not pass, as its reader may open it; null where it is nowhere it may. None where not given.</param>
    internal static IReadOnlyList<(JsonObject Entry, ResultDigest? Digest)> Digested(LedgerLine line, bool arms, Func<LedgerLine, string?, RedLog?>? logOf)
    {
        ArgumentNullException.ThrowIfNull(line);
        line = line.ForAModel();

        var entries = new List<(JsonObject, ResultDigest?)>();
        var redArms = arms ? line.Arms.Where(arm => FlowLegVerdicts.ClassOf(arm.Verdict) == FlowLegClass.Red).ToList() : [];

        foreach (var arm in redArms)
        {
            entries.Add((Entry(line.Leg, arm.Verdict, phase: null, arm.Detail, [], arms, arm.Arm, failedUnits: null, digest: null, log: null), null));
        }

        // The leg's own entry, where its verdict is its own - it failed outside every arm - and not one of its arms': a
        // sweep's leg is red by the worst of its own verdicts and its arms', and neither hides the other.
        if (!redArms.Any(arm => arm.Verdict == line.Verdict))
        {
            entries.Add((LegsOwn(line, arms, logOf), line.Digest));
        }

        return entries;
    }

    /// <summary>
    /// What <paramref name="line"/> shows, a leg's that neither passed nor is red - it reached no verdict of its own, or it
    /// failed in a way that is no finding about the code: the entry its own red one would be, by the one builder - the
    /// phase it ended in, the ledger's line for it, the digest of what it printed with the raw lines beside it the digest
    /// does not hold, and the log that phase wrote - so its last lines and its log are one read away, as a red leg's are.
    /// </summary>
    /// <param name="line">The leg's line of the ledger.</param>
    /// <param name="logOf">The leg's log of a phase, as its reader may open it; null where it is nowhere it may. None where not given.</param>
    public static JsonObject Unpassed(LedgerLine line, Func<LedgerLine, string?, RedLog?>? logOf)
    {
        ArgumentNullException.ThrowIfNull(line);

        return LegsOwn(line.ForAModel(), arms: false, logOf);
    }

    /// <summary>The leg's own entry, its verdict its own and not an arm's: of every red leg, and of a leg that neither passed nor is red.</summary>
    private static JsonObject LegsOwn(LedgerLine line, bool arms, Func<LedgerLine, string?, RedLog?>? logOf)
    {
        var entry = Entry(line.Leg, line.Verdict, line.TailPhase, line.Detail, line.LogTail, arms, arm: null, line.FailedUnits, line.Digest, logOf?.Invoke(line, line.TailPhase));

        // The entry's phase, tail and log are one shard's, so each that did not pass is named beside them with its
        // own: a shard whose runner crashed says so nowhere else. No other leg's entry has the key.
        if (line.Shards is { } shards)
        {
            entry["shards"] = new JsonArray(
            [
                .. shards.Ran.Where(shard => shard.Detail is not null).Select(shard => (JsonNode)new JsonObject
                {
                    ["shard"] = LegShard.NameOf(shard.Index, shard.Count),
                    ["verdict"] = shard.Verdict,
                    ["detail"] = shard.Detail,
                    ["unreported"] = new JsonArray([.. (shard.Unreported ?? []).Select(unit => (JsonNode?)unit)]),
                    ["undealt"] = new JsonArray([.. (shard.Undealt ?? []).Select(test => (JsonNode?)test.Describe())]),
                    ["log"] = logOf?.Invoke(line, shard.Phase)?.Named,
                }),
            ]);

            // Shards that each passed, and were not shown to run what their whole command does.
            if (shards.Whole is { Holds: false } whole)
            {
                entry[LegWhole.Name] = new JsonObject
                {
                    ["verdict"] = whole.Verdict,
                    ["detail"] = whole.Detail,
                    ["missed"] = new JsonArray([.. (whole.Missed ?? []).Select(test => (JsonNode?)test)]),
                    ["added"] = new JsonArray([.. (whole.Added ?? []).Select(test => (JsonNode?)test)]),
                    ["log"] = logOf?.Invoke(line, whole.Phase)?.Named,
                };
            }
        }

        return entry;
    }

    /// <summary>One entry: the leg's or an arm's, as <see cref="Of"/> says it.</summary>
    private static JsonObject Entry(string leg, LegVerdict verdict, string? phase, string detail, IReadOnlyList<string> tail, bool arms, string? arm, FailedUnits? failedUnits, ResultDigest? digest, RedLog? log)
    {
        // What the phase printed, every line once and none out of reach: the digest, and the raw lines it does not say - its
        // last lines beside it too where no log of the phase is here to read - or the whole log alone where the digest was
        // read from it alone and it costs less.
        var handed = ResultDigest.Handed(digest, tail, PhaseParsers.AsRead, log?.Whole);
        var entry = new JsonObject
        {
            ["leg"] = leg,
            ["verdict"] = Verdicts.Display(verdict),
            ["phase"] = phase,
            ["detail"] = detail,
            ["tail"] = new JsonArray([.. handed.Lines.Select(line => (JsonNode?)line)]),
            ["digest"] = handed.Digest,

            // The log the phase wrote, whose lines the digest's ranges number - a host's brought back: one read away from
            // the entry.
            ["log"] = log?.Named,
        };

        // Beside the root handed, the id read_result reads an item of the root's rows by - that item whole and the log's lines
        // it was read from: a leg tool's, its digest kept whole for the id as the entry is made, and a leg step's, kept by the
        // runner of each conversation the entry is handed.
        if (handed.Digest is not null && digest is not null && log?.Read?.Invoke(digest) is { } read)
        {
            Read(entry, read);
        }

        // A sweep's entry names its arm, or none where the leg failed outside every arm; no other step's has the key.
        if (arms)
        {
            entry["arm"] = arm;
        }
        else
        {
            // The units the leg's build failed, as the ledger's --json says them, where its own tool failed it: the tail holds
            // a build's last lines alone, and a build that went on past its first failure ends far from them.
            entry["failedUnits"] = failedUnits is null ? null : JsonDepth.ToNode(failedUnits.Document(path => path), ReportJson.Options);
        }

        return entry;
    }

    /// <summary>
    /// Writes <paramref name="read"/> as <paramref name="entry"/>'s <c>read</c>, where one is kept and the entry does not say
    /// it already - an entry whose <c>log</c> is that id, which <c>read_result</c> takes an item by as it stands, so no id is
    /// said twice: the one writer of the member.
    /// </summary>
    internal static void Read(JsonObject entry, string? read)
    {
        if (read is not null && !string.Equals(read, TextOf(entry["log"]), StringComparison.Ordinal))
        {
            entry["read"] = read;
        }
    }

    /// <summary>A member's text; null where it holds none.</summary>
    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
}

/// <summary>
/// A red entry that hands a root or names a log, its own or a shard's, of the output of a step whose runner digested what was red, as the engine
/// keeps it: the id its items are read by, and whose digest that is - which a conversation's runner keeps whole under the id
/// once the conversation is handed the entry (<see cref="RedReads"/>) - and the logs it names, which that runner says as the
/// step may reach each (<see cref="RedLogs"/>).
/// </summary>
/// <param name="Id">The id a conversation's <c>read_result</c> reads the entry's items by (<see cref="Agents.Runtime.KeptResults.EntryId"/>).</param>
/// <param name="Instance">The instance of the step the entry is of, whose records hold the digest whole: beside the entry's id (<see cref="LegRedEntry.KeptBeside"/>), else in its ledger.</param>
/// <param name="WorksIn">The agent that step works in; null where it names none.</param>
/// <param name="Leg">
/// The leg the step's ledger holds the digest by; null where the step keeps no ledger, the digest kept beside the entry's id
/// then - a wait for CI's, whatever leg its check is of: where the digest is kept is told as the entry is taken, never tried.
/// </param>
/// <param name="Log">The log the entry names; null where it names none.</param>
public sealed record RedRead(string Id, string Instance, string? WorksIn, string? Leg, string? Log)
{
    /// <summary>Whether the entry as it was made hands a root, and its id with it; false where it holds raw lines alone.</summary>
    public bool Rooted { get; init; } = true;

    /// <summary>
    /// Whether the entry as it was made holds lines of its own beside its root - its phase's last lines, or of a CI check the
    /// page where its job failed - which a reader its log is kept from is told as they stand; false where it holds none beside
    /// it, or no root.
    /// </summary>
    public bool Lined { get; init; }

    /// <summary>The logs the entry names beside its own: a shard's that did not pass, its whole command's.</summary>
    public IReadOnlyList<string> Beside { get; init; } = [];
}

/// <summary>What the records of the step that made a red entry keep of it.</summary>
/// <param name="Found">The digest whole, or why there is none.</param>
/// <param name="Logless">What the entry hands a reader its log is kept from: the root, and beside it the phase's last lines, or of a CI check the page where its job failed; null where the records give it no more.</param>
internal sealed record RedKept(DigestFound Found, HandedToAModel? Logless)
{
    /// <summary>
    /// Why the lines a reader its log is kept from is told beside the root - of a CI check the page where its job failed - are
    /// not given, where the records keep them apart from the digest, they are not read, and the entry holds none of its own;
    /// null where they are given, or were not asked for.
    /// </summary>
    public string? Unlined { get; init; }
}

/// <summary>
/// The red entries of a run that hand a root or name a log, each by the id its maker gave it: taken as the engine takes the
/// output of the step that made it, and found again in whatever a conversation is handed by the id the entry carries - read of
/// the step, of the iteration before, of what raised a handler, through a use's input or its outputs, gathered by a group, or
/// said by the run's own words - or by a log it names (<see cref="Logs"/>), so one rule gives every entry its reads, whatever
/// step made it and whatever brought it there. An id the run gave no entry - one a model wrote - is found nowhere, and what is
/// found is what the engine kept: never a log a copy of the entry names.
/// </summary>
public sealed class RedReads
{
    private readonly Dictionary<string, RedRead> _taken = new(StringComparer.Ordinal);

    /// <summary>The logs the entries name.</summary>
    public RedLogs Logs { get; } = new([]);

    /// <summary>Takes <paramref name="entries"/>, a step's, each in the place of what an earlier attempt of the step left under its id.</summary>
    /// <param name="entries">The entries (<see cref="LegRedEntry.ReadsIn"/>).</param>
    public void Take(IEnumerable<RedRead> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        foreach (var entry in entries)
        {
            _taken[entry.Id] = entry;
            Logs.Take(entry);
        }
    }

    /// <summary>The entries <paramref name="texts"/> hand, by the ids they say, each once, in the order they are first said: one pass over the texts.</summary>
    /// <param name="texts">What a conversation's prompt was filled with.</param>
    public IReadOnlyList<RedRead> In(IEnumerable<string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);

        return [.. texts.SelectMany(Agents.Runtime.KeptResults.IdsIn).Distinct(StringComparer.Ordinal).Select(id => _taken.GetValueOrDefault(id)).OfType<RedRead>()];
    }
}

/// <summary>
/// The logs red entries name, each with its entry, and the one reading of where a value names one: a text that is its path -
/// an entry's <c>log</c>, a shard's - never a path inside a longer text, for a text made of an entry says where it came from
/// (<see cref="FlowOrigin"/>). Each value is gone over once, whatever its depth and however many entries the run holds.
/// </summary>
public sealed class RedLogs
{
    private readonly Dictionary<string, RedRead> _byLog = new(StringComparer.Ordinal);

    /// <summary>The logs <paramref name="entries"/> name.</summary>
    /// <param name="entries">The entries.</param>
    public RedLogs(IEnumerable<RedRead> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        foreach (var entry in entries)
        {
            Take(entry);
        }
    }

    /// <summary>Takes the logs <paramref name="entry"/> names, its own the entry's whoever else names it.</summary>
    /// <param name="entry">The entry.</param>
    internal void Take(RedRead entry)
    {
        foreach (var log in entry.Beside)
        {
            _ = _byLog.TryAdd(log, entry);
        }

        if (entry.Log is { } own)
        {
            _byLog[own] = entry;
        }
    }

    /// <summary>The entries whose logs <paramref name="values"/> name, each once, in the order they are first named.</summary>
    /// <param name="values">What a prompt's names read.</param>
    public IReadOnlyList<RedRead> In(IEnumerable<FlowValue> values) => [.. NamedIn(values).Select(log => _byLog[log]).DistinctBy(red => red.Id, StringComparer.Ordinal)];

    /// <summary>The logs <paramref name="values"/> name, by their paths, each once, in the order they are first named.</summary>
    /// <param name="values">What was read of the run.</param>
    internal IReadOnlyCollection<string> NamedIn(IEnumerable<FlowValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        return _byLog.Count == 0 ? [] : [.. values.SelectMany(value => TextsOf(value.ToNode())).Select(text => text.Text).Where(_byLog.ContainsKey).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// <paramref name="value"/> as a step is told it: each log it names said as <paramref name="named"/> names it - null where
    /// by nothing - and each entry whose own log that is told so whole (<see cref="LegRedEntry.Say"/>), wherever in the value
    /// either stands.
    /// </summary>
    /// <param name="value">The value, as the run holds it.</param>
    /// <param name="named">What a log is named by to the step, given its path and the entry whose it is.</param>
    /// <param name="kept">What the records of an entry's step keep of it.</param>
    internal FlowValue Said(FlowValue value, Func<string, RedRead, string?> named, Func<RedRead, RedKept> kept)
    {
        if (value.IsMissing || _byLog.Count == 0)
        {
            return value;
        }

        // One value that is a text stands in a list of its own, so each text has a place it is said again in.
        var held = new JsonArray(value.ToNode());
        Say(held, named, kept);

        return FlowValue.Of(held[0]);
    }

    /// <summary>Says each log <paramref name="node"/> names again, in its place (<see cref="Said"/>).</summary>
    private void Say(JsonNode node, Func<string, RedRead, string?> named, Func<RedRead, RedKept> kept)
    {
        foreach (var (holder, key, text) in TextsOf(node).ToList())
        {
            if (_byLog.TryGetValue(text, out var red))
            {
                var said = named(text, red);

                // The entry itself, its own log told: a copy of a member of it alone holds no line of the log's.
                if (key is "log" && holder is JsonObject entry && string.Equals(red.Log, text, StringComparison.Ordinal) && LegRedEntry.IdOf(entry, red.Instance) == red.Id)
                {
                    LegRedEntry.Say(entry, said, red.Id, () => kept(red));
                }
                else if (!string.Equals(said, text, StringComparison.Ordinal))
                {
                    Set(holder, key, said);
                }
            }
        }

        static void Set(JsonNode holder, object key, string? said)
        {
            if (holder is JsonArray list)
            {
                list[(int)key] = said;
            }
            else
            {
                holder[(string)key] = said;
            }
        }
    }

    /// <summary>Each text <paramref name="node"/> holds, with what holds it and the key or the index it stands at there; on a stack of the walk's own.</summary>
    private static IEnumerable<(JsonNode Holder, object Key, string Text)> TextsOf(JsonNode? node)
    {
        var pending = new Stack<JsonNode>();

        switch (node)
        {
            case JsonArray or JsonObject:
                pending.Push(node);
                break;
            case JsonValue alone when alone.GetValueKind() == JsonValueKind.String:
                yield return (node, string.Empty, alone.GetValue<string>());
                break;
        }

        while (pending.TryPop(out var holder))
        {
            var members = holder is JsonObject map ? map.Select(member => ((object)member.Key, member.Value)) : ((JsonArray)holder).Select((item, at) => ((object)at, item));

            foreach (var (key, member) in members.ToList())
            {
                Work.Step();

                if (member is JsonValue value)
                {
                    if (value.GetValueKind() == JsonValueKind.String)
                    {
                        yield return (holder, key, value.GetValue<string>());
                    }
                }
                else if (member is not null)
                {
                    pending.Push(member);
                }
            }
        }
    }
}

/// <summary>
/// A red leg's log of a phase as its entry says it (<see cref="LegRedEntry"/>): what the entry names it by for its reader -
/// its path, or the id <c>read_result</c> gives it by - and the whole log as it is on this machine, which tells what a model
/// would pay for it whole (<see cref="ResultDigest.Handed"/>); both (<see cref="Of"/>) or neither (<see cref="None"/>), no
/// other way to make one - a log its reader may not open, or one that is not here, is named by nothing and weighs nothing -
/// and, where the reader keeps the digests it is handed, how it reads the root's items whatever the log is
/// (<see cref="Read"/>).
/// </summary>
public sealed record RedLog
{
    private RedLog(string? named, WholeLog? whole) => (Named, Whole) = (named, whole);

    /// <summary>What the entry names the log by; null where it names it by nothing.</summary>
    public string? Named { get; }

    /// <summary>The whole log, on this machine; null where the entry names no log.</summary>
    public WholeLog? Whole { get; }

    /// <summary>
    /// The id <c>read_result</c> reads the digest whose root the entry hands by, the digest kept whole for it so an item of
    /// the root's rows is one read away (<see cref="Agents.Runtime.KeptResults.HandDigest"/>) - the log's id where a log is
    /// handed with it, which the entry says once, as its <c>log</c>, where it names the log by it; else the digest's own; and of
    /// a step's entry its name (<see cref="Agents.Runtime.KeptResults.EntryId"/>), under which the runner of each conversation
    /// handed it keeps the digest (<see cref="RedReads"/>).
    /// </summary>
    public Func<ResultDigest, string?>? Read { get; init; }

    /// <summary>No log: an entry that names none, whose root's items its reader may read all the same (<see cref="Read"/>).</summary>
    public static RedLog None { get; } = new(named: null, whole: null);

    /// <summary>The log named <paramref name="named"/> whose whole is <paramref name="whole"/>; null where either is not there.</summary>
    /// <param name="named">What the entry names the log by; null where its reader may not open it.</param>
    /// <param name="whole">The whole log; null where it is not on this machine.</param>
    public static RedLog? Of(string? named, WholeLog? whole) => named is null || whole is null ? null : new RedLog(named, whole);
}
