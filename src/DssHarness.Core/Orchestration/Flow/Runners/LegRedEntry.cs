using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a red leg's line comes to in an answer of the engine's: the one owner of a red entry, which a leg step's output
/// (<see cref="LegStepRunner.Output"/>) and the agents' leg tools - <c>measure</c>, <c>build_leg</c>, <c>run_runner</c> -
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
    /// The entries <paramref name="line"/>, a red leg's, comes to: of a sweep, one for each arm that is not as its registry
    /// says, then the leg's own where its verdict is its own - it failed outside every arm; of every other step, the leg's own.
    /// </summary>
    /// <param name="line">The red leg's line of the ledger.</param>
    /// <param name="arms">Whether the leg was swept, whose entries each name their arm.</param>
    /// <param name="logOf">Where the leg's log of a phase it did not pass is, as its reader may open it; null where it is nowhere it may. None where not given.</param>
    public static IReadOnlyList<JsonObject> Of(LedgerLine line, bool arms, Func<LedgerLine, string?, string?>? logOf)
    {
        ArgumentNullException.ThrowIfNull(line);

        var entries = new List<JsonObject>();
        var redArms = arms ? line.Arms.Where(arm => FlowLegVerdicts.ClassOf(arm.Verdict) == FlowLegClass.Red).ToList() : [];

        foreach (var arm in redArms)
        {
            entries.Add(Entry(line.Leg, arm.Verdict, phase: null, arm.Detail, [], arms, arm.Arm, failedUnits: null, digest: null, log: null));
        }

        // The leg's own entry, where its verdict is its own - it failed outside every arm - and not one of its arms': a
        // sweep's leg is red by the worst of its own verdicts and its arms', and neither hides the other.
        if (!redArms.Any(arm => arm.Verdict == line.Verdict))
        {
            entries.Add(LegsOwn(line, arms, logOf));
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
    /// <param name="logOf">Where the leg's log of a phase is, as its reader may open it; null where it is nowhere it may. None where not given.</param>
    public static JsonObject Unpassed(LedgerLine line, Func<LedgerLine, string?, string?>? logOf)
    {
        ArgumentNullException.ThrowIfNull(line);

        return LegsOwn(line, arms: false, logOf);
    }

    /// <summary>The leg's own entry, its verdict its own and not an arm's: of every red leg, and of a leg that neither passed nor is red.</summary>
    private static JsonObject LegsOwn(LedgerLine line, bool arms, Func<LedgerLine, string?, string?>? logOf)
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
                    ["log"] = logOf?.Invoke(line, shard.Phase),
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
                    ["log"] = logOf?.Invoke(line, whole.Phase),
                };
            }
        }

        return entry;
    }

    /// <summary>One entry: the leg's or an arm's, as <see cref="Of"/> says it.</summary>
    private static JsonObject Entry(string leg, LegVerdict verdict, string? phase, string detail, IReadOnlyList<string> tail, bool arms, string? arm, FailedUnits? failedUnits, ResultDigest? digest, string? log)
    {
        // What the phase printed, every line once and none out of reach: the digest, and the raw lines it does not say - its
        // last lines beside it too where no log of the phase is here to read.
        var handed = ResultDigest.Handed(digest, tail, PhaseParsers.AsRead, logHere: log is not null);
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
            ["log"] = log,
        };

        // A sweep's entry names its arm, or none where the leg failed outside every arm; no other step's has the key.
        if (arms)
        {
            entry["arm"] = arm;
        }
        else
        {
            // The units the leg's build failed, as the ledger's --json says them, where its own tool failed it: the tail holds
            // a build's last lines alone, and a build that went on past its first failure ends far from them.
            entry["failedUnits"] = failedUnits is null ? null : JsonSerializer.SerializeToNode(failedUnits.Document(path => path), ReportJson.Options);
        }

        return entry;
    }
}
