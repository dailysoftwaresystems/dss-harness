using System.Text.Json;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration;

/// <summary>One line of an orchestrator's log: a command the tool ran on the orchestrator, or on one of its agents.</summary>
/// <param name="At">When it finished.</param>
/// <param name="Command">The command.</param>
/// <param name="Outcome">How it ended: its exit code's name, as <c>help exit-codes</c> gives it - Success, Refused, Incomplete and the rest.</param>
/// <param name="ExitCode">Its exit code.</param>
/// <param name="Message">What it said.</param>
/// <param name="Details">The lines it said beneath that, where it said any.</param>
public sealed record OrchestrationEvent(
    DateTimeOffset At,
    string Command,
    string Outcome,
    int ExitCode,
    string Message,
    IReadOnlyList<string>? Details = null);

/// <summary>
/// Appends to an orchestrator's logs: <c>logs/&lt;name&gt;.jsonl</c>, one JSON object to a line, for the orchestrator
/// and for each of its agents, so a session taking over - on another account, or after the last one ended - reads what
/// was done without asking the one that did it.
/// </summary>
/// <param name="fileSystem">Reads and writes the logs.</param>
/// <param name="clock">When each line is written.</param>
/// <param name="output">Tells a front end each log written (<see cref="RecordWritten"/>), where its path is.</param>
/// <param name="store">The door every line goes through: no log is written of an orchestrator that no longer stands (<see cref="OrchestrationStore.IntoStanding{T}"/>).</param>
public sealed class OrchestrationLog(IFileSystem fileSystem, TimeProvider clock, IHarnessOutput output, OrchestrationStore store)
{
    /// <summary>What a log is, as <see cref="RecordWritten"/> names the kind of record it is.</summary>
    public const string RecordKind = "an orchestrator's log";

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly TimeProvider _clock = clock;
    private readonly IHarnessOutput _output = output;
    private readonly OrchestrationStore _store = store;

    /// <summary>Appends what <paramref name="command"/> did to <paramref name="subject"/>, and returns the log's path.</summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="subject">The orchestrator's name, or an agent's.</param>
    /// <param name="command">The command.</param>
    /// <param name="outcome">What it did.</param>
    /// <param name="cancellationToken">Ends the wait for the orchestrator's section and, as the store hands its stop on, the wait for another process's append, before anything is written - one that cannot stop gives way to the stop of the section around it, else to the work's (<see cref="OrchestrationStore.IntoStandingWithStop{T}"/>) - and the log's opening where another program holds it, the log as it was; given none, the opening waits for the holder whatever stop came, as a record of what was done does (<see cref="GivenNone.Stands"/>).</param>
    /// <remarks>
    /// The line is appended alone, whole and on the disk before the call returns (<see cref="AppendLog.Append"/>) - nothing
    /// before it read or written again, so each line writes what it adds and no more, however long the log - under the one
    /// lock every append to it takes, so two appends never interleave. What a killed append left after the last whole line
    /// is cut by the next one's opening (<see cref="AppendLog.OpenOnceFree(IFileSystem, string, Action{Waiting.WaitTold}, TimeProvider, CancellationToken, GivenNone)"/>),
    /// and the log an earlier release wrote whole at each line is the same lines, appended to as it stands. An append
    /// another process holds the lock for is waited for while it holds it, told as the command's own line every five
    /// minutes (<see cref="MachineWideFile.Update{T}(IFileSystem, string, TimeSpan, Action{Waiting.WaitTold}, TimeProvider, Func{T}, CancellationToken)"/>),
    /// and so is a program that holds the log itself, told the same way. The orchestrator's own section is entered first,
    /// and the log's lock inside it: an orchestrator deleted meanwhile is given no line, and no log brings its directory
    /// back (<see cref="OrchestrationStore.IntoStanding{T}"/>).
    /// </remarks>
    /// <exception cref="HarnessException">The orchestrator no longer stands (<see cref="HarnessExit.Refused"/>), or whether it does could not be told: nothing was written.</exception>
    public string Append(OrchestratorLayout orchestrator, string subject, string command, CommandOutcome outcome, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(outcome);

        var path = orchestrator.LogFile(subject);
        var line = JsonSerializer.Serialize(
            new OrchestrationEvent(_clock.GetUtcNow(), command, HarnessExit.Describe(outcome.ExitCode)?.Name ?? outcome.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture), outcome.ExitCode, outcome.Message, outcome.Details is { Count: > 0 } details ? details : null),
            JsonStateFile.LineOptions);
        Action<Waiting.WaitTold> tell = told => _output.Info(command, told.Line());

        _ = _store.IntoStandingWithStop(orchestrator, stop => MachineWideFile.Update(_fileSystem, path, MachineWideFile.Window, tell, _clock, () =>
        {
            // The line alone, after the lines before it, which are neither read nor written again: the log grows with its
            // orchestrator, and each line costs what it adds.
            _fileSystem.CreateDirectory(orchestrator.LogsDirectory);

            using var log = AppendLog.OpenOnceFree(_fileSystem, path, tell, _clock, cancellationToken, GivenNone.Stands);
            log.Append(line);
            return true;
        }, stop), cancellationToken);

        _output.Publish(new RecordWritten(RecordKind, path));
        return path;
    }

    /// <summary>
    /// Appends what <paramref name="command"/> did to <paramref name="subject"/>'s log, and returns <paramref name="outcome"/>
    /// naming the log - or saying that it could not be written: what a command did is never replaced by a log that could
    /// not take a line, the orchestrator deleted as the command ended among the reasons, and the stop of the work among
    /// them - the line's append waits for a program holding the log whatever stop came, and a stop that ends its wait for
    /// the orchestrator's section or for the log's lock is said as a line the log could not take (<see cref="Recorded"/>). Such a failure is one no place made
    /// (<see cref="KnownCauses.Unplaced"/>): a place the walk could not see past, or a refusal that carries one, is raised,
    /// for the caller to say as a place is - whatever it was met beside, a stop among it, which then ends the command as what
    /// was raised means together (<see cref="KnownCauses.MeaningAmong"/>): the stop's code, the place said after its words.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="subject">The orchestrator's name, or an agent's.</param>
    /// <param name="command">The command.</param>
    /// <param name="outcome">What it did.</param>
    /// <exception cref="UntoldPathException">The log's path leads past a place the walk could not see past.</exception>
    /// <exception cref="HarnessException">A refusal carrying such a place (<see cref="HarnessException.Untold"/>) met as the line was written.</exception>
    public CommandOutcome Record(OrchestratorLayout orchestrator, string subject, string command, CommandOutcome outcome)
        => Recorded(orchestrator, subject, command, outcome).Outcome;

    /// <summary>
    /// <see cref="Record"/>, with whether the log took the line: an answer that names its records names the log only where
    /// it did. The stop its waits run under - the one given, else the stop of the store's section around the call, else the
    /// work's, as the store says it (<see cref="OrchestrationStore.StopOf"/>) - ends them,
    /// each tried once where it has come already - a command's hard stop, under which its last line is written, or a command
    /// interrupted as it ends while another process holds the orchestrator's section or the log's lock; the wait for another
    /// program holding the log itself ends at a stop given alone, and stands whatever stop came where none is - and a stop met
    /// there is a line the log could not take, said as one in the stop's words with what was met beside it after them, the
    /// answer standing - but a stop raised together with a place the walk could not see past, or with a defect, which passes.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="subject">The orchestrator's name, or an agent's.</param>
    /// <param name="command">The command.</param>
    /// <param name="outcome">What it did.</param>
    /// <param name="cancellationToken">
    /// The stop the line is written under (<see cref="Append"/>). Given none, the line's append waits for a program holding
    /// the log whatever stop came, and
    /// the waits for the orchestrator's section and the log's lock end at the stop of the store's section around the call,
    /// else at the work's, said as a line the log could not take.
    /// </param>
    /// <exception cref="UntoldPathException">The log's path leads past a place the walk could not see past.</exception>
    /// <exception cref="HarnessException">A refusal carrying such a place (<see cref="HarnessException.Untold"/>) met as the line was written.</exception>
    public (CommandOutcome Outcome, bool Taken) Recorded(OrchestratorLayout orchestrator, string subject, string command, CommandOutcome outcome, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(outcome);

        // The stop its waits run under, as the store says it, asked before they run: a section around this call holds its own.
        var waits = _store.StopOf(cancellationToken);

        try
        {
            return (outcome with { Details = [.. outcome.Details ?? [], $"log {Append(orchestrator, subject, command, outcome, cancellationToken)}"] }, true);
        }
        catch (Exception stopped) when (waits.IsCancellationRequested && KnownCauses.StoppedWithNothingToSay(stopped))
        {
            // The stop its waits ran under - the one given, else the section's around it, else the work's - met a wait, read
            // as what it began as (KnownCauses.Stopped): the line is one the log could not take, said in the stop's words with
            // what the stop left and what was met beside it after them - a failure of a file's among it (KnownCauses.StopWords),
            // never dropped with the stop - and what the command did stands. A stop raised together with a defect is no such
            // stop (KnownCauses.StoppedWithNothingToSay): raised as the defect it is, never a line the log could not take; nor is
            // one raised together with a place the walk could not see past, bare or carried by a refusal:
            // it passes, for the caller to say as a place is - a command that records through Record ends as the two mean
            // together, the stop's code (KnownCauses.MeaningAmong), and a run's command says the place after the answer it had
            // ended with (FlowService, KnownCauses.AfterTheEnd).
            var why = KnownCauses.FirstEnd(stopped) is StoppedLeavingException leaving ? leaving.Said : "the stop came as it waited to write it";
            return (outcome with { Details = [.. outcome.Details ?? [], $"its log '{orchestrator.LogFile(subject)}' could not take this line: {KnownCauses.StopWords(why, stopped)}"] }, false);
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            // A failure no place made; a place the walk could not see past - or a refusal that carries one - passes, for the
            // caller to say as a place is, never a line the log merely could not take.
            return (outcome with { Details = [.. outcome.Details ?? [], $"its log '{orchestrator.LogFile(subject)}' could not take this line: {ex.Message.TrimEnd('.')}"] }, false);
        }
    }

    /// <summary>
    /// Every whole line of the log at <paramref name="path"/>, in order, read a line at a time by the one rule of whole lines
    /// (<see cref="JsonStateFile.EachOfLog"/>): what a killed append left after the last of them is set aside, never read as
    /// a line, and a whole line that does not read is refused, naming its number.
    /// </summary>
    /// <param name="path">A log.</param>
    /// <exception cref="HarnessException">A whole line does not read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public IReadOnlyList<OrchestrationEvent> Read(string path)
    {
        var events = new List<OrchestrationEvent>();

        foreach (var read in JsonStateFile.EachOfLog<OrchestrationEvent>(_fileSystem, path, (number, why) => new HarnessException(HarnessExit.Refused, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"'{path}' line {number} does not read as a log's line: {ReportText.Sentence(why)}"))))
        {
            if (read.Torn is null)
            {
                events.Add(read.Record!);
            }
        }

        return events;
    }

}
