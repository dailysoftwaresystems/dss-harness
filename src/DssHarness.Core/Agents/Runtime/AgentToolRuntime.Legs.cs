using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The leg tools beside <c>measure</c>: <c>build_leg</c> and <c>run_runner</c>, each answered by what the run was given
/// (<see cref="AgentLegs"/>) and recorded as each of their calls is.
/// </summary>
public sealed partial class AgentToolRuntime
{
    /// <summary>
    /// <c>build_leg</c>: the legs the call names built by what the run was given (<see cref="AgentLegs.Build"/>), as a
    /// build step builds them, tested nothing; answered with what they came to (<see cref="AgentLegCalls.Said"/>) - done
    /// where every leg built, failed otherwise - and kept, masked, in the call's own records.
    /// </summary>
    /// <param name="callId">The call's id, as the run's stored stream records it.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> BuildLegAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        if (SecretIn(input) is { } secret)
        {
            return secret;
        }

        var records = AgentLegCalls.RecordsOf(_run.StepDirectory, AgentLegCalls.BuildToolName, callId);
        var call = new AgentBuildCall(callId, Texts(input, "legs"), Flag(input, "keep_going"), records) { Reads = Readable, HoldTree = LegTreeHold };
        var asked = new JsonObject { ["legs"] = new JsonArray([.. call.Legs.Select(leg => (JsonNode)leg)]), ["keepGoing"] = call.KeepGoing };

        return LegAnswer(AgentLegCalls.Said(asked, await _run.Legs!.Build!(call, cancellationToken).ConfigureAwait(false), records), records);
    }

    /// <summary>
    /// <c>run_runner</c>: the runner the call names run by what the run was given (<see cref="AgentLegs.RunRunner"/>), as
    /// a run step runs it, on the legs it names - the runner's own where it names none - with the values it gives its
    /// action's inputs; answered with what they came to (<see cref="AgentLegCalls.Said"/>) - done where every leg passed,
    /// failed otherwise - and kept, masked, in the call's own records. A runner that writes the tree is followed as every
    /// write is, inside what its legs hold of the tree (<see cref="RunnerWroteAsync"/>).
    /// </summary>
    /// <param name="callId">The call's id, as the run's stored stream records it.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> RunRunnerAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        if (SecretIn(input) is { } secret)
        {
            return secret;
        }

        var inputs = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var given in input["inputs"] as JsonArray ?? [])
        {
            var name = given!["name"]!.GetValue<string>();

            if (!inputs.TryAdd(name, given["value"]!.GetValue<string>()))
            {
                return Answer.NotRun($"inputs gives '{name}' twice: give each input one value");
            }
        }

        var records = AgentLegCalls.RecordsOf(_run.StepDirectory, AgentLegCalls.RunRunnerToolName, callId);
        var call = new AgentRunnerCall(callId, Text(input, "runner")!, Texts(input, "legs"), inputs, records) { Reads = Readable, HoldTree = LegTreeHold, TreeWritten = RunnerWroteAsync };
        var asked = new JsonObject
        {
            ["runner"] = call.Runner,
            ["legs"] = new JsonArray([.. call.Legs.Select(leg => (JsonNode)leg)]),
            ["inputs"] = new JsonObject([.. inputs.Select(each => KeyValuePair.Create(each.Key, (JsonNode?)each.Value))]),
        };
        var ran = await _run.Legs!.RunRunner!(call, cancellationToken).ConfigureAwait(false);

        return LegAnswer(AgentLegCalls.Said(asked, ran, records), records);
    }

    /// <summary>
    /// What follows a runner's writes of the tree, as every write is followed (<see cref="FollowedAsync"/>): the run's graph
    /// synced by what the tree holds now, by no path, for the runner may have written anything. Run by the call's legs as
    /// the last that worked in the tree leaves it, however it ended, still inside what they hold of it - a side-task's hold
    /// of the main tree's write lock - so the sync reads the tree as the runner left it, never once a fold that waited for
    /// the lock has begun to write it (<see cref="Runs.LegRunRequest.TreeWritten"/>).
    /// </summary>
    private Task RunnerWroteAsync() => FollowedAsync(AgentGraphWrite.Command(AgentLegCalls.RunRunnerToolName));

    /// <summary>
    /// What a leg tool call's legs hold of the main tree: for a side-task, the main tree's write lock - taken by the one
    /// owner of a leg run's order once a leg that works in the main checkout is admitted, never while it waits for its slot,
    /// and held for its work (<see cref="Runs.LegRunRequest.TreeHold"/>) - its wait said in the chat as every take's is;
    /// none for a step's agent, whose legs work in its own tree.
    /// </summary>
    private Func<CancellationToken, Task<IDisposable?>>? LegTreeHold => _run.Ground is { SideTask: true } ? TreeHeldAsync : null;

    /// <summary>
    /// Takes the main tree's write lock for a side-task's leg's work: its wait said in the chat where it waited, and a lock
    /// that cannot be taken refused in the lock's own words (13), which ends the call's leg run as a refusal, nothing more
    /// of it run.
    /// </summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    private async Task<IDisposable?> TreeHeldAsync(CancellationToken cancellationToken)
    {
        MachineWideHold tree;

        try
        {
            tree = await _host.TreeLock(_run.Workspace.MainCheckout, cancellationToken).ConfigureAwait(false)
                ?? throw new OperationCanceledException(cancellationToken);
        }
        catch (HarnessException ex)
        {
            throw new HarnessException(HarnessExit.Refused, MainTreeWriteLock.Refusal(ex).Reason, ex);
        }

        if (MainTreeWriteLock.WaitedNotice(tree.Waited) is { } waited)
        {
            await _events.EmitAsync(new Notice(waited)).ConfigureAwait(false);
        }

        return tree;
    }

    /// <summary>
    /// A leg tool's answer: <paramref name="said"/> kept, masked, in the call's own records (<see cref="AgentLegCalls.CallFileName"/>),
    /// and given - done where every leg passed, failed otherwise.
    /// </summary>
    private Answer LegAnswer(JsonObject said, string records)
    {
        var text = said.ToJsonString(AgentEnvelope.Written);

        _host.FileSystem.CreateDirectory(records);
        _host.FileSystem.WriteAllTextAtomic(Path.Combine(records, AgentLegCalls.CallFileName), _run.Mask.Redact(text) + "\n");

        return said["passed"] is JsonValue passed && passed.TryGetValue<bool>(out var yes) && yes ? Answer.Done(text) : Answer.Failed(text);
    }

    /// <summary>
    /// The refusal of a leg tool's call that holds a secret of this run's in any of its texts, at any depth: what it gives
    /// reaches the command lines its legs run and the run's records, which carry none. Null where it holds none.
    /// </summary>
    private Answer? SecretIn(JsonObject input)
    {
        foreach (var (_, each) in JsonWalk.Descendants(input))
        {
            if (each is JsonValue value && value.GetValueKind() == JsonValueKind.String && _run.Mask.Holds(value.GetValue<string>()))
            {
                return Answer.Refused(_run.Mask.Redact(input.ToJsonString(AgentEnvelope.Written)), new AgentPolicyAnswer.Denied(
                    MaskRule,
                    AgentPolicySource.Builtin,
                    "the call holds a secret of this run's, which the command lines its legs run and the run's records never carry"));
            }
        }

        return null;
    }

    /// <summary>Whether the agent may read the file at <paramref name="path"/>: what a leg tool's answer names a red leg's log by, and leaves its last lines beside its digest where it may not.</summary>
    private bool Readable(string path) => ReadPlace(path).Denied is null;

    /// <summary>A member's texts, none where the input leaves it out.</summary>
    private static IReadOnlyList<string> Texts(JsonObject input, string name)
        => input[name] is JsonArray given ? [.. given.Select(each => each!.GetValue<string>())] : [];
}
