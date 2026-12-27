using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.ToolServers;

/// <summary>
/// One process of a language's own tool that is asked again and again while it runs, as an editor asks one: a language server, a
/// compiler's or an analyzer's own. Started through the process seam as a program and its arguments, contained, so nothing it
/// starts outlives it; questions are written as they are asked, any number unanswered at once, and each answer is handed to who
/// asked it, in whatever order the tool gives them (<see cref="ToolProtocol"/>). A tool that ends, that cannot be started or
/// that writes what is no message of its protocol answers nothing more: every question under way and each asked after it fails
/// with why (<see cref="ToolServerException"/>), which its resolver's failure then says.
/// </summary>
/// <remarks>
/// It is waited for as long as it runs and works: no time of the client's own ends it, the sync's stop does. Ended once its
/// asker lets it go (<see cref="EndAsync"/>): what it holds is in its memory, so nothing is asked of its end, and what it
/// answered stands however it ends.
/// </remarks>
public sealed class ToolServer : IAsyncDisposable
{
    private readonly ToolProtocol _protocol;
    private readonly string _name;
    private readonly Action<string, JsonPart?> _told;
    private readonly Func<string, JsonPart?, ToolReply?>? _asked;
    private readonly CancellationToken _stop;
    private readonly CancellationTokenSource _ending;
    private readonly Lock _gate = new();

    /// <summary>Each question not answered yet, by its number.</summary>
    private readonly Dictionary<long, TaskCompletionSource<JsonPart?>> _waiting = [];

    /// <summary>What is still to be written to it, each message framed.</summary>
    private readonly Channel<byte[]> _writing = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });

    private readonly Task _running;

    /// <summary>The number of the last question.</summary>
    private long _last;

    /// <summary>Why it answers nothing more; null while it may.</summary>
    private ToolServerException? _gone;

    /// <summary>Whether a question failed with <see cref="_gone"/>, so that whoever asked was told why.</summary>
    private bool _heard;

    /// <summary>Fails with <see cref="_gone"/> once that is.</summary>
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Fails with why once it answers nothing more, its being let go among it: what whoever waits for what it tells, and asked
    /// nothing, waits on beside that. It never ends well.
    /// </summary>
    public Task Ended => _ended.Task;

    /// <summary>The end of its error stream, as much as the runner keeps of one: what it says of an end of its own making. Read once it has gone.</summary>
    private readonly Queue<string> _errors = new();

    private int _errorsLength;

    /// <summary>Why it was ended as it took no more of what was written to it; null where it was not.</summary>
    private volatile string? _refusedWrite;

    private ToolServer(IProcessRunner runner, ProcessRequest request, ToolProtocol protocol, Action<string, JsonPart?>? told, Func<string, JsonPart?, ToolReply?>? asked, CancellationToken cancellationToken)
    {
        _protocol = protocol;
        _name = Path.GetFileName(request.FileName);
        _told = told ?? ((_, _) => { });
        _asked = asked;
        _stop = cancellationToken;
        _ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _running = RunAsync(runner, GraphToolchain.Held(request) with
        {
            StandardInput = ChildInput.WrittenBy(Write),
            StandardOutputTo = new Arriving(protocol.Received.Read(Arrived), this),
            OnErrorLine = Errored,
            ErrorKept = StreamKept.Tail,
            Contained = true,
        });
    }

    /// <summary>Starts <paramref name="request"/>, a tool that speaks <paramref name="protocol"/>, and answers at once: one that cannot be started says so to its first question.</summary>
    /// <param name="runner">Starts it.</param>
    /// <param name="request">The program, its arguments, its folder and its environment; its streams and its containment are this client's.</param>
    /// <param name="protocol">The shape of its messages.</param>
    /// <param name="told">Handed what it tells of itself, in order, on the thread that reads it: never to wait there on an answer of its. Null to pass it over.</param>
    /// <param name="asked">Answers a question of its own, by its name and what of, or says why not; null of a question it does not know, which the tool is told nothing here answers, as it is of every one where this is null.</param>
    /// <param name="cancellationToken">Ends it.</param>
    public static ToolServer Start(IProcessRunner runner, ProcessRequest request, ToolProtocol protocol, Action<string, JsonPart?>? told = null, Func<string, JsonPart?, ToolReply?>? asked = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(protocol);
        return new ToolServer(runner, request, protocol, told, asked, cancellationToken);
    }

    /// <summary>What it answers of the question <paramref name="method"/>; null where it answers nothing.</summary>
    /// <param name="method">What it is asked.</param>
    /// <param name="parameters">What of; null for nothing.</param>
    /// <param name="cancellationToken">Stops the wait for its answer.</param>
    /// <exception cref="ToolServerException">It refused the question, or answers nothing more, with why.</exception>
    public async Task<JsonPart?> AskAsync(string method, JsonNode? parameters, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);

        var answer = new TaskCompletionSource<JsonPart?>(TaskCreationOptions.RunContinuationsAsynchronously);
        long id;

        lock (_gate)
        {
            _stop.ThrowIfCancellationRequested();

            if (_gone is { } gone)
            {
                _heard = true;
                throw gone;
            }

            id = ++_last;
            _waiting[id] = answer;
        }

        Say(_protocol.Question(id, method, parameters));

        try
        {
            return await answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ToolServerException ex) when (ex.Refused is { } refused)
        {
            throw new ToolServerException($"{_name} does not answer '{method}': {refused}") { Refused = refused };
        }
        catch (ToolServerException)
        {
            // Ended by the stop of the sync it is asked in: the stop, never a failure of the tool's.
            _stop.ThrowIfCancellationRequested();
            throw;
        }
    }

    /// <summary>Tells it <paramref name="method"/>, which it answers nothing to; nothing where it answers nothing more.</summary>
    /// <param name="method">What it is told.</param>
    /// <param name="parameters">What of; null for nothing.</param>
    public void Tell(string method, JsonNode? parameters)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        Say(_protocol.Telling(method, parameters));
    }

    /// <summary>
    /// Ends it and all it started, and waits until they have gone: null, or why it did not end well - what could not be ended among it -,
    /// for whoever let it go to say. Never raised but for a stop of the sync's: every question was answered or failed before.
    /// </summary>
    public async Task<string?> EndAsync()
    {
        ToolServerException? before;

        lock (_gate)
        {
            before = _gone;
        }

        Gone("it was let go", null);
        await _ending.CancelAsync().ConfigureAwait(false);

        try
        {
            await _running.ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (FailsAlone(ex))
        {
            // One that broke off before it was let go said so to whoever asked it since, or waited then.
            return _heard && ReferenceEquals(before?.InnerException, ex) ? null : HarnessException.CauseOf(ex);
        }
        finally
        {
            _ending.Dispose();
        }
    }

    /// <summary>Ends it (<see cref="EndAsync"/>), what is to be said of its end told the bind it was asked in (<see cref="CodeGraphBind.Say"/>).</summary>
    public async ValueTask DisposeAsync()
    {
        if (await EndAsync().ConfigureAwait(false) is { } why)
        {
            CodeGraphBind.Current?.Say($"'{_name}' was asked, and did not end well: {CodeGraphBind.OnOneLine(why)}");
        }
    }

    /// <summary>
    /// Whether <paramref name="failure"/>, met as a tool was asked, is of that asking alone, and costs the files asked of the tool in it: of any kind but a stop, memory that ran
    /// out and a place that could not be seen past, which end the sync, or are the whole resolver's.
    /// </summary>
    /// <param name="failure">What was caught.</param>
    internal static bool FailsAlone(Exception failure)
        => !KnownCauses.Stop(failure) && !KnownCauses.OutOfMemory(failure) && failure is not (UntoldPathException or CodeGraphExtractUnreadException);

    /// <summary>Takes one line of its error stream, on the one thread that reads it.</summary>
    private void Errored(string line)
    {
        _errors.Enqueue(line);
        _errorsLength += line.Length + 1;

        while (_errors.Count > 1 && _errorsLength - _errors.Peek().Length - 1 >= ProcessRunner.TailLength)
        {
            _errorsLength -= _errors.Dequeue().Length + 1;
        }
    }

    /// <summary>Why it was ended by this client before it was let go, once all it wrote was read: what it said, where it took nothing more; else that it was ended.</summary>
    private string Stopped()
        => _refusedWrite is { } refused ? ResolverChildren.SaidIn(string.Empty, string.Join('\n', _errors)) ?? refused : "it was ended";

    /// <summary>Runs it to its end, which ends every question under way.</summary>
    private async Task RunAsync(IProcessRunner runner, ProcessRequest request)
    {
        // Started apart from the constructor, which hands out nothing before it is done.
        await Task.Yield();

        try
        {
            var (_, failed) = await ResolverChildren.RunAsync(runner, request, _ending.Token).ConfigureAwait(false);
            Gone(failed ?? _refusedWrite ?? "it ended before it was let go", null);
        }
        catch (ProcessStoppedException ex) when (_ending.IsCancellationRequested && ex.Uncontained is null)
        {
            Gone(Stopped(), null);
        }
        catch (OperationCanceledException ex) when (ex is not ProcessStoppedException && _ending.IsCancellationRequested)
        {
            Gone(Stopped(), null);
        }
        catch (ProcessStoppedException ex) when (!_stop.IsCancellationRequested)
        {
            // Ended by this client and not by a stop of the sync's, so what could not be ended is a failure, never read as a stop.
            var failed = new ToolServerException($"{_name}: {ex.Message.TrimEnd('.')}", ex);

            // Where it took no more of what was written to it, nobody was told yet: a question under way waits on this end.
            Gone(ReportText.Apart(Stopped(), ex.Message.TrimEnd('.')), failed);
            throw failed;
        }
        catch (Exception ex)
        {
            Gone(HarnessException.CauseOf(ex).TrimEnd('.'), ex);
            throw;
        }
    }

    /// <summary>Fails every question under way, and each asked from now on, with <paramref name="why"/>: the first why alone.</summary>
    private void Gone(string why, Exception? cause)
    {
        List<TaskCompletionSource<JsonPart?>> waiting;
        ToolServerException gone;

        lock (_gate)
        {
            gone = _gone ??= new ToolServerException($"{_name} answers no more: {why}", cause);
            waiting = [.. _waiting.Values];
            _waiting.Clear();
            _heard |= waiting.Count > 0;
        }

        _writing.Writer.TryComplete();

        // Read here, for nothing need wait on it.
        _ = _ended.TrySetException(gone) ? _ended.Task.Exception : null;

        foreach (var answer in waiting)
        {
            answer.TrySetException(gone);
        }
    }

    /// <summary>Ends it for <paramref name="why"/>, from a thread its runner reads or writes it on, which waits on no end of it.</summary>
    private void Broken(string why, Exception cause)
    {
        Gone(why, cause);
        _ = _ending.CancelAsync();
    }

    /// <summary>Writes <paramref name="message"/> to it, after each before it.</summary>
    private void Say(JsonObject message)
    {
        using var written = new MemoryStream();

        using (var writer = new Utf8JsonWriter(written, JsonDepth.Writer))
        {
            JsonDepth.Write(writer, message);
        }

        // Nothing is written to one that is gone: whoever asked is told so.
        _writing.Writer.TryWrite(_protocol.Sent.Framed(written.GetBuffer().AsSpan(0, (int)written.Length)));
    }

    /// <summary>Writes each message to its input as it comes, until it is let go or has gone.</summary>
    private void Write(Stream input, CancellationToken exited)
    {
        try
        {
            while (_writing.Reader.WaitToReadAsync(exited).AsTask().GetAwaiter().GetResult())
            {
                while (_writing.Reader.TryRead(out var message))
                {
                    input.Write(message);
                }

                input.Flush();
            }
        }
        catch (OperationCanceledException) when (exited.IsCancellationRequested)
        {
            // It has gone: its end says why.
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // One that reads no more would never answer, whether it runs on or not: it is ended, and its end, once all it
            // said is read, says why - for one that died as it was written to, that is what it died of.
            _refusedWrite = $"it takes nothing more: {ex.Message.TrimEnd('.')}";
            _ = _ending.CancelAsync();
        }
    }

    /// <summary>Takes one whole message of its.</summary>
    private void Arrived(ReadOnlyMemory<byte> message)
    {
        // Its answers are read by who asked, whenever they do, so the document is never let go of here.
        switch (_protocol.Read(JsonDepth.ParseDocument(message).RootElement))
        {
            case ToolMessage.Answer answer:
                TaskCompletionSource<JsonPart?>? waiting;

                lock (_gate)
                {
                    _waiting.Remove(answer.Id, out waiting);
                }

                // Nothing waits for the answer of a telling, which a tool may give.
                if (answer.Refused is { } refused)
                {
                    waiting?.TrySetException(new ToolServerException(refused) { Refused = refused });
                }
                else
                {
                    waiting?.TrySetResult(answer.Result);
                }

                break;

            case ToolMessage.Told told:
                _told(told.Name, told.Parameters);
                break;

            case ToolMessage.Asking asking when _protocol.Reply(asking.Id, asking.Method, _asked?.Invoke(asking.Method, asking.Parameters)) is { } reply:
                Say(reply);
                break;
        }
    }

    /// <summary>Where its output arrives: its messages put together and taken, a fault of any of them ending it, and never thrown into the runner's own reading.</summary>
    private sealed class Arriving(ToolFraming.Reader reader, ToolServer server) : Stream
    {
        /// <summary>Whether what it wrote was no message: nothing after it is read as one.</summary>
        private bool _broken;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_broken)
            {
                return;
            }

            try
            {
                reader.Take(buffer);
            }
            catch (Exception ex)
            {
                _broken = true;
                server.Broken(ex is JsonException ? $"what it wrote is no JSON: {ex.Message.TrimEnd('.')}" : HarnessException.CauseOf(ex).TrimEnd('.'), ex);
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

/// <summary>What a tool that is asked did not answer (<see cref="ToolServer.AskAsync"/>): it refused the question, or answers nothing more.</summary>
/// <param name="message">Why, naming the tool.</param>
/// <param name="innerException">What ended it, where something was raised.</param>
public sealed class ToolServerException(string message, Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>Why the tool refused this one question, in its own words, the others being answered on; null where it answers nothing more.</summary>
    public string? Refused { get; init; }
}
