using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary><c>harness_read</c>: one of this tool's own verbs that read local state alone, run as a child of the tool.</summary>
public sealed partial class AgentToolRuntime
{
    /// <summary>The leg the verb <c>harness_read</c> runs is logged under, as a phase is.</summary>
    public const string ChildLeg = "agent";

    /// <summary>
    /// <c>harness_read</c>: a verb this tool serves (<see cref="HarnessReadVerbs.Served"/>), held to the members it takes,
    /// run as a child of this tool - started as the tool starts itself (<see cref="AgentToolHost.Self"/>) with the verb, its
    /// options - a commit's as the id the harness resolved it to (<see cref="AgentCommit"/>) - <c>--json</c> where it
    /// answers in a document, and its argument - in the agent's working directory, as a
    /// phase runs: contained and ended whole, its session recorded, its log kept beside its answer
    /// (<see cref="AgentCallRecords.PhaseLogFile"/>), its silence bounded by the step's stall bound. Its environment is every
    /// child of an agent's (<see cref="AgentChildEnvironment.Of"/>): the secret-shaped names gone but those given back, and
    /// the agent's mark set, under which <c>validate-workflow</c> reads the workflow cache alone. It reads; nothing it does
    /// is followed as a write. The answer is what the verb writes on its standard output - its document, whole however its
    /// error output is interleaved with it, which the log keeps - or, for a verb that answers in text, what it writes on
    /// both, a line at a time as it writes it and a page at a time where it passes one; a verb that exits other than 0 is a
    /// failed call, its exit said first.
    /// </summary>
    /// <param name="callId">The call's id, which names its answer's file and its log.</param>
    /// <param name="input">The call's input, held to the schema.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> HarnessReadAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        var verb = HarnessReadVerbs.Served.Single(served => served.Name == Text(input, "verb"));

        if (HarnessReadVerbs.Problem(verb, input) is { } problem)
        {
            return Answer.NotRun(problem);
        }

        var commits = new Dictionary<string, string>(StringComparer.Ordinal);

        // Each commit the call names, resolved to its id in the repository the verb runs in before it runs: the id alone
        // reaches its command line.
        foreach (var member in verb.Members.Where(member => member.Kind == HarnessReadKind.Commit && input[member.Name] is JsonObject))
        {
            if (await HistoryRootAsync(cancellationToken).ConfigureAwait(false) is not { } root)
            {
                return Answer.NotRun($"{verb.Name}'s {member.Name} names a commit, and your working directory '{Said(_run.Ground!.WorkingDirectory)}' is in no git work tree");
            }

            var (id, refusal) = await AgentCommit.ResolveAsync(_host.Git, root, input[member.Name]!.AsObject(), cancellationToken).ConfigureAwait(false);

            if (id is null)
            {
                return Answer.NotRun($"{verb.Name}'s {member.Name} {refusal}");
            }

            commits[member.Name] = id;
        }

        var line = HarnessReadVerbs.Line(verb, input, commits);
        var document = verb.InDocument(input);
        var said = string.Join(' ', line);

        // The command line is written to its log, and nothing secret is: one the mask would change is refused before it runs.
        if (_run.Mask.Holds(said))
        {
            return Answer.Refused(_run.Mask.Redact(said), new AgentPolicyAnswer.Denied(
                MaskRule,
                AgentPolicySource.Builtin,
                "the call holds a secret of this run's, which the command line of a verb it runs never carries"));
        }

        var (program, prefix) = _host.Self();
        var log = AgentCallRecords.PhaseLogFile(_run.StepDirectory, callId);
        await using var lines = _records.Lines(callId);

        // A text verb's two streams are read on a thread each, and the answer takes one line at a time.
        var gate = new Lock();
        var request = new PhaseRequest
        {
            Leg = ChildLeg,
            Phase = AgentTools.HarnessRead,
            FileName = program,
            Arguments = [.. prefix, .. line],
            LogFile = log,
            WorkingDirectory = _run.Ground!.WorkingDirectory,
            Environment = AgentChildEnvironment.Of(_host.Environment().Keys, _run.Withheld, _run.Child.KeepEnvironment),
            StallSeconds = _run.Limits.StallSeconds ?? 0,
            Mask = _run.Mask,
            Contained = true,
            SessionRecord = _host.Sessions.For(_run.StepDirectory),

            // Each line whole, as the verb wrote it, into the answer as it comes - the standard output's alone for a verb that
            // answers in its document, which nothing of the error output's then parts; both for one that answers in text.
            WholeLines = true,
            OnLine = written =>
            {
                lock (gate)
                {
                    // A text answer holds others' words, a program's log among them: a control character is said as its escape, as
                    // the document's JSON says it.
                    lines.LineAsync(document ? written : ReportText.Visible(written), cancellationToken).AsTask().GetAwaiter().GetResult();
                }
            },
            OnErrorLine = document ? static _ => { } : null,
        };

        PhaseResult result;

        try
        {
            result = await _host.Phases.RunAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (ProgramStartException ex)
        {
            return Answer.NotRun($"'{verb.Name}' could not be started: {ex.Message.TrimEnd('.')}");
        }
        catch (Exception ex) when (KnownCauses.FirstEnd(ex) is ProcessStoppedException { Uncontained: { } unreached })
        {
            // Stopped by the run's own stop: what the stop could not reach or end may still run, which the run says however
            // it ended, so it is kept before the stop goes on.
            await LeftRunningAsync(said, unreached).ConfigureAwait(false);
            throw;
        }

        if (result.Uncontained is { } left)
        {
            await LeftRunningAsync(said, left).ConfigureAwait(false);
        }

        if (lines.Count == 0)
        {
            await lines.LineAsync(
                document ? $"it printed nothing on its standard output; its log '{log}' holds what it wrote on its error output" : "it printed nothing",
                cancellationToken).ConfigureAwait(false);
        }

        var ended = result.Stopped == PhaseStop.Silence ? $"stopped: it printed nothing for {result.StallSeconds} s"
            : result.Stopped != PhaseStop.None || result.ExitCode != 0 ? $"exit {result.ExitCode.ToString(CultureInfo.InvariantCulture)}"
            : null;

        return await EndedAsync(callId, lines, ended is null, cancellationToken, ended).ConfigureAwait(false);
    }

    /// <summary>
    /// Says what the end of a verb's child could not reach or end, which may still run: kept for the run's result
    /// (<see cref="AgentToolTally.Uncontained"/>) and said in the run's stream as what a launch left
    /// (<see cref="Notice.SaysLeft"/>), here alone for every client the runtime serves.
    /// </summary>
    /// <param name="verb">The verb's command line, as its answer names it.</param>
    /// <param name="unreached">What its child's end could not reach or end, and why.</param>
    private async Task LeftRunningAsync(string verb, string unreached)
    {
        var said = _run.Mask.Redact($"{verb}: {unreached}");
        Tally.LeftRunning(said);
        await _events.EmitAsync(new Notice(said) { SaysLeft = true }).ConfigureAwait(false);
    }
}
