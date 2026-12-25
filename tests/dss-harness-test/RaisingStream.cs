using System.Text;

namespace DssHarness.Tests;

/// <summary>
/// A stream whose calls raise what a test says, each told by its number from the first, as the system fails, denies or
/// aborts one: what was written to it is kept, and what it holds is read from it.
/// </summary>
/// <param name="write">What a write raises, or <see langword="null"/> where it is taken.</param>
/// <param name="read">What a read raises, or <see langword="null"/> where it reads on.</param>
/// <param name="holds">What is read from it, one byte a read.</param>
internal sealed class RaisingStream(Func<int, Exception?>? write = null, Func<int, Exception?>? read = null, string holds = "") : Stream
{
    private readonly List<byte> _written = [];
    private readonly byte[] _holds = Encoding.UTF8.GetBytes(holds);
    private int _at;
    private int _writes;
    private int _reads;

    /// <summary>How many bytes of a write that raises are taken before it does: a write the system cut part way.</summary>
    public int TakenOfARaised { get; init; }

    /// <summary>
    /// What ending its writes raises, as a writer closes it - its flush, then its close, as <see cref="StreamWriter.Close"/>
    /// makes them - once it is gone (<see cref="Closed"/>); <see langword="null"/> for nothing. A flush alone, as a writer
    /// of part of its input makes as it is done with it, raises nothing, nor does a close no flush came right before.
    /// </summary>
    public Exception? Closing { get; init; }

    /// <summary>Whether the last call that wrote or flushed was a flush: a close right after it is a writer's.</summary>
    private bool _flushed;

    private readonly TaskCompletionSource _taken = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _awaited;

    private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Whether it was closed.</summary>
    public bool Closed => Gone.IsCompleted;

    /// <summary>Its closing.</summary>
    public Task Gone => _gone.Task;

    /// <summary>Whether all it holds was read from it.</summary>
    public bool ReadToItsEnd => _at == _holds.Length;

    /// <summary>What was written to it, as text.</summary>
    public string Written
    {
        get
        {
            lock (_written)
            {
                return Encoding.UTF8.GetString([.. _written]);
            }
        }
    }

    /// <summary>The moment all that was written to it is <paramref name="text"/>, which may have come already.</summary>
    /// <param name="text">What it is to have taken.</param>
    public Task Takes(string text)
    {
        lock (_written)
        {
            _awaited = text;
            Look();
        }

        return _taken.Task;
    }

    private void Look()
    {
        if (_awaited is { } awaited && awaited == Encoding.UTF8.GetString([.. _written]))
        {
            _taken.TrySetResult();
        }
    }

    private void Take(ArraySegment<byte> bytes)
    {
        lock (_written)
        {
            _written.AddRange(bytes);
            Look();
        }
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>
    /// Each way a file call of the runtime's ends that the one rule of a file failure takes alike, by what a row names it:
    /// the system's failure of it, its denial, and its abort, which the runtime raises as a cancellation nobody gave.
    /// </summary>
    /// <param name="how"><c>failed</c>, <c>denied</c> or <c>aborted</c>.</param>
    public static Exception Raised(string how)
        => how switch
        {
            "failed" => new IOException("The device is not ready."),
            "denied" => new UnauthorizedAccessException("Access to the path is denied."),
            "aborted" => new OperationCanceledException("the system ended the call."),
            _ => throw new ArgumentOutOfRangeException(nameof(how), how, null),
        };

    public override void Flush() => _flushed = true;

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (read?.Invoke(++_reads) is { } raised)
        {
            throw raised;
        }

        if (_at == _holds.Length || count == 0)
        {
            return 0;
        }

        buffer[offset] = _holds[_at++];
        return 1;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(Closed, this);
        _flushed = false;

        if (write?.Invoke(++_writes) is { } raised)
        {
            Take(new ArraySegment<byte>(buffer, offset, Math.Min(count, TakenOfARaised)));
            throw raised;
        }

        Take(new ArraySegment<byte>(buffer, offset, count));
    }

    public override void Close()
    {
        var closing = _flushed && !Closed ? Closing : null;

        base.Close();

        if (closing is not null)
        {
            throw closing;
        }
    }

    protected override void Dispose(bool disposing)
    {
        _gone.TrySetResult();
        base.Dispose(disposing);
    }
}
