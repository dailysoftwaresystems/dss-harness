using System.Runtime.ExceptionServices;
using System.Text;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Hosts;

/// <summary>
/// One connection to a host's agent that carries request after request (<see cref="HostAgentRequest.Further"/>): a login and a
/// start of the host's DssHarness for all of them, however many pieces and files they carry. The first request opens it, each
/// further one is a line on the input it holds open, and it ends as that input does (<see cref="DisposeAsync"/>).
/// </summary>
/// <remarks>
/// One request is asked at a time, the next once the last is answered: what holds each side to the one piece it carries, and
/// lets a slow disk there slow the machine that sends. A request is answered once its completion line came on both streams,
/// which are two pipes and reach this machine each in its own time - so everything the host said to it has been read - or once
/// the connection ended. A stop ends the connection, as nothing else ends what the host serves on it.
/// </remarks>
internal sealed class HostAgentConnection : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly ChildLines _further = new();
    private readonly HostAgentAsk _opening;

    /// <summary>The first request's stop, tied to the connection's own before it opens: one that comes as it opens is seen there at once.</summary>
    private readonly CancellationTokenRegistration _stopsOpening;
    private readonly Lock _gate = new();
    private HostAgentAsk? _asked;

    /// <summary>Opens a connection with <paramref name="opening"/>, its first request.</summary>
    /// <param name="opening">The first request, which carries the beat and what keeps the host awake for every one after it.</param>
    /// <param name="program">The host's DssHarness.</param>
    /// <param name="run">Runs the host's agent, given whether the host said it serves the first request, until it ends or is stopped.</param>
    /// <param name="cancellationToken">Stops the first request, and with it the connection, from before it opens until that request is answered.</param>
    public HostAgentConnection(HostAgentAsk opening, string program, Func<HostCommand, Func<bool>, CancellationToken, Task<ProcessResult>> run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(opening);
        ArgumentNullException.ThrowIfNull(run);

        _opening = _asked = opening;
        _stopsOpening = cancellationToken.Register(_stop.Cancel);

        Ended = run(
            new HostCommand
            {
                Program = program,
                Arguments = [HostAgentProtocol.CommandName],
                StandardInput = HostAgentProtocol.Input(opening.Request),
                HoldStandardInputOpen = true,
                StandardInputBeat = HostAgentProtocol.BeatOf(opening.Request),
                StandardInputLines = _further,

                // An answer arrives on standard output as one line, read whole, and a file's content after it a line at a
                // time, each taken as it comes and kept nowhere else; standard error is shown line by line as it comes. Only the
                // end of either is kept, for the message that says how the connection ended.
                OutputKept = StreamKept.TailOfWholeLines,
                ErrorKept = StreamKept.Tail,

                // The agent ends every line it writes, so a last one with no end is one a lost connection cut short: read as an
                // answer, half of one would say the two ends are different builds, which no trying again changes, of a host that
                // was lost.
                DropsUnendedLastLine = true,
                OnOutputLine = line => Asked()?.Output(line),
                OnErrorLine = line =>
                {
                    var asked = Asked();

                    // Read by the first request's reader too, whichever is served: what the agent says of its own start and of its
                    // end as a defect is the connection's.
                    if (asked != _opening)
                    {
                        _opening.Lines.Error(line);
                    }

                    asked?.Error(line);
                },
            },
            () => _opening.Lines.Started,
            _stop.Token);
    }

    /// <summary>The nonce the host records the connection's agent under, until that agent has ended.</summary>
    public string Nonce => _opening.Nonce;

    /// <summary>The connection's end: what running the host's agent came to, or what ended it here.</summary>
    public Task<ProcessResult> Ended { get; }

    /// <summary>
    /// Whether a request may be asked on it still: not once it has ended, nor once a stop has it ending - the one answer to that, for the
    /// request that was under way and for whoever asks the next.
    /// </summary>
    public bool TakesRequests => !_stop.IsCancellationRequested && !Ended.IsCompleted;

    /// <summary>What the agent said of its own start (<see cref="HostAgentStart"/>): the connection's, whichever request is served.</summary>
    public HostAgentStart Start => _opening.Lines.Start;

    /// <summary>
    /// Asks <paramref name="ask"/> - the request that opened the connection, or a further one - and waits until it is answered or
    /// the connection has ended.
    /// </summary>
    /// <param name="ask">The request.</param>
    /// <param name="cancellationToken">Stops it, and with it the connection: the first request's is the one the connection was opened with.</param>
    /// <returns>
    /// The connection's end, where it ended - its standard error what came since the request was asked - or
    /// <see langword="null"/> where the request was answered and the connection goes on.
    /// </returns>
    /// <exception cref="Exception">What ended the connection here: a stop, though the request was answered as it came, a pipe read no more.</exception>
    public async Task<ProcessResult?> AskAsync(HostAgentAsk ask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ask);

        await using ((ask == _opening ? _stopsOpening : cancellationToken.Register(_stop.Cancel)).ConfigureAwait(false))
        {
            if (ask != _opening)
            {
                lock (_gate)
                {
                    _asked = ask;
                }

                _further.Write(HostAgentProtocol.Input(ask.Request));
            }

            await Task.WhenAny(ask.Answered, Ended).ConfigureAwait(false);
        }

        lock (_gate)
        {
            _asked = null;
        }

        // No stop of this request's reaches the connection from here on. One that came as the answer did has the connection ending:
        // its end is waited for and raised, or the next request, which nobody stopped, would be asked on it and end with it.
        if (TakesRequests)
        {
            return null;
        }

        var ended = await Ended.ConfigureAwait(false);

        // Answered, and stopped as it was, on a connection that ended by itself before the stop did: the stop's all the same. One that was
        // not answered ends as the connection did, which says whether the host may have served it.
        if (ask.Finished is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        // What came before a further request is another's: said as this one's, its end would quote what that one met.
        return ask == _opening ? ended : ended with { StandardError = ask.Said };
    }

    /// <summary>
    /// Ends the connection: its input ends, which its agent, serving nothing, ends at, and the end is waited for, so nothing of
    /// it runs there once this returns. What the end met is nobody's: every request asked was answered or ended before it.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        _further.End();
        await Ended.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).ConfigureAwait(false);
        await _stopsOpening.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
    }

    private HostAgentAsk? Asked()
    {
        lock (_gate)
        {
            return _asked;
        }
    }
}

/// <summary>One request asked over a <see cref="HostAgentConnection"/>, and what came of it.</summary>
/// <param name="request">The request, with its nonce.</param>
/// <param name="output">Given each line of its answer, in order.</param>
/// <param name="error">Given each line the agent wrote on standard error for the machine that asked to relay.</param>
internal sealed class HostAgentAsk(HostAgentRequest request, Action<string> output, Action<string> error)
{
    private readonly TaskCompletionSource _answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly StringBuilder _said = new();
    private readonly Lock _gate = new();
    private ExceptionDispatchInfo? _failed;
    private bool _outputEnded;

    /// <summary>The request.</summary>
    public HostAgentRequest Request { get; } = request;

    /// <summary>Its nonce.</summary>
    public string Nonce { get; } = request.Nonce ?? throw new ArgumentException("a request asked over a connection carries a nonce", nameof(request));

    /// <summary>Reads which lines are the agent's, and the request's end.</summary>
    public HostAgentLines Lines { get; } = new(request.Nonce!, ownWordsAlone: true);

    /// <summary>Done once the request's completion line came on both streams.</summary>
    public Task Answered => _answered.Task;

    /// <summary>
    /// The code the request ended in, once its completion line came on both streams: heard on one alone, what the host wrote on the
    /// other may have been lost with the connection - the answer itself - so the request ended with nothing told.
    /// </summary>
    public int? Finished
    {
        get
        {
            lock (_gate)
            {
                return _outputEnded ? Lines.Finished : null;
            }
        }
    }

    /// <summary>The end of what came on standard error since the request was asked.</summary>
    public string Said
    {
        get
        {
            lock (_gate)
            {
                return _said.ToString();
            }
        }
    }

    /// <summary>
    /// Raises what a reader of the answer raised, where one did: once the request has ended, never in the midst of its lines, whose
    /// rest is then read to nobody.
    /// </summary>
    public void RaiseFailure() => _failed?.Throw();

    /// <summary>Takes a line of standard output.</summary>
    public void Output(string line)
    {
        if (HostAgentProtocol.TryReadCompletionLine(line, Nonce, out _))
        {
            Ended(output: true);
            return;
        }

        if (Lines.Output(line))
        {
            Give(output, line);
        }
    }

    /// <summary>Takes a line of standard error.</summary>
    public void Error(string line)
    {
        lock (_gate)
        {
            _said.Append(line).Append('\n');

            // The end is what says how a request ended, as the end of the whole stream does.
            if (_said.Length > 2 * ProcessRunner.TailLength)
            {
                _said.Remove(0, _said.Length - ProcessRunner.TailLength);
            }
        }

        var relayed = Lines.Error(line);

        if (relayed)
        {
            Give(error, line);
        }

        if (Lines.Finished is not null)
        {
            Ended(output: false);
        }
    }

    private void Ended(bool output)
    {
        lock (_gate)
        {
            _outputEnded |= output;

        }

        if (Finished is null)
        {
            return;
        }

        _answered.TrySetResult();
    }

    private void Give(Action<string> reader, string line)
    {
        if (_failed is not null)
        {
            return;
        }

        try
        {
            reader(line);
        }
        catch (Exception ex)
        {
            Interlocked.CompareExchange(ref _failed, ExceptionDispatchInfo.Capture(ex), null);
        }
    }
}
