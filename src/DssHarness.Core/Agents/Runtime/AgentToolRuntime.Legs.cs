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
/// The leg tools beside <c>measure</c>: <c>list_tests</c>, <c>build_leg</c> and <c>run_runner</c>, each answered by what the
/// run was given (<see cref="AgentLegs"/>) and recorded as each of their calls is.
/// </summary>
public sealed partial class AgentToolRuntime
{
    /// <summary><c>request_test_tree</c>: the tree an advisor's tests run in, made by what the run was given (<see cref="AgentLegs.TestTree"/>), or why there is none.</summary>
    /// <param name="cancellationToken">The hard stop, which ends its wait for room.</param>
    private async Task<Answer> RequestTestTreeAsync(CancellationToken cancellationToken)
    {
        var tree = await _run.Legs!.TestTree!(cancellationToken).ConfigureAwait(false);
        var said = _run.Mask.Redact(tree.Said().ToText(AgentEnvelope.Written));

        return tree.Ready ? Answer.Done(said) : Answer.Failed(said);
    }

    /// <summary>
    /// <c>list_tests</c>: the leg the call names listed on its own build by what the run was given
    /// (<see cref="AgentLegs.ListTests"/>), none of its tests run; answered with each unit listed and the names its tests are
    /// listed by, or why none was (<see cref="AgentLegCalls.ListedSaid"/>) - done where it was listed, failed otherwise -
    /// written a member and a name to a line, so a page of a long listing holds each name whole, and kept, masked, in the
    /// call's own records.
    /// </summary>
    /// <param name="callId">The call's id, as the run's stored stream records it.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> ListTestsAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        if (SecretIn(input) is { } secret)
        {
            return secret;
        }

        var records = AgentLegCalls.RecordsOf(_run.StepDirectory, AgentLegCalls.ListTestsToolName, callId);
        var call = new AgentListTestsCall(callId, Text(input, "leg")!, records) { LogNamed = LogNamed, DigestRead = DigestRead, HoldTree = LegTreeHold };
        var listing = await _run.Legs!.ListTests!(call, cancellationToken).ConfigureAwait(false);

        return await LegAnswerAsync(AgentLegCalls.ListedSaid(call, listing), records, done: listing.Done, AgentEnvelope.WrittenByLine).ConfigureAwait(false);
    }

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
        var call = new AgentBuildCall(callId, Texts(input, "legs"), Flag(input, "keep_going"), records) { LogNamed = LogNamed, DigestRead = DigestRead, HoldTree = LegTreeHold };
        var asked = new JsonObject { ["legs"] = new JsonArray([.. call.Legs.Select(leg => (JsonNode)leg)]), ["keepGoing"] = call.KeepGoing };

        return await LegAnswerAsync(AgentLegCalls.Said(asked, await _run.Legs!.Build!(call, cancellationToken).ConfigureAwait(false), records), records).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>run_runner</c>: the runner the call names run by what the run was given (<see cref="AgentLegs.RunRunner"/>), as
    /// a run step runs it, on the legs it names - the runner's own where it names none - with the values it gives its
    /// action's inputs, each the text its kind reads (<see cref="AgentRunnerInputs.Texts"/>), which the runner service holds
    /// to the runner's own declaration; answered with what they came to (<see cref="AgentLegCalls.Said"/>) - done where every leg passed,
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

        var given = input["inputs"] as JsonObject;
        var (inputs, refused) = AgentRunnerInputs.Texts(given, AgentRunnerInputs.WholeBounds(_run.Legs!.Runners, _run.Legs.RunnerInputs));

        if (refused is not null)
        {
            return Answer.NotRun(refused);
        }

        var records = AgentLegCalls.RecordsOf(_run.StepDirectory, AgentLegCalls.RunRunnerToolName, callId);
        // The call's values with the agent's own place tables, which judge each path one names: never one without the other.
        var call = new AgentRunnerCall(callId, Text(input, "runner")!, Texts(input, "legs"), Runners.InputsGiven.Agent(inputs, Reached), records)
        {
            LogNamed = LogNamed,
            DigestRead = DigestRead,
            HoldTree = LegTreeHold,
            TreeWritten = RunnerWroteAsync,
        };
        var asked = new JsonObject
        {
            ["runner"] = call.Runner,
            ["legs"] = new JsonArray([.. call.Legs.Select(leg => (JsonNode)leg)]),
            ["inputs"] = given?.Copy() ?? new JsonObject(),
        };
        var ran = await _run.Legs!.RunRunner!(call, cancellationToken).ConfigureAwait(false);

        return await LegAnswerAsync(AgentLegCalls.Said(asked, ran, records), records).ConfigureAwait(false);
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
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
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
    /// A <c>build_leg</c> or <c>run_runner</c> call's answer (<see cref="LegAnswerAsync(JsonObject, string, bool, JsonSerializerOptions)"/>):
    /// done where every leg passed, failed otherwise.
    /// </summary>
    private Task<Answer> LegAnswerAsync(JsonObject said, string records)
        => LegAnswerAsync(said, records, AgentLegCalls.Passed(said), AgentEnvelope.Written);

    /// <summary>
    /// A leg tool's answer: <paramref name="said"/>, written by <paramref name="written"/>, kept, masked, in the call's own
    /// records (<see cref="AgentLegCalls.CallFileName"/>), and given - done where <paramref name="done"/>, failed otherwise; where the record
    /// cannot be kept, whether the call did what it was asked is said, and why its answer is lost (<see cref="UnrecordedAsync"/>).
    /// </summary>
    private async Task<Answer> LegAnswerAsync(JsonObject said, string records, bool done, JsonSerializerOptions written)
    {
        var text = said.ToText(written);

        var lost = await UnrecordedAsync(Path.Combine(records, AgentLegCalls.CallFileName), text, CancellationToken.None).ConfigureAwait(false);

        return lost is not null ? Answer.NotSaid(done, lost)
            : done ? Answer.Done(text)
            : Answer.Failed(text);
    }

    /// <summary>
    /// The refusal of a leg tool's call that holds a secret of this run's in any of its values, at any depth - each as the
    /// text a runner's input reaches its legs as (<see cref="AgentRunnerInputs.Text"/>): a text as it is, a whole number as
    /// its plain digits within the bounds the schema held it to (<see cref="AgentRunnerInputs.WholeBounds"/>), a boolean as
    /// <c>true</c> or <c>false</c> - what it gives reaches the command lines its legs run and the run's records, which carry
    /// none. Null where it holds none.
    /// </summary>
    private Answer? SecretIn(JsonObject input)
    {
        var bounds = AgentRunnerInputs.WholeBounds(_run.Legs!.Runners, _run.Legs.RunnerInputs);

        foreach (var (place, each) in JsonWalk.Descendants(input))
        {
            if (each is JsonValue value && _run.Mask.Holds(AgentRunnerInputs.Text(place.Name ?? place.Parent?.Name ?? string.Empty, value, bounds)))
            {
                return Answer.Refused(_run.Mask.Redact(input.ToText(AgentEnvelope.Written)), new AgentPolicyAnswer.Denied(
                    MaskRule,
                    AgentPolicySource.Builtin,
                    "the call holds a secret of this run's, which the command lines its legs run and the run's records never carry"));
            }
        }

        return null;
    }

    /// <summary>
    /// What a leg tool's answer names the red leg's log at <paramref name="path"/> by, as the step is told where a file is
    /// (<see cref="HandedPlaces.Named"/>, as the step may reach it: <see cref="ReachOf"/>): its path where the step reads
    /// files and its roots and policy let it read the log; the id its <c>read_result</c> reads it by where the step reads no
    /// file, or its roots do not hold the log - a copy kept among the step's own records, a worktree's leg log under the
    /// call's <c>builds/</c> - and its policy does not deny it; nothing where the policy's own rules keep it from the log,
    /// the answer leaving its last lines beside its digest then.
    /// </summary>
    private string? LogNamed(string path) => _places.Named(path, ReachOf(path));

    /// <summary>
    /// The id <c>read_result</c> reads the red leg's digest by, kept whole for it (<see cref="KeptResults.HandDigest"/>),
    /// whatever the step reads - so any step reads an item of the root it was handed by the one id: the id of the log at
    /// <paramref name="path"/>, where the answer names it (<see cref="LogNamed"/>, the one decision of whether the step is
    /// handed the log), else the digest's own - a log the policy's own rules keep it from, or none here.
    /// </summary>
    private string? DigestRead(string? path, Results.ResultDigest digest)
        => KeptResults.HandDigest(_host.FileSystem, _run.StepDirectory, path, digest);

    /// <summary>
    /// Why the agent may not reach <paramref name="path"/> - a path a <c>run_runner</c> input's value names - as the input
    /// declares it, read or written, by the one judgment of an agent's value's places (<see cref="AgentValuePlaces"/>) on the
    /// agent's own roots and policy, which its tools' reads and writes are decided by; null where it may.
    /// </summary>
    private string? Reached(string path, Runners.PathAccess access) => AgentValuePlaces.Refusal(_reach, path, access);

    /// <summary>A member's texts, none where the input leaves it out.</summary>
    private static IReadOnlyList<string> Texts(JsonObject input, string name)
        => input[name] is JsonArray given ? [.. given.Select(each => each!.GetValue<string>())] : [];
}
