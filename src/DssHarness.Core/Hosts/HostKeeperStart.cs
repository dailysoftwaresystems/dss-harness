using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>
/// A keeper process (<c>host-keeper</c>) from its first step until it takes its run up: whatever ends it before then - its
/// session not begun, its services not built, the session refusing it, a failure no catch took - is recorded as its defect,
/// whole, in its run's journal (<see cref="HostRunRecorder.Crash(Exception, string)"/>), where the machine that asked
/// reads it, so the run is said ended by that defect, its cause told, and never read as a host lost and started again into
/// the same failure - where its journal can still take it; else nothing is recorded, and the run is found gone and started
/// again. From the moment it takes its run up (<see cref="TakeUp"/>) its service records what ends it
/// (<see cref="HostAgentService.KeepAsync"/>). What this host's stop of the keeper ends is no defect, and nothing is
/// recorded for a run this host does not keep. All it says is said on its own standard error too, which the agent that
/// started it reads for as long as that agent relays it: so a keeper that ends with no report - its journal unable to
/// take it up, above all - is told by that agent with what it said last (<see cref="HostHeldRuns"/>).
/// </summary>
public sealed class HostKeeperStart : IDisposable
{
    private readonly HostRunRecorder _recorder;
    private readonly TextWriter _own;
    private readonly CancellationToken _stop;
    private readonly IDisposable _watch;

    /// <summary>Holds what is kept of what the process writes, and whether its run is taken up, against each other.</summary>
    private readonly Lock _gate = new();

    // Under _gate: what the process wrote before it took its run up; whether it has.
    private readonly StringBuilder _said = new();
    private bool _takenUp;

    /// <summary>Begins watching a keeper process's start.</summary>
    /// <param name="journal">The journal of this host's held runs.</param>
    /// <param name="nonce">The run the keeper is asked to serve.</param>
    /// <param name="unhandled">The process's failures no catch took.</param>
    /// <param name="own">The process's own standard error, where all it says is said too.</param>
    /// <param name="stop">This host's stop of the keeper.</param>
    public HostKeeperStart(HostRunJournal journal, string nonce, IUnhandledFailures unhandled, TextWriter own, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(nonce);
        ArgumentNullException.ThrowIfNull(unhandled);
        ArgumentNullException.ThrowIfNull(own);

        _recorder = new HostRunRecorder(journal, nonce);
        _own = own;
        _stop = stop;
        Said = new KeptWriter(this);
        _watch = unhandled.Watch(Record);
    }

    /// <summary>
    /// Where the process writes while its console is not the run's - its session's lines: said on its own standard error,
    /// and, until it takes its run up, kept too, so a failure the session reports is recorded in its words.
    /// </summary>
    public TextWriter Said { get; }

    /// <summary>This process's start as the keeper of <paramref name="nonce"/>'s run, over this user's journals.</summary>
    /// <param name="nonce">The run the keeper is asked to serve.</param>
    /// <param name="own">The process's own standard error.</param>
    /// <param name="stop">This host's stop of the keeper.</param>
    public static HostKeeperStart Of(string nonce, TextWriter own, CancellationToken stop)
        => new(
            new HostRunJournal(new PhysicalFileSystem(FilePermissionsFactory.Create()), HostRunJournal.DefaultRoot),
            nonce,
            UnhandledFailures.Process,
            own,
            stop);

    /// <summary>
    /// Runs the keeper process's whole work, <paramref name="serve"/>: what it raises, and the exit code it ends with, recorded
    /// as the keeper's defect where they end it before it takes its run up - a failure whole, an exit code with what the
    /// process said of it, or, where it said nothing, the code alone. A place the walk cannot see past, or a defect, met as
    /// either is recorded, is raised beside it, never in its place (<see cref="HostRunRecorder.Crash(Exception, string)"/>): a failure
    /// as it was raised, an exit code as this tool's end in that code and those words (<see cref="HarnessException"/>) - a
    /// defect's (70) the defect it is (<see cref="KnownCauses.Meaning"/>), so a place beside it never hides it. Whatever is raised so ends the process as the
    /// one reader of an end reads it (<see cref="Ended"/>): said as the keeper's failure line on its own standard error, the
    /// last line the agent that started it reads there, and in that reader's code, which keeps the code where a place beside
    /// it leaves it standing (<see cref="KnownCauses.MeaningAmong"/>) - never left to the command line's own handler, which
    /// ends a process 1 with a stack frame as its last line.
    /// </summary>
    /// <param name="serve">The work: begins the keeper's session and serves the run, taking it up (<see cref="TakeUp"/>) first.</param>
    /// <returns>The exit code <paramref name="serve"/> ended with, or that of what it, or recording its end, raised.</returns>
    public async Task<int> RunAsync(Func<Task<int>> serve)
    {
        ArgumentNullException.ThrowIfNull(serve);

        try
        {
            return await ServedAsync(serve).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return Ended(ex);
        }
    }

    /// <summary>
    /// Runs <paramref name="serve"/>, recording what ends the keeper before it took its run up as <see cref="RunAsync"/> says,
    /// and raising what it raised, or what recording its end met beside that end.
    /// </summary>
    /// <param name="serve">The work, as <see cref="RunAsync"/> is given it.</param>
    private async Task<int> ServedAsync(Func<Task<int>> serve)
    {
        int code;

        try
        {
            code = await serve().ConfigureAwait(false);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex))
        {
            Record(ex, ex.ToString());
            throw;
        }

        // An exit code ends the keeper before it took its run up only where it did not take it up: once it did, the code is
        // the run's own - a build or tests that failed - which the run reports; or that of what ended its serving - a defect's
        // (70), its journal failing the host's (15), any other failure its own, this host's stop among them; or that of what
        // its way out met: a defect's (70) after any run, any other failure's after a run that succeeded
        // (HostAgentService.KeepAsync) - never a defect of its start.
        if (code != HarnessExit.Success && BeforeTheRun() is { } said)
        {
            var what = said.Length > 0 ? said : string.Create(CultureInfo.InvariantCulture, $"it ended (exit {code}) before it took the run up, and said nothing");

            // This tool's end in that code and those words: a defect's (70) the defect it is, as the one reader of an end reads
            // that code wherever it is raised, so beside a place it stays the defect, never the place's refusal (13).
            Record(new HarnessException(code, what), what);
        }

        return code;
    }

    /// <summary>
    /// Ends the keeper process on <paramref name="ended"/>, what its work raised (<see cref="RunAsync"/>), as the one reader of
    /// an end reads it (<see cref="KnownCauses.MeaningAmong"/>): its words said as the keeper's failure line on its own
    /// standard error (<see cref="FailureLine"/>), and its code answered. A standard error that refuses the line leaves the
    /// code to say it.
    /// </summary>
    /// <param name="ended">What ended the keeper's work.</param>
    /// <returns>The code the process ends in.</returns>
    private int Ended(Exception ended)
    {
        var meaning = KnownCauses.MeaningAmong(ended);

        try
        {
            _own.WriteLine(FailureLine.For(HostAgentProtocol.KeeperCommandName, meaning.Message));
            _own.Flush();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Nobody reads the keeper's own standard error any more: the code it ends in still says how it ended.
        }

        return meaning.ExitCode;
    }

    /// <summary>The keeper takes its run up: from now on its service records what ends it, and nothing more of what it writes is kept.</summary>
    public void TakeUp()
    {
        lock (_gate)
        {
            _takenUp = true;
            _said.Clear();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _watch.Dispose();

    /// <summary>What the keeper said before it took its run up, trimmed; <see langword="null"/> once it took it up.</summary>
    private string? BeforeTheRun()
    {
        lock (_gate)
        {
            return _takenUp ? null : _said.ToString().Trim();
        }
    }

    /// <summary>
    /// Records <paramref name="what"/>, a failure no catch took, as the keeper's defect, where it ended the keeper before it
    /// took its run up and this host did not stop it.
    /// </summary>
    private void Record(string what)
    {
        if (Records())
        {
            _recorder.Crash(what);
        }
    }

    /// <summary>
    /// Records <paramref name="what"/> as the keeper's defect, for <paramref name="ended"/> - the failure that ended the keeper,
    /// or its exit code in what it said of it - where it ended the keeper before it took its run up and this host did not
    /// stop it: a place or a defect met as it is recorded raised beside <paramref name="ended"/>, never in its place, which
    /// would end the keeper 13 with what ended it neither recorded nor raised, or lose it behind the defect (<see cref="HostRunRecorder.Crash(Exception, string)"/>).
    /// </summary>
    private void Record(Exception ended, string what)
    {
        if (Records())
        {
            _recorder.Crash(ended, what);
        }
    }

    /// <summary>Whether what ends the keeper now is recorded by it: before it took its run up, and where this host did not stop it.</summary>
    private bool Records()
    {
        lock (_gate)
        {
            return !_takenUp && !_stop.IsCancellationRequested;
        }
    }

    /// <summary>Says <paramref name="text"/> on the process's own standard error, and keeps it where the run is not taken up yet.</summary>
    private void Keep(ReadOnlySpan<char> text)
    {
        _own.Write(text);

        lock (_gate)
        {
            if (!_takenUp)
            {
                _said.Append(text);
            }
        }
    }

    /// <summary>Writes to the process's own standard error, and to what is kept of what it says until its run is taken up.</summary>
    private sealed class KeptWriter(HostKeeperStart start) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value) => start.Keep([value]);

        public override void Write(string? value) => start.Keep(value);

        public override void Write(char[] buffer, int index, int count) => start.Keep(buffer.AsSpan(index, count));
    }
}
